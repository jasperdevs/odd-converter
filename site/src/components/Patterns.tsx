import { useEffect, useRef, useState, type CSSProperties, type ReactNode } from "react";
import { LOGO } from "./Logo";
import { t } from "../i18n";

/** Pictures made from the logo. Each one shows what its place on the page is about, and moves while it can be seen. */
function Moving({ name, children }: { name: string; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  const [seen, setSeen] = useState(false);
  useEffect(() => {
    const watcher = new IntersectionObserver(([entry]) => setSeen(entry.isIntersecting));
    watcher.observe(ref.current!);
    return () => watcher.disconnect();
  }, []);
  return <div ref={ref} className={`moving ${name} ${seen ? "" : "unseen"}`} aria-hidden="true">{children}</div>;
}

const SOLID = "var(--brand-solid)", DARK = "var(--brand-dark)", LIGHT = "var(--brand-light)", MIDDLE = "var(--brand-pale)", SOFT = "var(--brand-soft)", FAINT = "var(--brand-faint)", WHITE = "#fff", BLACK = "var(--brand-ink)";
const range = (n: number) => Array.from({ length: n }, (_, i) => i);
const wait = (seconds: number) => ({ animationDelay: `${seconds}s` }) as CSSProperties;

const stroke = (color: string, width = 5) => ({ fill: "none", stroke: color, strokeWidth: width, strokeLinecap: "round", strokeLinejoin: "round" }) as const;

/** The logo around a point, this wide. What moves goes in the group, so it turns around that point. */
function Mark({ x, y, size, fill = WHITE, className, style, outline }: { x: number; y: number; size: number; fill?: string; className?: string; style?: CSSProperties; outline?: string }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <g className={className} style={style}>
        <g transform={`scale(${size / 480}) translate(-256 -256)`}>
          {outline && <path d={LOGO} fill={outline} stroke={outline} strokeWidth="90" strokeLinejoin="round" />}
          <path d={LOGO} fill={fill} fillRule="evenodd" />
        </g>
      </g>
    </g>
  );
}

const Panel = ({ children }: { children: ReactNode }) => (
  <svg viewBox="0 0 420 185" preserveAspectRatio="xMidYMid slice"><path fill={SOLID} d="M0 0h420v185H0z" />{children}</svg>
);

const Large = () => <i><svg viewBox="16 16 480 480"><path d={LOGO} fill="currentColor" fillRule="evenodd" /></svg></i>;

/** A large, faint logo that runs from one part of the home page into the next, behind everything. Now and then it turns over. */
export const BigLogo = ({ at }: { at: "start" | "into-features" | "into-comparison" | "into-about" }) => <Moving name={`big-logo ${at}`}><Large /></Moving>;

/** The same on the other pages, cut off by an edge. */
export const Backdrop = ({ of }: { of: "low" | "left" | "peek" | "roll" }) => <Moving name={`backdrop ${of}`}><Large /></Moving>;

/** At the top: two large logos that turn over now and then. */
export const HeroBursts = () => <div className="bursts" aria-hidden="true"><i /><i /></div>;

/** At the bottom: rings that go out from the download button. */
export const Rings = () => <Moving name="rings">{range(5).map((i) => <i key={i} style={wait(i * -1.8)} />)}</Moving>;

/** A sheet of paper with a folded corner, around 0 0: any file. */
const SHEET = "M-17-23H7L17-13V23H-17z";

/**
 * Files stop at a place where they are dropped, one at a time, and each comes out as a logo. Only transforms and opacity
 * move, so that all of it starts over in the same frame, which cannot be seen.
 */
export function FileLine() {
  const middle = 17;
  const file = <svg viewBox="-30 -30 60 60"><path d={SHEET} {...stroke("currentColor", 5)} /></svg>;
  const done = <svg viewBox="16 44 480 424"><path d={LOGO} fill="currentColor" fillRule="evenodd" /></svg>;
  return (
    <Moving name="file-line">
      <div className="line">
        {range(middle * 2 + 2).map((i) => (
          <span key={i}>{file}{i <= middle + 1 && <span className={i <= middle ? "done" : "done next"}>{done}</span>}</span>
        ))}
      </div>
      <b />
    </Moving>
  );
}

/** About the name: rows of the same file, until one turns into the logo and the others make room. */
export function OddOneOut() {
  const odd = { x: 4, y: 1 };
  const sheet = { d: SHEET, ...stroke(MIDDLE, 8) };
  return (
    <Moving name="odd-one">
      <svg viewBox="0 0 616 352">
        <path fill={SOLID} d="M0 0h616v352H0z" />
        {range(7).flatMap((i) => range(4).map((j) => {
          const dx = i - odd.x, dy = j - odd.y, far = Math.hypot(dx, dy), push = 21 / far ** 1.4;
          const style = { "--x": `${(dx / far) * push}px`, "--y": `${(dy / far) * push}px`, "--turn": `${(dx * 9) / far ** 1.4}deg` } as CSSProperties;
          return far > 0 && <g key={`${i} ${j}`} transform={`translate(${i * 84 + 56} ${j * 84 + 50})`}><path className="pushed" style={style} {...sheet} /></g>;
        }))}
        <g transform={`translate(${odd.x * 84 + 56} ${odd.y * 84 + 50})`}><path className="was-plain" {...sheet} /></g>
        <Mark x={odd.x * 84 + 56} y={odd.y * 84 + 50} size={104} className="is-odd" />
      </svg>
    </Moving>
  );
}

/** Downloads: logos fill up like a progress bar. */
const Filling = () => (
  <Panel>
    {range(9).flatMap((i) => range(4).map((j) => (
      <Mark key={`${i} ${j}`} x={i * 46 + 26} y={j * 44 + 26} size={36} fill="currentColor" className="fill" style={wait(i * 0.28 + ((j * 5 + i * 3) % 4) * 0.07)} />
    )))}
  </Panel>
);

const HEART = [".xxx.xxx.", "xxxxxxxxx", "xxxxxxxxx", ".xxxxxxx.", "..xxxxx..", "...xxx...", "....x...."];

/** Donate: a heart that beats from its middle. */
const Heart = () => (
  <Panel>
    {range(17).flatMap((i) => HEART.map((row, j) => {
      const inside = row[i - 4] === "x", x = i * 25 + 10, y = j * 25 + 18;
      return inside
        ? <Mark key={`${i} ${j}`} x={x} y={y} size={23} className="beat" style={wait(Math.hypot(i - 8, j - 2.5) * 0.06)} />
        : <Mark key={`${i} ${j}`} x={x} y={y} size={11} fill={LIGHT} />;
    }))}
  </Panel>
);

/** Privacy: lines of logos where some get blacked out. */
const Covering = () => (
  <Panel>
    {range(4).flatMap((j) => range(9).map((i) => i < [9, 7, 8, 5][j] && <Mark key={`${i} ${j}`} x={i * 44 + 34} y={j * 42 + 30} size={32} fill={i ? SOFT : WHITE} />))}
    {[[2, 0, 3], [1, 1, 5], [4, 2, 4], [1, 3, 3]].map(([i, j, long], n) => (
      <rect key={n} className="cover" style={wait(n * 0.55)} x={i * 44 + 14} y={j * 42 + 12} width={long * 44 - 2} height="36" rx="3" fill={BLACK} />
    ))}
  </Panel>
);

/** A page that is not there: a place to drop files looks everywhere for the one that is missing. */
const Searching = () => (
  <Panel>
    {range(7).flatMap((i) => range(3).map((j) => !(i === 4 && j === 1) && <Mark key={`${i} ${j}`} x={i * 58 + 36} y={j * 56 + 37} size={42} fill={(i + j) % 2 ? LIGHT : SOFT} />))}
    <g className="search"><rect x="-29" y="-26" width="58" height="52" rx="9" fill="none" stroke={WHITE} strokeWidth="3" strokeDasharray="8 6" /></g>
  </Panel>
);

const headers = { downloads: Filling, donate: Heart, privacy: Covering, missing: Searching };
export type HeaderPattern = keyof typeof headers;
export function HeaderPicture({ of }: { of: HeaderPattern }) {
  const Picture = headers[of];
  return <Moving name="header-picture"><Picture /></Moving>;
}


const sheet = (color: string, x = 50, y = 50, scale = 1.3) => <path transform={`translate(${x} ${y}) scale(${scale})`} d={SHEET} fill={color} stroke={color} strokeWidth="6" strokeLinejoin="round" />;

/** What each question is about, in the same order: [background, picture]. */
const tiles: [string, ReactNode][] = [
  [SOLID, <>{range(3).map((i) => <g key={i} className="hop" style={wait(i * 0.4)}><Mark x={[29, 71, 50][i]} y={[32, 32, 70][i]} size={38} /></g>)}</>],
  [FAINT, <><Mark x={50} y={70} size={40} fill={SOLID} />{[14, 25, 36].map((r, i) => <path key={r} className="vanish" style={wait(-i * 0.15)} d={`M${50 - r} ${52 - r * 0.45}A${r * 1.25} ${r * 1.25} 0 0 1 ${50 + r} ${52 - r * 0.45}`} {...stroke(SOLID)} />)}<path className="slash" pathLength={1} d="M22 14 78 86" {...stroke(BLACK, 6)} /></>],
  [DARK, <><rect x="17" y="24" width="66" height="62" rx="12" fill={MIDDLE} /><g className="press"><rect x="17" y="14" width="66" height="62" rx="12" fill={WHITE} /><Mark x={50} y={45} size={44} fill={SOLID} /></g></>],
  [LIGHT, <><path d="M16 34v46h68V34H50l-7-9H16z" fill={DARK} /><g className="drop-in">{sheet(WHITE, 50, 44, 0.85)}</g><path d="M14 52h72l-5 32H19z" fill={FAINT} /></>],
  [FAINT, <><path d="M50 88C30 64 22 52 22 38a28 28 0 0 1 56 0c0 14-8 26-28 50z" fill={SOLID} /><circle cx="50" cy="38" r="10" fill={FAINT} /><path className="slash" pathLength={1} d="M18 14 82 88" {...stroke(BLACK, 7)} /></>],
  [BLACK, <><path d="m16 34 16 16-16 16" {...stroke(SOFT, 7)} /><path className="blink" d="M42 68h18" {...stroke(WHITE, 7)} /><Mark x={72} y={42} size={34} className="appear" /></>],
  [SOLID, <><path d="M8 16h84M8 84h84" {...stroke(FAINT)} /><g className="press">{sheet(WHITE)}</g></>],
  [WHITE, <><path d="M10 38h26M6 52h22M12 66h24" {...stroke(SOFT)} /><Mark x={64} y={52} size={52} fill={SOLID} className="across-less" /></>],
  [DARK, <><rect x="24" y="44" width="52" height="40" rx="7" fill={WHITE} /><path d="M35 44V32a15 15 0 0 1 30 0v12" {...stroke(WHITE, 7)} /><circle className="pulse" cx="50" cy="64" r="7" fill={SOLID} /></>],
  [FAINT, <>{range(4).map((i) => <path key={i} d={`M${29 + i * 14} 12v76M12 ${29 + i * 14}h76`} {...stroke(SOLID, 4)} />)}<rect x="20" y="20" width="60" height="60" rx="8" fill={SOLID} /><Mark x={50} y={50} size={40} className="half-turn" /></>],
  [SOLID, <><path d="M20 74v10h60V74" {...stroke(FAINT)} /><Mark x={50} y={46} size={44} className="go-up" /></>],
  [LIGHT, <><path d="M22 14h56a10 10 0 0 1 10 10v36a10 10 0 0 1-10 10H50L32 88V70H22a10 10 0 0 1-10-10V24a10 10 0 0 1 10-10z" fill={WHITE} /><Mark x={50} y={42} size={42} fill={SOLID} className="appear" /></>],
];

/** What each fact is about, in the same order. */
const factPictures: [string, ReactNode][] = [
  [SOLID, <g className="heartbeat"><path d="M50 87C22 68 10 53 10 36a21 21 0 0 1 40-9 21 21 0 0 1 40 9c0 17-12 32-40 51z" fill={WHITE} /><Mark x={50} y={47} size={40} fill={SOLID} /></g>],
  [FAINT, <><path d="M50 18H20a8 8 0 0 0-8 8v48a8 8 0 0 0 8 8h30z" fill={WHITE} /><path d="M50 18h30a8 8 0 0 1 8 8v48a8 8 0 0 1-8 8H50z" fill={BLACK} /><Mark x={50} y={50} size={42} fill={MIDDLE} className="half-turn" /></>],
  [DARK, <><rect x="10" y="17" width="80" height="54" rx="7" fill={WHITE} /><path d="M50 72v12m-17 0h34" {...stroke(WHITE, 6)} /><Mark x={50} y={44} size={42} fill={SOLID} className="stay-in" /></>],
  [FAINT, <><circle cx="50" cy="36" r="17" fill={SOLID} /><path d="M18 86a32 27 0 0 1 64 0z" fill={SOLID} /><path className="slash" pathLength={1} d="M18 16 82 88" {...stroke(BLACK, 7)} /></>],
  [SOLID, <>{sheet(FAINT, 36, 50, 1.1)}<g className="across-less">{sheet(WHITE, 62, 56, 1.1)}<Mark x={62} y={58} size={26} fill={SOLID} /></g></>],
  [LIGHT, <g className="plug-in"><path d="M36 10h28v22H36z" fill={FAINT} /><path d="M43 17h5v7h-5zM52 17h5v7h-5z" fill={LIGHT} /><rect x="26" y="32" width="48" height="58" rx="9" fill={WHITE} /><Mark x={50} y={61} size={34} fill={SOLID} /></g>],
];

export const FactPicture = ({ of }: { of: number }) => {
  const [color, picture] = factPictures[of - 1];
  return <Moving name="fact-picture"><svg viewBox="0 0 100 100"><path fill={color} d="M0 0h100v100H0z" />{picture}</svg></Moving>;
};

/** Next to the questions: a tile for each, which opens it. The questions themselves do the same for a keyboard. */
export function QuestionTiles({ open, choose }: { open: number; choose: (question: number) => void }) {
  return (
    <Moving name="tiles">
      {tiles.map(([color, picture], i) => (
        <button key={i} type="button" tabIndex={-1} title={t(`q.${i + 1}.q` as Parameters<typeof t>[0])} className={open === i + 1 ? "current" : undefined} style={{ background: color }} onClick={() => choose(i + 1)}>
          <svg viewBox="0 0 100 100">{picture}</svg>
        </button>
      ))}
    </Moving>
  );
}
