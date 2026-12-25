//! PDFs of Word files, laid out like Word does it.

use docxide_pdf::{ConvertOptions, RevisionView, convert};
use odd_border::{Call, Kind, Result, Trouble};
use std::sync::LazyLock;

static OPTIONS: LazyLock<ConvertOptions> = LazyLock::new(|| ConvertOptions::new().revisions(RevisionView::Final));

pub fn to_pdf(file: &[u8], call: &Call) -> Result<(Vec<u8>, Vec<String>)> {
    call.check()?;
    let made = convert(file, &OPTIONS).map_err(|error| Trouble::new(Kind::Damaged, error.to_string()))?;
    let mut missing: Vec<String> = made.missing_fonts.into_iter().map(|font| font.name).collect();
    missing.sort();
    missing.dedup();
    Ok((made.pdf, missing))
}
