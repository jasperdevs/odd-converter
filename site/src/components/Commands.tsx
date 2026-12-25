import { Fragment, useState } from "react";
import { t, type Key } from "../i18n";

const lines: [Key, string][] = [
  ["term.photo", "oddconverter photo.heic --to jpg"],
  ["term.folder", "oddconverter holiday --to webp --size 1920 -o small"],
  ["term.fit", "oddconverter clip.mov --fit 10MB"],
  ["term.pdf", "oddconverter *.jpg -o album.pdf"],
  ["term.script", "oddconverter holiday --to jpg --json"],
];

/** Commands to copy. See "On the website" in design/command-line.md of OddSuite. */
export default function Commands() {
  const [copied, setCopied] = useState("");
  const copy = (line: string) => navigator.clipboard.writeText(line).then(() => { setCopied(line); setTimeout(() => setCopied(""), 1400); }, () => {});
  return (
    <div className="commands on-color">
      <ul>
        {lines.map(([what, line]) => (
          <li key={line}>
            <span id={what}>{t(what)}</span>
            <code dir="ltr" tabIndex={0}>{line.split(" ").map((word, i) => <Fragment key={i}>{i > 0 && " "}<span>{word}</span></Fragment>)}</code>
            <button type="button" className="button" onClick={() => copy(line)} aria-describedby={what}><span aria-live="polite">{t(copied === line ? "term.copied" : "term.copy")}</span></button>
          </li>
        ))}
      </ul>
      <a href="https://github.com/jasperdevs/odd-converter/blob/main/docs/COMMANDS.md">{t("term.all")}</a>
    </div>
  );
}
