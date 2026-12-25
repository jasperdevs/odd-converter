import { t, type Key } from "../i18n";

/** Each has an animation with its id as the name, which takes some milliseconds, and a still picture for while it is paused. One with 0 is only a picture. */
export type Feature = { id: string; ms: number };

const animated = (id: string, ms: number): Feature => ({ id, ms });

export const featureGroups: { name: Key; features: Feature[] }[] = [
  { name: "g.what", features: [animated("pictures", 7738), animated("video", 7284), animated("sound", 7038), animated("documents", 3946), animated("pdf", 6438), animated("tables", 6138), animated("animations", 6539)] },
  { name: "g.how", features: [animated("fit", 9584), animated("cut", 5632), animated("compare", 5958), animated("copy", 4546), animated("folders", 6788), animated("reasons", 4446), animated("location", 3846)] },
  { name: "g.where", features: [animated("menu", 5998), animated("commands", 14085), { id: "look", ms: 0 }] },
];

/** All of them, by name. */
export const features = Object.fromEntries(featureGroups.flatMap((group) => group.features).map((feature) => [feature.id, feature]));

export const highlights = ["fit", "cut", "compare", "folders", "copy"].map((id) => features[id]);

/** How long the slideshow stays on a feature: until its animation is done, and a still one for five seconds. */
export const showFor = ({ ms }: Feature) => ms || 5000;

/** A feature's title (t) or description (d). */
export const featureText = (feature: Feature, part: "t" | "d") => t(`f.${feature.id}.${part}` as Key);
