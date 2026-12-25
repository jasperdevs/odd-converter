//! What OddConverter does itself: tables, smaller PDFs, and PDFs of Word files.
#![forbid(unsafe_code)]

mod csv;
mod excel;
mod json;
mod sheet;
mod shrink;
mod word;
mod zip;

use odd_border::{Answer, Ask, Call, Result, engine};
use sheet::{Cell, Sheet};

engine! { table, shrink, word }

/// Makes a table file out of the text of a CSV, or out of sheets that C# has read.
///
/// Asks for the format (0 Excel, 1 JSON, 2 CSV, 3 TSV), whether it is text, and then for name, separator, and text, or
/// for the sheets. Only Excel takes more than one. Answers how many rows there are, whether a quotation mark was never
/// closed, whether Excel had no room for a long text, whether there is too much for Excel, and with the file.
fn table(ask: &mut Ask, call: &Call) -> Result<Answer> {
    let format = ask.number()?;
    let mut is_open = false;
    let sheets = if ask.yes()? {
        let (name, between, text) = (ask.text()?, ask.text()?.chars().next(), ask.text()?);
        let (sheet, open) = csv::read(name, text, between, call)?;
        is_open = open;
        vec![sheet]
    } else {
        ask.list(Sheet::ask)?
    };

    let rows: usize = sheets.iter().map(Sheet::len).sum();
    let answer = Answer::new().number(rows as i64).yes(is_open);
    let Some(first) = sheets.first().filter(|_| rows > 0 && sheets.iter().all(|sheet| sheet.columns() > 0)) else {
        return Ok(answer.yes(false).yes(false).bytes(&[]));
    };
    let file = match format {
        0 => {
            let is_cut = sheets
                .iter()
                .flat_map(Sheet::all)
                .any(|cell| matches!(cell, Cell::Text(_) | Cell::Plain(_)) && excel::is_too_long(cell.written()));
            let file = excel::write(&sheets, call)?;
            return Ok(answer.yes(is_cut).yes(file.is_none()).bytes(&file.unwrap_or_default()));
        }
        1 => json::write(first, call)?,
        2 => csv::write(first, b',', call)?,
        _ => csv::write(first, b'\t', call)?,
    };
    Ok(answer.yes(false).yes(false).bytes(&file))
}

/// Makes the pictures in a PDF smaller. Asks for the PDF, the most dots per inch, and the quality of the pictures from
/// 1 to 100. Answers how many pictures there are, how many became smaller, and with the PDF.
fn shrink(ask: &mut Ask, call: &Call) -> Result<Answer> {
    let (pdf, dots, quality) = (ask.bytes()?, ask.number()?, ask.number()?);
    let (all, smaller, file) = shrink::shrink(pdf, dots.clamp(20, 1200) as f32, quality.clamp(1, 100) as u8, call)?;
    Ok(Answer::new().number(all as i64).number(smaller as i64).bytes(&file))
}

/// Makes a PDF of a Word file. Asks for the file, and answers with the PDF and the fonts that were not there.
fn word(ask: &mut Ask, call: &Call) -> Result<Answer> {
    let (pdf, missing) = word::to_pdf(ask.bytes()?, call)?;
    Ok(Answer::new().bytes(&pdf).list(missing.iter(), |answer, font| answer.text(font)))
}

/// Does the work on many rows with several threads, and gives the pieces in order.
fn in_pieces<T: Send>(
    rows: usize,
    call: &Call,
    work: impl Fn(std::ops::Range<usize>) -> Result<T> + Sync,
) -> Result<Vec<T>> {
    use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};
    const EACH: usize = 4096;
    let pieces = rows.div_ceil(EACH);
    let threads = std::thread::available_parallelism().map_or(1, usize::from).min(8).min(pieces);
    let next = AtomicUsize::new(0);
    let run = || {
        let mut done = Vec::new();
        loop {
            call.check()?;
            let piece = next.fetch_add(1, Relaxed);
            if piece >= pieces {
                return Ok(done);
            }
            done.push((piece, work(piece * EACH..rows.min((piece + 1) * EACH))?));
        }
    };
    let done: Result<Vec<_>> = std::thread::scope(|scope| {
        let others: Vec<_> = (1..threads).map(|_| scope.spawn(run)).collect();
        std::iter::once(run()).chain(others.into_iter().map(odd_border::join)).collect()
    });
    let mut all: Vec<_> = done?.into_iter().flatten().collect();
    all.sort_unstable_by_key(|(piece, _)| *piece);
    Ok(all.into_iter().map(|(_, result)| result).collect())
}

#[cfg(test)]
mod tests {
    use super::*;
    use odd_border::{Kind, Signal};

    /// Rows, whether it is open, whether it is cut, whether it is too large, and the file.
    pub fn make(format: i64, text: &str) -> (i64, bool, bool, bool, Vec<u8>) {
        let question = Answer::new().number(format).yes(true).text("Sheet").text("").text(text).into_bytes();
        let signal = Signal::default();
        let answer = table(&mut Ask::new(&question), &Call::new(&signal, |_| true)).unwrap().into_bytes();
        let mut read = Ask::new(&answer);
        (
            read.number().unwrap(),
            read.yes().unwrap(),
            read.yes().unwrap(),
            read.yes().unwrap(),
            read.bytes().unwrap().to_vec(),
        )
    }

    #[test]
    fn many_rows_stay_in_order() {
        let text: String = (0..50_000).map(|n| format!("{n},{}\r\n", n * 2)).collect();
        assert_eq!(String::from_utf8(make(2, &text).4).unwrap(), text);
    }

    #[test]
    fn nothing_is_nothing() {
        for text in ["", "\n\n", "\"\"", ",,\n,"] {
            assert_eq!(make(0, text), (0, false, false, false, vec![]), "{text:?}");
        }
    }

    #[test]
    fn it_stops_when_nobody_waits() {
        let question = Answer::new().number(0).yes(true).text("").text("").text("a,b\n1,2").into_bytes();
        let signal = Signal::default();
        signal.cancel();
        let stopped = table(&mut Ask::new(&question), &Call::new(&signal, |_| true));
        assert_eq!(stopped.err().unwrap().kind, Kind::Canceled);
    }
}
