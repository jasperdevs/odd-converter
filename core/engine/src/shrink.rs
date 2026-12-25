//! Makes PDFs smaller. Text and drawings stay as they are: only pictures with more dots than a page needs lose some, and
//! what nothing in the file uses anymore is left out.

use fast_image_resize::{PixelType, ResizeOptions, Resizer, images::Image, images::ImageRef};
use image::{DynamicImage, ImageDecoder, codecs::jpeg::JpegDecoder};
use lopdf::{Dictionary, Document, Object, ObjectId, SaveOptions, Stream};
use odd_border::{Call, Kind, Result, Trouble};
use std::collections::HashSet;
use std::io::Cursor;
use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};

/// No picture in a PDF needs more memory than this.
const MOST: usize = 1 << 30;

pub fn shrink(pdf: &[u8], dots: f32, quality: u8, call: &Call) -> Result<(usize, usize, Vec<u8>)> {
    let mut document = Document::load_mem(pdf).map_err(bad)?;
    if document.is_encrypted() {
        return Err(Trouble::new(Kind::Damaged, "encrypted"));
    }
    call.check()?;
    let most = longest_side(&document) / 72.0 * dots;
    let masks: HashSet<ObjectId> = document
        .objects
        .values()
        .filter_map(|object| object.as_stream().ok())
        .filter_map(|stream| stream.dict.get(b"SMask").and_then(Object::as_reference).ok())
        .collect();
    let pictures: Vec<ObjectId> = document
        .objects
        .iter()
        .filter(|(id, object)| !masks.contains(id) && object.as_stream().is_ok_and(|stream| is_picture(&stream.dict)))
        .map(|(id, _)| *id)
        .collect();
    call.total(pictures.len() as u64);

    // Each is work for itself.
    let next = AtomicUsize::new(0);
    let work = || {
        let mut made = Vec::new();
        while let Some(id) = pictures.get(next.fetch_add(1, Relaxed)) {
            call.check()?;
            let smaller = document
                .get_object(*id)
                .and_then(Object::as_stream)
                .ok()
                .and_then(|stream| smaller(&document, stream, most as u32, quality));
            made.extend(smaller.map(|picture| (*id, picture)));
            call.done(1);
        }
        Ok(made)
    };
    let threads = std::thread::available_parallelism().map_or(1, usize::from).min(4).min(pictures.len());
    let made: Result<Vec<_>> = std::thread::scope(|scope| {
        let others: Vec<_> = (1..threads).map(|_| scope.spawn(work)).collect();
        std::iter::once(work()).chain(others.into_iter().map(odd_border::join)).collect()
    });
    let mut count = 0;
    for (id, picture) in made?.into_iter().flatten() {
        document.objects.insert(id, Object::Stream(picture));
        count += 1;
    }

    document.prune_objects();
    document.compress();
    let mut file = Vec::with_capacity(pdf.len());
    let how = SaveOptions::builder().use_object_streams(true).use_xref_streams(true).compression_level(9).build();
    document.save_with_options(&mut file, how).map_err(|error| Trouble::new(Kind::Other, error.to_string()))?;
    Ok((pictures.len(), count, file))
}

fn bad(error: lopdf::Error) -> Trouble {
    Trouble::new(Kind::Damaged, error.to_string())
}

/// Of the largest page, in points. No picture is shown larger than that, except in parts.
fn longest_side(document: &Document) -> f32 {
    let mut longest = 0f32;
    for (_, page) in document.get_pages() {
        let mut at = document.get_dictionary(page).ok();
        // The size can be written at something above the page.
        for _ in 0..32 {
            let Some(here) = at else { break };
            if let Ok(media) = here.get_deref(b"MediaBox", document).and_then(Object::as_array) {
                let numbers: Vec<f32> =
                    media.iter().filter_map(|one| document.dereference(one).ok()?.1.as_float().ok()).collect();
                if let [left, top, right, bottom] = numbers[..] {
                    let unit = here.get(b"UserUnit").and_then(Object::as_float).unwrap_or(1.0);
                    longest = longest.max((right - left).abs().max((bottom - top).abs()) * unit);
                }
                break;
            }
            at = here
                .get(b"Parent")
                .and_then(Object::as_reference)
                .and_then(|parent| document.get_dictionary(parent))
                .ok();
        }
    }
    // Some apps make pages of a meter from a photo, with a dot for each point. Nobody prints them that large.
    if longest > 0.0 { longest.min(1191.0) } else { 842.0 }
}

fn is_picture(dict: &Dictionary) -> bool {
    dict.get(b"Subtype").and_then(Object::as_name).is_ok_and(|name| name == b"Image")
        && !dict.get(b"ImageMask").and_then(Object::as_bool).unwrap_or(false)
        // Colors that are see-through would not be the same colors anymore.
        && !matches!(dict.get(b"Mask"), Ok(Object::Array(_)))
        && !dict.has(b"Decode")
}

/// The picture as a smaller JPG. None when it is of a rare kind, or would not get much smaller.
fn smaller(document: &Document, stream: &Stream, most: u32, quality: u8) -> Option<Stream> {
    let (width, height, channels, pixels) = read(document, stream)?;
    let scale = (most as f32 / width.max(height) as f32).min(1.0);
    let (wide, high) =
        (((width as f32 * scale).round() as u32).max(1), ((height as f32 * scale).round() as u32).max(1));
    let kind = if channels == 1 { PixelType::U8 } else { PixelType::U8x3 };
    let pixels = if (wide, high) == (width, height) {
        pixels
    } else {
        let from = ImageRef::new(width, height, &pixels, kind).ok()?;
        let mut to = Image::new(wide, high, kind);
        Resizer::new().resize(&from, &mut to, &ResizeOptions::new()).ok()?;
        to.into_vec()
    };
    let mut file = Vec::new();
    let mut encoder = jpeg_encoder::Encoder::new(&mut file, quality);
    encoder.set_progressive(true);
    encoder.set_optimized_huffman_tables(true);
    let color = if channels == 1 { jpeg_encoder::ColorType::Luma } else { jpeg_encoder::ColorType::Rgb };
    encoder.encode(&pixels, u16::try_from(wide).ok()?, u16::try_from(high).ok()?, color).ok()?;
    if file.len() * 10 > stream.content.len() * 9 {
        return None;
    }

    let mut dict = stream.dict.clone();
    dict.remove(b"DecodeParms");
    dict.set("Filter", Object::Name(b"DCTDecode".to_vec()));
    dict.set("Width", i64::from(wide));
    dict.set("Height", i64::from(high));
    dict.set("BitsPerComponent", 8);
    Some(Stream::new(dict, file).with_compression(false))
}

/// The pixels of a picture, one or three bytes for each.
fn read(document: &Document, stream: &Stream) -> Option<(u32, u32, usize, Vec<u8>)> {
    let filters = stream.filters().unwrap_or_default();
    if let [b"DCTDecode"] = filters[..] {
        let mut decoder = JpegDecoder::new(Cursor::new(&stream.content)).ok()?;
        let mut limits = image::Limits::default();
        limits.max_alloc = Some(MOST as u64);
        decoder.set_limits(limits).ok()?;
        // Print colors stay what they are.
        if !matches!(decoder.original_color_type(), image::ExtendedColorType::L8 | image::ExtendedColorType::Rgb8) {
            return None;
        }
        return match DynamicImage::from_decoder(decoder).ok()? {
            DynamicImage::ImageLuma8(grey) => Some((grey.width(), grey.height(), 1, grey.into_raw())),
            DynamicImage::ImageRgb8(color) => Some((color.width(), color.height(), 3, color.into_raw())),
            _ => None,
        };
    }

    if !filters
        .iter()
        .all(|filter| matches!(*filter, b"FlateDecode" | b"LZWDecode" | b"ASCII85Decode" | b"RunLengthDecode"))
    {
        return None;
    }
    let number = |name: &[u8]| stream.dict.get_deref(name, document).and_then(Object::as_i64).ok();
    let (width, height) = (u32::try_from(number(b"Width")?).ok()?, u32::try_from(number(b"Height")?).ok()?);
    let channels = channels(document, stream.dict.get_deref(b"ColorSpace", document).ok()?)?;
    let size = (width as usize).checked_mul(height as usize)?.checked_mul(channels)?;
    // Small ones are signs and lines, which look bad as a JPG and take no room.
    if number(b"BitsPerComponent")? != 8 || size == 0 || size > MOST || stream.content.len() < 20_000 {
        return None;
    }
    // Each row can have a byte before it that says how it is stored.
    let mut pixels = if filters.is_empty() {
        stream.content.clone()
    } else {
        stream.decompressed_content_with_limit(size + height as usize + 1024).ok()?
    };
    if pixels.len() < size {
        return None;
    }
    pixels.truncate(size);
    Some((width, height, channels, pixels))
}

fn channels(document: &Document, space: &Object) -> Option<usize> {
    match space {
        Object::Name(name) if name == b"DeviceGray" || name == b"CalGray" => Some(1),
        Object::Name(name) if name == b"DeviceRGB" || name == b"CalRGB" => Some(3),
        Object::Array(parts) => match (parts.first()?.as_name().ok()?, parts.get(1)) {
            (b"CalGray", _) => Some(1),
            (b"CalRGB", _) => Some(3),
            (b"ICCBased", Some(profile)) => match document
                .dereference(profile)
                .ok()?
                .1
                .as_stream()
                .ok()?
                .dict
                .get(b"N")
                .and_then(Object::as_i64)
                .ok()?
            {
                1 => Some(1),
                3 => Some(3),
                _ => None,
            },
            _ => None,
        },
        _ => None,
    }
}
