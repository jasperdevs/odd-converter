import { useEffect, useRef, useState } from "react";
import { Link } from "react-router";
import { repo } from "../components/Layout";
import { useReleases } from "../hooks/useReleases";
import Commands from "../components/Commands";
import Comparison from "../components/Comparison";
import FeatureBrowser from "../components/FeatureBrowser";
import FeaturePicture from "../components/FeaturePicture";
import HeroDemo from "../components/HeroDemo";
import { DownloadIcon, GitHubIcon, systemIcons } from "../components/Icons";
import { Name } from "../components/Logo";
import { BigLogo, FactPicture, OddOneOut, QuestionTiles, Rings, FileLine } from "../components/Patterns";
import Numbers from "../components/Numbers";
import Race, { time } from "../components/Race";
import StickerPile from "../components/StickerPile";
import Yours from "../components/Yours";
import { featureText, highlights } from "../data/features";
import speed from "../data/speed.json";
import { here, isForThisProcessor, isProgram, systemOf, systems } from "../data/systems";
import { language, linked, blog, start, t } from "../i18n";

const facts = [1, 2, 3, 4, 5, 6] as const;
function Help() {
  const [before, link, after] = linked("q.12.a");
  return <>{before}<a href={`${repo}/issues`} target="_blank" rel="noopener noreferrer">{link}</a>{after}</>;
}

const questions = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12] as const;

/** Until there is a first version, the button leads to the page that says so. */
function GetButtons({ href, soon }: { href: string; soon: boolean }) {
  return (
    <div className="get">
      <a href={href} className="button primary">{!soon && <DownloadIcon />}{t(soon ? "home.soon" : "home.download")}</a>
      <a href="https://github.com/jasperdevs/odd-converter" target="_blank" rel="noopener noreferrer" className="button"><GitHubIcon />GitHub</a>
    </div>
  );
}

export default function Home() {
  const releases = useReleases();
  // The page with the downloads is for everybody else: a Mac doesn't say which kind it is, and Linux needs a word of help.
  const installer = here === "Windows" && releases?.[0]?.assets.find((asset) => systemOf(asset.name) === here && isProgram(asset) && isForThisProcessor(asset.name));
  const download = installer ? installer.browser_download_url : `${start}downloads/`;

  const soon = releases?.length === 0;

  // Each heading turns over once, when it is seen for the first time.
  useEffect(() => {
    const watcher = new IntersectionObserver((entries) => {
      for (const { target, isIntersecting } of entries) {
        if (!isIntersecting) continue;
        target.classList.add("noticed");
        watcher.unobserve(target);
      }
    }, { threshold: 1, rootMargin: "0px 0px -12%" });
    document.querySelectorAll("main .section h2").forEach((heading) => watcher.observe(heading));
    return () => watcher.disconnect();
  }, []);

  const [question, setQuestion] = useState(0);
  const list = useRef<HTMLDivElement>(null);
  const choose = (n: number) => {
    list.current!.querySelectorAll("details").forEach((item, i) => { item.open = i === n - 1 && !item.open; });
    list.current!.children[n - 1].scrollIntoView({ block: "nearest", behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" });
  };

  return (
    <>
      <HeroDemo>
        <div className="hero-name"><Name /></div>
        {/* A hyphen that does not break, so "Screenshot-Tool" stays on one line. */}
        <h1>{t("home.tagline").replace(/-/g, "\u2011")}</h1>
        <p>{t("home.desc")} {t("home.words")}</p>
        <GetButtons href={download} soon={soon} />
        <ul className="systems">
          {systems.map((system) => <li key={system}><Link to="/downloads/">{systemIcons[system]}{system}</Link></li>)}
        </ul>
      </HeroDemo>

      <section className="wrap highlights">
        {highlights.map((feature) => (
          <article key={feature.id}>
            <FeaturePicture feature={feature} />
            <div>
              <h2>{featureText(feature, "t")}</h2>
              <p>{featureText(feature, "d")}</p>
            </div>
          </article>
        ))}
        <BigLogo at="start" />
        <BigLogo at="into-features" />
      </section>

      <div className="band">
        <section className="wrap section">
          <h2>{t("home.everything")}</h2>
          <FeatureBrowser />
        </section>
      </div>

      <Yours />

      <section className="wrap section">
        <BigLogo at="into-comparison" />
        <h2>{t("home.good")}</h2>
        <dl className="facts">
          {facts.map((n) => (
            <div key={n}>
              <FactPicture of={n} />
              <dt>{t(`fact.${n}.t`)}</dt>
              <dd>{t(`fact.${n}.d`, { time: time(speed.tasks.photos[0].ms) })}</dd>
            </div>
          ))}
        </dl>
        <div className="races">
          <Race task="photos" />
          <Race task="video" />
        </div>
        <p className="quiet">{t("race.how", { computer: speed.computer, version: speed.tasks.photos[0].name.split(" ")[1], date: new Date(speed.date).toLocaleDateString(language, { dateStyle: "long", timeZone: "UTC" }) })} <a href="https://github.com/jasperdevs/odd-converter/blob/main/docs-internal/SPEED.md">{t("race.repeat")}</a></p>
      </section>

      <section className="wrap section">
        <h2>{t("term.t")}</h2>
        <p className="lead">{t("term.d")}</p>
        <Commands />
      </section>

      <FileLine />

      <div className="band">
        <section className="wrap section">
          <BigLogo at="into-about" />
          <h2>{t("home.compare")}</h2>
          <Comparison />
          <p className="quiet">{t("home.compareNote")} {t("home.compareSizes")}</p>
          <p className="more"><a href={blog}>{t("home.compareMore")}</a></p>
        </section>
      </div>

      <section className="wrap section about">
        <div>
          <h2>{t("about.t")}</h2>
          <p>{t("about.1")}</p>
          <Numbers />
        </div>
        <OddOneOut />
      </section>

      <section className="wrap section split">
        <div>
          <h2>{t("home.questions")}</h2>
          <QuestionTiles open={question} choose={choose} />
        </div>
        <div ref={list} className="questions">
          {questions.map((n) => (
            <details key={n} onToggle={(e) => { const { open } = e.currentTarget; setQuestion((now) => (open ? n : now === n ? 0 : now)); }}>
              <summary>{t(`q.${n}.q`)}</summary>
              <p>{n === 12 ? <Help /> : t(`q.${n}.a`)}</p>
            </details>
          ))}
        </div>
      </section>

      <section className="last on-color drop-here">
        <Rings />
        <StickerPile />
        <div>
          <h2>{t("home.first")}</h2>
          <GetButtons href={download} soon={soon} />
        </div>
      </section>
    </>
  );
}
