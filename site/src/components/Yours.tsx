import FeaturePicture from "./FeaturePicture";
import { featureText, features } from "../data/features";
import { language, t, type Key } from "../i18n";

// Counted with "oddconverter formats --json".
const amounts: [number, Key][] = [[56, "yours.reads"], [32, "yours.makes"], [0, "yours.limit"], [0, "yours.uploads"]];

/** What it converts. */
export default function Yours() {
  return (
    <section className="wrap section yours">
      <h2>{t("yours.t")}</h2>
      <p className="lead">{t("yours.d")}</p>
      <dl className="amounts">
        {amounts.map(([amount, name]) => <div key={name}><dt>{t(name)}</dt><dd>{amount.toLocaleString(language)}</dd></div>)}
      </dl>
      <div className="cards">
        {["pictures", "sound", "pdf", "tables"].map((id) => (
          <article key={id}>
            <FeaturePicture feature={features[id]} />
            <div>
              <h3>{featureText(features[id], "t")}</h3>
              <p>{featureText(features[id], "d")}</p>
            </div>
          </article>
        ))}
      </div>
    </section>
  );
}
