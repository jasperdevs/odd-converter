use crate::in_pieces;
use crate::sheet::{Cell, Sheet};
use odd_border::{Call, Result};
use std::borrow::Cow;

/// Also tells whether a quotation mark was never closed. The separator is found out when it is not given: many countries
/// use a semicolon.
pub fn read<'a>(name: &'a str, mut text: &'a str, mut between: Option<char>, call: &Call) -> Result<(Sheet<'a>, bool)> {
    // Excel's own way to say which one it is.
    if text.get(..4).is_some_and(|start| start.eq_ignore_ascii_case("sep=")) && text.len() > 5 {
        between = text[4..].chars().next();
        text = text.find('\n').map_or(text, |end| &text[end + 1..]);
    }
    let mut mark = [0; 4];
    let mark = between.unwrap_or_else(|| find_separator(text)).encode_utf8(&mut mark).as_bytes();
    let bytes = text.as_bytes();
    let is_mark = |at: usize| bytes[at] == mark[0] && bytes[at..].starts_with(mark);
    let mut sheet = Sheet::new(name);
    let (mut at, mut is_open) = (0, false);
    loop {
        let mut start = at;
        // What stands in the marks, when something follows after them, or a mark stands in them twice.
        let mut whole: Option<String> = None;
        let mut quoted = None;
        if bytes.get(at) == Some(&b'"') {
            start = at + 1;
            loop {
                let Some(next) = bytes[start..].iter().position(|byte| *byte == b'"').map(|next| start + next) else {
                    is_open = true;
                    at = bytes.len();
                    quoted = Some(&text[start..]);
                    break;
                };
                if bytes.get(next + 1) != Some(&b'"') {
                    at = next + 1;
                    quoted = Some(&text[start..next]);
                    break;
                }
                whole.get_or_insert_default().push_str(&text[start..=next]);
                start = next + 2;
            }
            start = at;
        }

        while at < bytes.len() && !matches!(bytes[at], b'\n' | b'\r') && !is_mark(at) {
            at += 1;
        }
        let rest = &text[start..at];
        sheet.push(match (quoted, whole) {
            (None, _) if rest.is_empty() => Cell::Empty,
            (None, _) => Cell::Text(rest.into()),
            (Some(inside), None) if rest.is_empty() => Cell::Text(inside.into()),
            (Some(inside), whole) => Cell::Text(Cow::Owned(whole.unwrap_or_default() + inside + rest)),
        });
        if at < bytes.len() && is_mark(at) {
            at += mark.len();
            continue;
        }
        sheet.end_row();
        if sheet.len().is_multiple_of(4096) {
            call.check()?;
        }
        if at >= bytes.len() {
            break;
        }
        at += if bytes[at..].starts_with(b"\r\n") { 2 } else { 1 };
    }
    sheet.trim();
    Ok((sheet, is_open))
}

/// The one that stands equally often in the most of the first lines. A title above the table has none, and the comma of a
/// decimal number or of a text comes only here and there. When two are equally good, a comma is the least likely.
fn find_separator(text: &str) -> char {
    const LINES: usize = 50;
    let known = ['\t', ';', '|', ','];
    let (mut counts, mut quoted, mut lines) = ([0; 4], false, Vec::new());
    for byte in text.bytes().chain([b'\n']) {
        match byte {
            b'"' => quoted = !quoted,
            b'\n' | b'\r' if !quoted => {
                lines.push(std::mem::take(&mut counts));
                if lines.len() == LINES {
                    break;
                }
            }
            _ if quoted => {}
            _ => {
                if let Some(which) = known.iter().position(|mark| *mark as u8 == byte) {
                    counts[which] += 1;
                }
            }
        }
    }
    let fits = |which: usize| {
        let same = |count: usize| lines.iter().filter(|line| line[which] == count).count();
        lines.iter().map(|line| line[which]).filter(|count| *count > 0).map(same).max().unwrap_or(0)
    };
    // The last of them, so that nothing at all becomes a comma.
    (0..known.len())
        .rev()
        .map(|which| (fits(which), known[which]))
        .fold((0, ','), |best, one| if one.0 >= best.0 && one.0 > 0 { one } else { best })
        .1
}

pub fn write(sheet: &Sheet, between: u8, call: &Call) -> Result<Vec<u8>> {
    let pieces = in_pieces(sheet.len(), call, |rows| {
        let mut to = Vec::new();
        for row in rows {
            for (column, cell) in sheet.row(row).enumerate() {
                if column > 0 {
                    to.push(between);
                }
                let value = cell.written().as_bytes();
                let quote = value.starts_with(b" ")
                    || value.ends_with(b" ")
                    || value.iter().any(|byte| *byte == between || matches!(byte, b'"' | b'\n' | b'\r'));
                if quote {
                    to.push(b'"');
                    for byte in value {
                        to.extend(std::iter::repeat_n(*byte, if *byte == b'"' { 2 } else { 1 }));
                    }
                    to.push(b'"');
                } else {
                    to.extend_from_slice(value);
                }
            }
            to.extend_from_slice(b"\r\n");
        }
        Ok(to)
    })?;
    // Excel takes a CSV for old Windows text unless it starts with this mark. Where it makes no difference, it is left out.
    let mark: &[u8] = if pieces.iter().all(|piece| piece.is_ascii()) { b"" } else { "\u{FEFF}".as_bytes() };
    Ok([mark].into_iter().chain(pieces.iter().map(Vec::as_slice)).collect::<Vec<_>>().concat())
}

#[cfg(test)]
mod tests {
    use crate::tests::make;

    fn again(text: &str) -> String {
        String::from_utf8(make(2, text).4).unwrap()
    }

    #[test]
    fn cells_are_read_as_excel_does() {
        assert_eq!(again("a;b\n1;\"x;\"\"y\"\"\nz\"\n"), "a,b\r\n1,\"x;\"\"y\"\"\nz\"\r\n");
        assert_eq!(again("a,b\r\r\n\n1,2,3\n"), "a,b,\r\n1,2,3\r\n");
        assert_eq!(again("a,\"b\"c\"d\n5\" pipe,\"\"\n"), "a,\"bc\"\"d\"\r\n\"5\"\" pipe\",\r\n");
        assert_eq!(again("sep=|\na|b,c\n"), "a,\"b,c\"\r\n");
        assert_eq!(again("SEP=→\r\na→b\n"), "a,b\r\n");
        assert_eq!(again("a, b ,c\n1,,\n,,\n"), "a,\" b \",c\r\n1,,\r\n");
        assert_eq!(again("ä,b"), "\u{FEFF}ä,b\r\n");
        assert_eq!(again("ab,\"\"\"\",\"\""), "ab,\"\"\"\"\r\n");
    }

    #[test]
    fn the_separator_is_found() {
        let first = |text: &str| again(text).lines().next().unwrap().to_owned();
        let bank = "Account\nOn 01.01.2024\nDay;Text;Amount\n01.01.;Rent, warm;-500,00\n02.01.;Food;-20,50\n";
        assert!(again(bank).ends_with("02.01.,Food,\"-20,50\"\r\n"), "{}", again(bank));
        assert_eq!(first("1,5;2,5;3,5\n1,0;2,0;3,0\n"), "\"1,5\",\"2,5\",\"3,5\"");
        assert_eq!(first("name\tplace\nA, B\tC, D\n"), "name,place");
        assert_eq!(first("a,b,c\n\"x;y\",2,3\n"), "a,b,c");
        assert_eq!(first("a,b\n1;2,3\n4,5\n"), "a,b");
        assert_eq!(first("only one"), "only one");
    }

    #[test]
    fn an_open_mark_is_noticed() {
        assert!(make(2, "a,\"b\nc,d").1);
        assert!(!make(2, "a,\"b\"\nc,d").1);
        assert_eq!(again("a,\"b\nc,d"), "a,\"b\nc,d\"\r\n");
    }
}
