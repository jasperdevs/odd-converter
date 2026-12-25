use crate::in_pieces;
use crate::sheet::{Meaning, Sheet};
use crate::zip::{Piece, Zip};
use odd_border::{Call, Result};
use std::io::Write;

/// Excel can't hold more in one cell. It counts emoji as two.
const MOST_LETTERS: usize = 32_767;
const MOST_ROWS: usize = 1_048_576;
const MOST_COLUMNS: usize = 16_384;

const START: &str = r#"<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"#;
const MAIN: &str = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
const RELATIONS: &str = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
const PACKAGE: &str = "http://schemas.openxmlformats.org/package/2006";
const DOCUMENT: &str = "application/vnd.openxmlformats-officedocument.spreadsheetml";
/// 1 is bold for the first row, 2 a day, 3 a day with a time, 4 a long whole number, which would be 4.00638E+12 without.
const STYLES: &str = r#"<numFmts count="2"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd"/><numFmt numFmtId="165" formatCode="yyyy\-mm\-dd\ hh:mm:ss"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="5"><xf/><xf fontId="1" applyFont="1"/><xf numFmtId="164" applyNumberFormat="1"/><xf numFmtId="165" applyNumberFormat="1"/><xf numFmtId="1" applyNumberFormat="1"/></cellXfs>"#;

fn length(text: &str) -> usize {
    text.encode_utf16().count()
}

pub fn is_too_long(text: &str) -> bool {
    text.len() > MOST_LETTERS && length(text) > MOST_LETTERS
}

/// None when there is too much for Excel.
pub fn write(sheets: &[Sheet], call: &Call) -> Result<Option<Vec<u8>>> {
    if sheets.iter().any(|sheet| sheet.len() > MOST_ROWS || sheet.columns() > MOST_COLUMNS) {
        return Ok(None);
    }
    let each = |write: &dyn Fn(usize) -> String| (1..=sheets.len()).map(write).collect::<String>();
    let names = names(sheets);
    let small = [
        ("[Content_Types].xml", {
            let all = each(&|n| {
                format!(r#"<Override PartName="/xl/worksheets/sheet{n}.xml" ContentType="{DOCUMENT}.worksheet+xml"/>"#)
            });
            format!(
                r#"<Types xmlns="{PACKAGE}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{DOCUMENT}.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{DOCUMENT}.styles+xml"/>{all}</Types>"#
            )
        }),
        (
            "_rels/.rels",
            format!(
                r#"<Relationships xmlns="{PACKAGE}/relationships"><Relationship Id="rId1" Type="{RELATIONS}/officeDocument" Target="xl/workbook.xml"/></Relationships>"#
            ),
        ),
        ("xl/workbook.xml", {
            let all = each(&|n| {
                let mut name = Vec::new();
                escape(&names[n - 1], &mut name);
                format!(r#"<sheet name="{}" sheetId="{n}" r:id="rId{n}"/>"#, String::from_utf8_lossy(&name))
            });
            format!(r#"<workbook xmlns="{MAIN}" xmlns:r="{RELATIONS}"><sheets>{all}</sheets></workbook>"#)
        }),
        ("xl/_rels/workbook.xml.rels", {
            let all = each(&|n| {
                format!(r#"<Relationship Id="rId{n}" Type="{RELATIONS}/worksheet" Target="worksheets/sheet{n}.xml"/>"#)
            });
            format!(
                r#"<Relationships xmlns="{PACKAGE}/relationships">{all}<Relationship Id="rId{}" Type="{RELATIONS}/styles" Target="styles.xml"/></Relationships>"#,
                sheets.len() + 1
            )
        }),
        ("xl/styles.xml", format!(r#"<styleSheet xmlns="{MAIN}">{STYLES}</styleSheet>"#)),
    ];
    let mut zip = Zip::default();
    for (name, content) in small {
        if zip.add(name, &[Piece::new((START.to_owned() + &content).as_bytes(), true)]).is_none() {
            return Ok(None);
        }
    }
    for (n, sheet) in sheets.iter().enumerate() {
        if zip.add(&format!("xl/worksheets/sheet{}.xml", n + 1), &write_sheet(sheet, call)?).is_none() {
            return Ok(None);
        }
    }
    Ok(zip.end())
}

fn write_sheet(sheet: &Sheet, call: &Call) -> Result<Vec<Piece>> {
    let mut widths = vec![0; sheet.columns()];
    for row in 0..sheet.len().min(200) {
        for (width, cell) in widths.iter_mut().zip(sheet.row(row)) {
            *width = length(cell.written()).max(*width);
        }
    }
    let columns: Vec<String> = (0..widths.len()).map(letters).collect();
    in_pieces(sheet.len(), call, |rows| {
        let mut to = Vec::new();
        let is_last = rows.end == sheet.len();
        if rows.start == 0 {
            to.extend_from_slice(START.as_bytes());
            put(
                &mut to,
                format_args!(
                    r#"<worksheet xmlns="{MAIN}"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>"#
                ),
            );
            for (n, width) in widths.iter().enumerate() {
                put(
                    &mut to,
                    format_args!(
                        r#"<col min="{0}" max="{0}" width="{1}" customWidth="1"/>"#,
                        n + 1,
                        (width + 2).clamp(9, 60)
                    ),
                );
            }
            to.extend_from_slice(b"</cols><sheetData>");
        }
        for row in rows {
            let number = (row + 1).to_string();
            let bold = if row == 0 { r#" s="1""# } else { "" };
            to.extend([b"<row r=\"", number.as_bytes(), b"\">"].concat());
            for (cell, column) in sheet.row(row).zip(&columns) {
                let meaning = cell.meaning();
                if matches!(meaning, Meaning::Nothing) {
                    continue;
                }
                for part in [
                    r#"<c r=""#,
                    column,
                    &number,
                    "\"",
                    match meaning {
                        Meaning::Date { .. } => "",
                        Meaning::Number { exact, .. } if exact.len() > 11 && !exact.contains(['.', 'E']) => r#" s="4""#,
                        _ => bold,
                    },
                ] {
                    to.extend_from_slice(part.as_bytes());
                }
                match meaning {
                    Meaning::Nothing => {}
                    Meaning::Yes(yes) => put(&mut to, format_args!(r#" t="b"><v>{}</v></c>"#, u8::from(yes))),
                    Meaning::Number { exact, .. } => {
                        for part in ["><v>", exact, "</v></c>"] {
                            to.extend_from_slice(part.as_bytes());
                        }
                    }
                    Meaning::Date { days, has_time, .. } => {
                        put(&mut to, format_args!(r#" s="{}"><v>{days}</v></c>"#, if has_time { 3 } else { 2 }))
                    }
                    Meaning::Text(text) => {
                        to.extend_from_slice(br#" t="inlineStr"><is><t xml:space="preserve">"#);
                        escape(first_letters(text), &mut to);
                        to.extend_from_slice(b"</t></is></c>");
                    }
                }
            }
            to.extend_from_slice(b"</row>");
        }
        if is_last {
            to.extend_from_slice(b"</sheetData></worksheet>");
        }
        Ok(Piece::new(&to, is_last))
    })
}

fn put(to: &mut Vec<u8>, what: std::fmt::Arguments) {
    to.write_fmt(what).expect("memory takes everything");
}

/// As much as fits in a cell.
fn first_letters(text: &str) -> &str {
    if !is_too_long(text) {
        return text;
    }
    let mut room = MOST_LETTERS;
    let end = text.char_indices().find(|(_, letter)| {
        let fits = letter.len_utf16() <= room;
        room = room.saturating_sub(letter.len_utf16());
        !fits
    });
    &text[..end.map_or(text.len(), |(at, _)| at)]
}

/// Names of sheets can't have some letters, be long, or be there twice.
fn names(sheets: &[Sheet]) -> Vec<String> {
    let mut names: Vec<String> = Vec::new();
    for sheet in sheets {
        let clean: String =
            sheet.name.chars().filter(|letter| !matches!(letter, '[' | ']' | ':' | '*' | '?' | '/' | '\\')).collect();
        let mut room = 28;
        let short: String = clean
            .trim_matches(['\'', ' '])
            .chars()
            .take_while(|letter| {
                let fits = letter.len_utf16() <= room;
                room = room.saturating_sub(letter.len_utf16());
                fits
            })
            .collect();
        let clean = if short.is_empty() { "Sheet".to_owned() } else { short };
        let mut unique = clean.clone();
        for number in 2.. {
            if !names.iter().any(|name| name.to_uppercase() == unique.to_uppercase()) {
                break;
            }
            unique = format!("{clean}{number}");
        }
        names.push(unique);
    }
    names
}

fn letters(column: usize) -> String {
    let last = char::from(b'A' + (column % 26) as u8);
    if column < 26 { last.into() } else { letters(column / 26 - 1) + &last.to_string() }
}

/// XML can't have most of the letters that nobody sees, not even written another way.
fn escape(text: &str, to: &mut Vec<u8>) {
    let mut plain = 0;
    for (at, letter) in text.char_indices() {
        let instead = match letter {
            '&' => "&amp;",
            '<' => "&lt;",
            '>' => "&gt;",
            '"' => "&quot;",
            '\r' => "&#13;",
            '\t' | '\n' => continue,
            '\0'..='\x1F' | '\u{FFFE}' | '\u{FFFF}' => "",
            _ => continue,
        };
        to.extend_from_slice(&text.as_bytes()[plain..at]);
        to.extend_from_slice(instead.as_bytes());
        plain = at + letter.len_utf8();
    }
    to.extend_from_slice(&text.as_bytes()[plain..]);
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::tests::make;

    #[test]
    fn columns_have_letters() {
        assert_eq!([0, 25, 26, 701, 702, 16_383].map(letters), ["A", "Z", "AA", "ZZ", "AAA", "XFD"]);
    }

    #[test]
    fn names_fit() {
        let long = "🙂".repeat(20);
        let sheets = ["Übersicht", "übersicht", "a/b", "'", &long].map(Sheet::new);
        assert_eq!(names(&sheets), ["Übersicht", "übersicht2", "ab", "Sheet", &"🙂".repeat(14)]);
    }

    #[test]
    fn long_text_is_cut_between_letters() {
        assert_eq!(first_letters(&"🙂".repeat(20_000)).chars().count(), 16_383);
        assert!(make(0, &format!("a\n{}", "x".repeat(32_768))).2);
        assert!(!make(0, &format!("a\n{}", "ä".repeat(32_767))).2);
    }

    #[test]
    fn too_much_is_too_much() {
        assert!(make(0, &",x".repeat(16_384)).3);
        assert!(!make(0, &",x".repeat(16_383)).3);
    }

    #[test]
    fn letters_that_xml_cannot_have() {
        let mut to = Vec::new();
        escape("a\0b<&>\"\r\n\u{FFFF}🙂", &mut to);
        assert_eq!(String::from_utf8(to).unwrap(), "ab&lt;&amp;&gt;&quot;&#13;\n🙂");
    }
}
