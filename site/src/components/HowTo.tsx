import { t } from "../i18n";

const Signs = ({ words }: { words: string[] }) => <span className="keys" dir="ltr" aria-hidden="true">{words.map((word) => <kbd key={word}>{word}</kbd>)}</span>;

/** How the app works, in three steps. */
export default function HowTo() {
  return (
    <ol className="how-to">
      <li><Signs words={["HEIC", "MOV"]} />{t("h.1")}</li>
      <li><Signs words={["JPG", "MP4"]} />{t("h.2")}</li>
      <li><Signs words={["✓"]} />{t("h.3")}</li>
    </ol>
  );
}
