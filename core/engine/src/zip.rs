use flate2::{Compress, Compression, FlushCompress, Status};

/// Packs one piece of a file. All but the last end so that the next one can follow.
pub struct Piece {
    packed: Vec<u8>,
    sum: crc32fast::Hasher,
    length: u64,
}

impl Piece {
    pub fn new(bytes: &[u8], is_last: bool) -> Self {
        let mut sum = crc32fast::Hasher::new();
        sum.update(bytes);
        let mut pack = Compress::new(Compression::new(6), false);
        let mut packed = Vec::with_capacity(bytes.len() / 6 + 1024);
        let end = if is_last { FlushCompress::Finish } else { FlushCompress::Sync };
        loop {
            let done = usize::try_from(pack.total_in()).expect("it is in memory");
            let status = pack.compress_vec(&bytes[done..], &mut packed, end).expect("it can pack everything");
            // When room is left, it had nothing more to write.
            if status == Status::StreamEnd || !is_last && packed.len() < packed.capacity() {
                return Self { packed, sum, length: bytes.len() as u64 };
            }
            packed.reserve(packed.capacity().max(1024));
        }
    }
}

/// Writes a ZIP file. No file in it, and not all together, can have more than 4 GB.
#[derive(Default)]
pub struct Zip {
    to: Vec<u8>,
    list: Vec<u8>,
    count: u16,
}

impl Zip {
    /// None when it is too large.
    pub fn add(&mut self, name: &str, pieces: &[Piece]) -> Option<()> {
        let mut sum = crc32fast::Hasher::new();
        pieces.iter().for_each(|piece| sum.combine(&piece.sum));
        let length = u32::try_from(pieces.iter().map(|piece| piece.length).sum::<u64>()).ok()?;
        let packed = u32::try_from(pieces.iter().map(|piece| piece.packed.len()).sum::<usize>()).ok()?;
        let place = u32::try_from(self.to.len()).ok()?;

        // Version 2.0, names in UTF-8, packed, and the first day a ZIP can have.
        let mut head = [20u16, 0x800, 8, 0, 0x21].map(u16::to_le_bytes).concat();
        head.extend([sum.finalize(), packed, length].map(u32::to_le_bytes).concat());
        head.extend([u16::try_from(name.len()).ok()?, 0].map(u16::to_le_bytes).concat());
        self.to.extend_from_slice(b"PK\x03\x04");
        self.to.extend_from_slice(&head);
        self.to.extend_from_slice(name.as_bytes());
        pieces.iter().for_each(|piece| self.to.extend_from_slice(&piece.packed));

        self.list.extend_from_slice(b"PK\x01\x02\x14\0");
        self.list.extend_from_slice(&head);
        self.list.extend_from_slice(&[0; 10]);
        self.list.extend_from_slice(&place.to_le_bytes());
        self.list.extend_from_slice(name.as_bytes());
        self.count = self.count.checked_add(1)?;
        Some(())
    }

    pub fn end(mut self) -> Option<Vec<u8>> {
        let (place, length) = (u32::try_from(self.to.len()).ok()?, u32::try_from(self.list.len()).ok()?);
        self.to.append(&mut self.list);
        self.to.extend_from_slice(b"PK\x05\x06\0\0\0\0");
        self.to.extend([self.count; 2].map(u16::to_le_bytes).concat());
        self.to.extend([length, place].map(u32::to_le_bytes).concat());
        self.to.extend_from_slice(&[0; 2]);
        Some(self.to)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::Read;

    #[test]
    fn pieces_come_out_as_one() {
        let noise: Vec<u8> = (0..300_000u32).map(|n| (n.wrapping_mul(2_654_435_761) >> 13) as u8).collect();
        let parts: [&[u8]; 4] = [b"first ", &noise, b"", b"last"];
        let pieces: Vec<_> = parts.iter().enumerate().map(|(n, part)| Piece::new(part, n == 3)).collect();
        let packed: Vec<u8> = pieces.iter().flat_map(|piece| piece.packed.clone()).collect();
        let mut out = Vec::new();
        flate2::read::DeflateDecoder::new(&packed[..]).read_to_end(&mut out).unwrap();
        assert_eq!(out, parts.concat());
    }
}
