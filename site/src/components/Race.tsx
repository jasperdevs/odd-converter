import { useEffect, useRef, useState } from "react";
import speed from "../data/speed.json";
import { language, t, type Key } from "../i18n";

const WINDOWS = 24;
const unit = (value: number, name: string, digits: number) => value.toLocaleString(language, { style: "unit", unit: name, unitDisplay: "short", minimumFractionDigits: digits, maximumFractionDigits: digits });
export const time = (ms: number) => (ms < 1000 ? unit(ms, "millisecond", 0) : ms < 60_000 ? unit(ms / 1000, "second", 1) : unit(ms / 60_000, "minute", 1));

export type Task = keyof typeof speed.tasks;

/** Plays measured times against each other, as long as they really took. See "Speed" in design/website.md of OddSuite. */
export default function Race({ task }: { task: Task }) {
  const runs: { name: string; ms: number }[] = speed.tasks[task];
  const ref = useRef<HTMLElement>(null);
  const [still] = useState(() => matchMedia("(prefers-reduced-motion: reduce)").matches);
  const longest = Math.max(...runs.map((run) => run.ms));
  // Nobody waits for 3 minutes. Then it runs at another speed, and says so.
  const factor = longest > 10_000 ? 10 ** Math.ceil(Math.log10(longest / 10_000)) : 1;
  const [round, setRound] = useState(0);
  const [now, setNow] = useState(Infinity);

  useEffect(() => {
    if (still) return;
    let frame = 0, begin = 0;
    const step = (at: number) => {
      begin ||= at;
      const gone = (at - begin) * factor;
      setNow(gone);
      if (gone < longest) frame = requestAnimationFrame(step);
    };
    const watcher = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return;
      watcher.disconnect();
      frame = requestAnimationFrame(step);
    }, { threshold: 0.4 });
    watcher.observe(ref.current!);
    return () => { watcher.disconnect(); cancelAnimationFrame(frame); };
  }, [still, round, factor, longest]);

  return (
    <figure className="race on-color" ref={ref}>
      <figcaption>{t(`race.${task}` as Key)}</figcaption>
      <dl>
        {runs.map((run, lane) => {
          const at = Math.min(now, run.ms), lit = Math.floor((at / run.ms) * WINDOWS);
          return (
            <div key={run.name} className={lane === 0 ? "ours" : undefined}>
              <dt>{run.name}</dt>
              <dd>
                <span className="lane" aria-hidden="true">{Array.from({ length: WINDOWS }, (_, i) => <i key={i} className={i < lit ? "lit" : undefined} />)}</span>
                <b aria-hidden="true">{time(at)}</b>
                <span className="for-readers">{time(run.ms)}</span>
              </dd>
            </div>
          );
        })}
      </dl>
      {factor > 1 && <p>{t("race.faster", { n: factor.toLocaleString(language) })}</p>}
      {!still && <button type="button" className="button" disabled={now < longest} onClick={() => setRound(round + 1)}>{t("race.again")}</button>}
    </figure>
  );
}
