use odd_border::{Ask, Result};
use std::borrow::Cow;

pub enum Cell<'a> {
    Empty,
    /// Text of a file without types. It can mean a number, or yes or no.
    Text(Cow<'a, str>),
    /// Text that is nothing else.
    Plain(&'a str),
    Yes(bool),
    /// How people see it, and all of its digits.
    Number {
        written: &'a str,
        exact: &'a str,
    },
    /// How people see it, and the days since 1900 that Excel counts.
    Date {
        written: &'a str,
        days: &'a str,
        has_time: bool,
    },
}

pub enum Meaning<'a> {
    Nothing,
    Text(&'a str),
    Yes(bool),
    Number { written: &'a str, exact: &'a str },
    Date { days: &'a str, has_time: bool, written: &'a str },
}

impl Cell<'_> {
    pub fn written(&self) -> &str {
        match self {
            Cell::Empty => "",
            Cell::Text(text) => text,
            Cell::Plain(text) => text,
            Cell::Yes(yes) => {
                if *yes {
                    "true"
                } else {
                    "false"
                }
            }
            Cell::Number { written, .. } | Cell::Date { written, .. } => written,
        }
    }

    pub fn meaning(&self) -> Meaning<'_> {
        match self {
            Cell::Empty => Meaning::Nothing,
            Cell::Text(text) => match text.as_ref() {
                "true" | "TRUE" => Meaning::Yes(true),
                "false" | "FALSE" => Meaning::Yes(false),
                number if is_number(number) => Meaning::Number { written: number, exact: number },
                other => Meaning::Text(other),
            },
            Cell::Plain(text) => Meaning::Text(text),
            Cell::Yes(yes) => Meaning::Yes(*yes),
            Cell::Number { written, exact } => Meaning::Number { written, exact },
            Cell::Date { written, days, has_time } => Meaning::Date { days, has_time: *has_time, written },
        }
    }
}

/// Only what comes out just the same again is a number. Phone numbers, zip codes and long card numbers stay text.
fn is_number(text: &str) -> bool {
    let bytes = text.strip_prefix('-').unwrap_or(text).as_bytes();
    if bytes.len() > 16 || bytes == b"0" && text.len() == 2 {
        return false;
    }
    let digits = |part: &[u8]| !part.is_empty() && part.iter().all(u8::is_ascii_digit);
    let (whole, part) = match bytes.iter().position(|byte| *byte == b'.') {
        Some(point) => (&bytes[..point], Some(&bytes[point + 1..])),
        None => (bytes, None),
    };
    digits(whole)
        && (whole.len() == 1 || whole[0] != b'0')
        && part.is_none_or(|part| digits(part) && !part.ends_with(b"0"))
        && whole.len() + part.map_or(0, <[u8]>::len) <= 15
}

/// All cells one after the other, and where each row starts.
pub struct Sheet<'a> {
    pub name: &'a str,
    cells: Vec<Cell<'a>>,
    starts: Vec<usize>,
    /// When every row has as many columns as the widest.
    width: Option<usize>,
}

impl<'a> Sheet<'a> {
    pub fn new(name: &'a str) -> Self {
        Self { name, cells: Vec::new(), starts: vec![0], width: None }
    }

    pub fn ask(ask: &mut Ask<'a>) -> Result<Self> {
        let mut sheet = Self::new(ask.text()?);
        for _ in 0..ask.count()? {
            for _ in 0..ask.count()? {
                let cell = match ask.count()? {
                    0 => Cell::Empty,
                    1 => Cell::Text(ask.text()?.into()),
                    2 => Cell::Plain(ask.text()?),
                    3 => Cell::Yes(ask.yes()?),
                    4 => Cell::Number { written: ask.text()?, exact: ask.text()? },
                    _ => Cell::Date { written: ask.text()?, days: ask.text()?, has_time: ask.yes()? },
                };
                sheet.cells.push(cell);
            }
            sheet.starts.push(sheet.cells.len());
        }
        Ok(sheet)
    }

    pub fn len(&self) -> usize {
        self.starts.len() - 1
    }

    pub fn all(&self) -> &[Cell<'a>] {
        &self.cells
    }

    pub fn columns(&self) -> usize {
        self.width.unwrap_or_else(|| self.starts.windows(2).map(|row| row[1] - row[0]).max().unwrap_or(0))
    }

    pub fn row(&self, row: usize) -> impl Iterator<Item = &Cell<'a>> {
        let cells = &self.cells[self.starts[row]..self.starts[row + 1]];
        let width = self.width.unwrap_or(cells.len());
        cells.iter().chain(std::iter::repeat(&Cell::Empty)).take(width)
    }

    pub fn push(&mut self, cell: Cell<'a>) {
        self.cells.push(cell);
    }

    /// Ends a row. An empty line is none.
    pub fn end_row(&mut self) {
        let start = *self.starts.last().expect("it starts with one");
        if matches!(self.cells[start..], [] | [Cell::Empty]) {
            self.cells.truncate(start);
        } else {
            self.starts.push(self.cells.len());
        }
    }

    /// Leaves out the empty rows and columns at the end, and gives all rows the same width.
    pub fn trim(&mut self) {
        let filled = |row: &[usize]| {
            self.cells[row[0]..row[1]].iter().rposition(|cell| !cell.written().is_empty()).map_or(0, |last| last + 1)
        };
        let widths: Vec<usize> = self.starts.windows(2).map(filled).collect();
        let rows = widths.iter().rposition(|width| *width > 0).map_or(0, |last| last + 1);
        self.width = Some(widths.into_iter().max().unwrap_or(0));
        self.starts.truncate(rows + 1);
        self.cells.truncate(self.starts[rows]);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn what_a_number_is() {
        for yes in ["0", "7", "-7", "10", "0.5", "-0.05", "123456789012345", "12345678901234.5", "-99999.99"] {
            assert!(is_number(yes), "{yes}");
        }
        for no in [
            "",
            "-",
            "007",
            "00",
            "1.0",
            "1.",
            ".5",
            "+1",
            "1e5",
            "1,5",
            " 1",
            "1\n",
            "1234567890123456",
            "1٢",
            "-0",
            "--1",
            "1.2.3",
            "0x1",
        ] {
            assert!(!is_number(no), "{no}");
        }
    }
}
