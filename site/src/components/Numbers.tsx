import { useEffect, useRef, useState } from "react";
import { useStarCount } from "../hooks/useStarCount";
import { language, t } from "../i18n";

const whole = (count: number) => Math.round(count).toLocaleString(language);
const megabytes = (count: number) => `${whole(count)} MB`;
const seconds = (count: number) => count.toLocaleString(language, { style: "unit", unit: "second", unitDisplay: "narrow", minimumFractionDigits: 1, maximumFractionDigits: 1 });

const START = 0.5, MEMORY = 35;

/** Counts up to a number the first time it is seen. */
function Count({ to, as = whole }: { to: number; as?: (count: number) => string }) {
  const ref = useRef<HTMLSpanElement>(null);
  const [part, setPart] = useState(() => (matchMedia("(prefers-reduced-motion: reduce)").matches ? 1 : 0));

  useEffect(() => {
    let frame = 0;
    const watcher = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return;
      watcher.disconnect();
      const start = performance.now();
      const run = (now: number) => {
        const done = Math.min(1, Math.max(0, now - start) / 1400);
        setPart((before) => Math.max(before, 1 - (1 - done) ** 4));
        if (done < 1) frame = requestAnimationFrame(run);
      };
      frame = requestAnimationFrame(run);
    });
    watcher.observe(ref.current!);
    return () => { watcher.disconnect(); cancelAnimationFrame(frame); };
  }, []);

  // The whole number keeps its room, and is what a screen reader says.
  return (
    <span ref={ref} className={part < 1 ? "count counting" : "count"}>
      <span>{as(to)}</span>
      <span aria-hidden="true">{as(to * part)}</span>
    </span>
  );
}

/** A name for a number, with a question mark that tells more about it. */
function Name({ id, text, more }: { id: string; text: string; more: string }) {
  const lastWord = text.slice(text.lastIndexOf(" ") + 1);
  return (
    <dt>
      {text.slice(0, -lastWord.length)}
      <span className={lastWord.length < 15 ? "together" : undefined}>
        {lastWord}
        <span className="why">
          <button type="button" aria-label={t("about.why")} aria-describedby={id}>?</button>
          <span role="tooltip" id={id}>{more}</span>
        </span>
      </span>
    </dt>
  );
}

/**
 * The size is that of the installer for most PCs. The time and the memory were measured with version 1.0 in December 2026,
 * on a PC with Windows 11: half of 20 starts took less, and it is the private working set of the open window.
 */
export default function Numbers() {
  const stars = useStarCount();
  return (
    <dl className="numbers">
      <div>
        <Name id="size-why" text={t("c.size")} more={t("dl.dotnet")} />
        <dd><Count to={26} as={megabytes} /></dd>
      </div>
      <div>
        <Name id="start-why" text={t("about.start")} more={t("about.startWhy")} />
        <dd><Count to={START} as={seconds} /></dd>
      </div>
      <div>
        <Name id="memory-why" text={t("about.memory")} more={t("about.memoryWhy")} />
        <dd><Count to={MEMORY} as={megabytes} /></dd>
      </div>
      {stars > 0 && <div><dt>{t("about.stars")}</dt><dd><Count to={stars} /></dd></div>}
    </dl>
  );
}
