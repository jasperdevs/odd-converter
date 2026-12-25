import { useEffect, useRef, type ReactNode } from "react";
import { PlaybackButton, usePlayback } from "./Playback";
import HowTo from "./HowTo";
import { HeroBursts } from "./Patterns";
import { TryButton, TryResult, useTryIt } from "./TryIt";
import { t } from "../i18n";

const files = `${import.meta.env.BASE_URL}assets/site/hero`;

/** What it is, and the app at work below. A picture that is dropped on it is really converted, by the browser. */
export default function HeroDemo({ children }: { children: ReactNode }) {
  const { playing, toggle } = usePlayback();
  const { over, result, take, close, handlers } = useTryIt();
  const film = useRef<HTMLVideoElement>(null);

  // A phone that saves power does not play it by itself. Then the button does.
  useEffect(() => {
    if (playing) film.current!.play().catch(() => {});
    else film.current!.pause();
  }, [playing]);

  return (
    <section className={`desktop ${playing ? "" : "paused"}`} {...handlers}>
      <div className={`desktop-scene drop-here ${over ? "over" : ""}`}>
        <HeroBursts />
        <div className="desktop-text on-color">{children}<TryButton take={take} /></div>
        <div className="desktop-screen">
          <div className="picture hero-picture">
            <video ref={film} src={`${files}.mp4`} poster={`${files}-${playing ? "first" : "still"}.webp`} aria-label={t("home.film")} width={1800} height={1200} autoPlay={playing} muted loop playsInline disablePictureInPicture draggable={false} />
            <PlaybackButton playing={playing} toggle={toggle} about={t("home.film")} />
          </div>
        </div>
        <HowTo />
      </div>
      {result && <TryResult result={result} close={close} />}
    </section>
  );
}
