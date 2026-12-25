import { t, type Key } from "../i18n";

/** Each has an animation with its id as the name, which takes some milliseconds, and a still picture for while it is paused. One with 0 is only a picture. */
export type Feature = { id: string; ms: number };

const animated = (id: string, ms: number): Feature => ({ id, ms });

export const featureGroups: { name: Key; features: Feature[] }[] = [
  { name: "g.what", features: [animated("pictures", 7860), animated("video", 7313), animated("sound", 7860), animated("pdf", 7160), animated("tables", 6260), animated("animations", 7860)] },
  { name: "g.how", features: [animated("fit", 9613), animated("copy", 5553), animated("folders", 6803), animated("reasons", 4553), animated("location", 3853)] },
  { name: "g.where", features: [animated("menu", 4367), animated("commands", 5660), { id: "look", ms: 0 }] },
];

/** All of them, by name. */
export const features = Object.fromEntries(featureGroups.flatMap((group) => group.features).map((feature) => [feature.id, feature]));

export const highlights = ["fit", "folders", "copy", "reasons", "menu"].map((id) => features[id]);

/** How long the slideshow stays on a feature: until its animation is done, and a still one for five seconds. */
export const showFor = ({ ms }: Feature) => ms || 5000;

/** A feature's title (t) or description (d). */
export const featureText = (feature: Feature, part: "t" | "d") => t(`f.${feature.id}.${part}` as Key);
