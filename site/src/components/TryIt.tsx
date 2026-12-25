import { useEffect, useRef, useState, type DragEvent } from "react";
import { DownloadIcon } from "./Icons";
import { language, t } from "../i18n";

type Result = { url: string; name: string; before: number; after: number; failed?: undefined } | { failed: true };

const size = (bytes: number) => {
  const [count, unit] = bytes < 1e6 ? [bytes / 1000, "kilobyte"] : [bytes / 1e6, "megabyte"];
  return count.toLocaleString(language, { style: "unit", unit, unitDisplay: "short", maximumFractionDigits: count < 10 ? 1 : 0 });
};

/** The browser itself draws the picture and saves it again: a JPG as WebP, and everything else as JPG. */
async function convert(file: File): Promise<Result> {
  try {
    const picture = await createImageBitmap(file);
    const canvas = document.createElement("canvas");
    canvas.width = picture.width;
    canvas.height = picture.height;
    const draw = canvas.getContext("2d")!;
    const wanted = file.type === "image/jpeg" ? "image/webp" : "image/jpeg";
    if (wanted === "image/jpeg") {
      draw.fillStyle = "#fff"; // a JPG can't be see-through
      draw.fillRect(0, 0, canvas.width, canvas.height);
    }
    draw.drawImage(picture, 0, 0);
    const made = await new Promise<Blob | null>((done) => canvas.toBlob(done, wanted, 0.85));
    if (!made) return { failed: true };
    const ending = { "image/jpeg": "jpg", "image/webp": "webp" }[made.type] ?? "png"; // Safari makes PNG when it can't make WebP
    return { url: URL.createObjectURL(made), name: `${file.name.replace(/\.[^.]+$/, "")}.${ending}`, before: file.size, after: made.size };
  } catch {
    return { failed: true };
  }
}

/** Lets visitors drop a picture on an element, or choose one. What comes out is shown in its corner. */
export function useTryIt() {
  const [over, setOver] = useState(false);
  const [result, setResult] = useState<Result>();
  const inside = useRef(0);

  useEffect(() => () => { if (result && !result.failed) URL.revokeObjectURL(result.url); }, [result]);

  const take = async (file?: File) => { if (file) setResult(await convert(file)); };
  const hasFiles = (e: DragEvent) => e.dataTransfer.types.includes("Files");
  const handlers = {
    onDragEnter: (e: DragEvent) => { if (hasFiles(e)) { inside.current++; setOver(true); } },
    onDragOver: (e: DragEvent) => { if (hasFiles(e)) e.preventDefault(); },
    onDragLeave: (e: DragEvent) => { if (hasFiles(e) && --inside.current <= 0) setOver(false); },
    onDrop: (e: DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      inside.current = 0;
      setOver(false);
      void take(e.dataTransfer.files[0]);
    },
  };
  return { over, result, take, close: () => setResult(undefined), handlers };
}

export function TryButton({ take }: { take: (file?: File) => void }) {
  return (
    <label className="try-button">
      <input type="file" accept="image/*" onChange={(e) => { take(e.target.files?.[0]); e.target.value = ""; }} />
      <span>{t("try.drop")}</span>
    </label>
  );
}

/** What came out, until it is closed. */
export function TryResult({ result, close }: { result: Result; close: () => void }) {
  return (
    <div className="try-place">
      <div className="try-result" role="status">
        <button type="button" className="try-close" onClick={close} aria-label={t("try.close")}>×</button>
        {result.failed ? <p>{t("try.no")}</p> : (
          <>
            <img src={result.url} alt="" />
            <div>
              <strong dir="auto">{result.name}</strong>
              <p dir="ltr">{size(result.before)} → {size(result.after)}</p>
              <a className="button primary" href={result.url} download={result.name}><DownloadIcon />{t("try.save")}</a>
            </div>
            <small>{t("try.note")}</small>
          </>
        )}
      </div>
    </div>
  );
}
