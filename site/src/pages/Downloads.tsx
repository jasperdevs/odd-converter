import { useState } from "react";
import { CopyCommand, PageHeader } from "../components/Page";
import { GitHubIcon } from "../components/Icons";
import ReleaseCard from "../components/ReleaseCard";
import { isProgram } from "../data/systems";
import { useReleases } from "../hooks/useReleases";
import { t } from "../i18n";

const PAGE_SIZE = 5;

export default function Downloads() {
  const releases = useReleases();
  const [shown, setShown] = useState(1);
  const withPrograms = releases?.filter((release) => release.assets.some(isProgram));

  return (
    <div className="wrap">
      <PageHeader pattern="downloads" title={t("nav.downloads")}>{t("dl.intro")}</PageHeader>

      <img className="all-three" src={`${import.meta.env.BASE_URL}assets/site/all-three.webp`} alt={t("dl.three")} width={2400} height={1240} fetchPriority="high" decoding="async" />

      {!withPrograms ? (
        <div className="release waiting" aria-busy="true" />
      ) : withPrograms.length === 0 ? (
        <article className="release">
          <h2>{t("home.soon")}</h2>
          <p>{t("dl.soon")}</p>
          <p><a href="https://github.com/jasperdevs/odd-converter" target="_blank" rel="noopener noreferrer" className="button"><GitHubIcon />{t("dl.viewGithub")}</a></p>
        </article>
      ) : (
        withPrograms.slice(0, shown).map((release, i) => <ReleaseCard key={release.id} release={release} latest={i === 0} />)
      )}
      {withPrograms && withPrograms.length > shown && (
        <button type="button" className="button" onClick={() => setShown((n) => n + PAGE_SIZE)}>{t(shown === 1 ? "dl.older" : "dl.more")}</button>
      )}

      <div className="commands">
        <CopyCommand label={t("dl.cliWindows")} command={'& "$env:LOCALAPPDATA\\JasperDevs.OddConverter\\current\\oddconvert.exe" photo.heic --to jpg'} />
        <CopyCommand label={t("dl.cliMac")} command="/Applications/OddConverter.app/Contents/MacOS/OddConverter convert photo.heic --to jpg" />
      </div>
    </div>
  );
}
