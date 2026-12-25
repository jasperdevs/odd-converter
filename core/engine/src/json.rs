use crate::in_pieces;
use crate::sheet::{Meaning, Sheet};
use odd_border::{Call, Result};
use std::collections::{HashMap, HashSet};
use std::io::Write;

/// A list with an object for each row. The first row has the names.
pub fn write(sheet: &Sheet, call: &Call) -> Result<Vec<u8>> {
    let names = names(sheet);
    let pieces = in_pieces(sheet.len() - 1, call, |rows| {
        let mut to = Vec::new();
        for row in rows {
            to.extend_from_slice(if row == 0 { b"\n  {" } else { b",\n  {" });
            for (column, (name, cell)) in names.iter().zip(sheet.row(row + 1)).enumerate() {
                to.extend_from_slice(if column == 0 { b"\n    " } else { b",\n    " });
                to.extend_from_slice(name);
                to.extend_from_slice(b": ");
                match cell.meaning() {
                    Meaning::Nothing => to.extend_from_slice(b"null"),
                    Meaning::Yes(yes) => to.extend_from_slice(if yes { b"true" } else { b"false" }),
                    Meaning::Number { written, .. } => to.extend_from_slice(written.as_bytes()),
                    Meaning::Text(text) | Meaning::Date { written: text, .. } => quote(text, &mut to),
                }
            }
            to.extend_from_slice(b"\n  }");
        }
        Ok(to)
    })?;
    let end: &[u8] = if pieces.is_empty() { b"]\n" } else { b"\n]\n" };
    Ok([b"[".as_slice()].into_iter().chain(pieces.iter().map(Vec::as_slice)).chain([end]).collect::<Vec<_>>().concat())
}

/// In quotation marks. No name stands there twice.
fn names(sheet: &Sheet) -> Vec<Vec<u8>> {
    let (mut known, mut next) = (HashSet::new(), HashMap::new());
    let name = |(column, cell): (usize, &crate::sheet::Cell)| {
        let name = cell.written();
        let mut unique = if name.is_empty() { format!("column{}", column + 1) } else { name.to_owned() };
        let number = next.entry(name.to_owned()).or_insert(2);
        while !known.insert(unique.clone()) {
            unique = format!("{name}{number}");
            *number += 1;
        }
        let mut to = Vec::new();
        quote(&unique, &mut to);
        to
    };
    sheet.row(0).enumerate().map(name).collect()
}

fn quote(text: &str, to: &mut Vec<u8>) {
    to.push(b'"');
    let mut plain = 0;
    for (at, letter) in text.char_indices() {
        // These are allowed, but nobody could see them, and old programs end a line at the last two.
        if !matches!(letter, '"' | '\\' | '\0'..='\x1F' | '\x7F'..='\u{9F}' | '\u{2028}' | '\u{2029}') {
            continue;
        }
        to.extend_from_slice(&text.as_bytes()[plain..at]);
        plain = at + letter.len_utf8();
        match letter {
            '"' => to.extend_from_slice(b"\\\""),
            '\\' => to.extend_from_slice(b"\\\\"),
            '\n' => to.extend_from_slice(b"\\n"),
            '\r' => to.extend_from_slice(b"\\r"),
            '\t' => to.extend_from_slice(b"\\t"),
            other => write!(to, "\\u{:04X}", other as u32).expect("memory takes everything"),
        }
    }
    to.extend_from_slice(&text.as_bytes()[plain..]);
    to.push(b'"');
}

#[cfg(test)]
mod tests {
    use crate::tests::make;

    #[test]
    fn rows_become_objects() {
        let json = String::from_utf8(make(1, "a,a,,\"q\"\"\"\n007,7,true,\n\"\",1.50,\"x\ny\",-2.5\n").4).unwrap();
        let first = "{\n    \"a\": \"007\",\n    \"a2\": 7,\n    \"column3\": true,\n    \"q\\\"\": null\n  }";
        let second =
            "{\n    \"a\": \"\",\n    \"a2\": \"1.50\",\n    \"column3\": \"x\\ny\",\n    \"q\\\"\": -2.5\n  }";
        assert_eq!(json, format!("[\n  {first},\n  {second}\n]\n"));
        assert_eq!(make(1, "a,b").4, b"[]\n");
    }
}
