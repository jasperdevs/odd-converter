import { useState, useEffect } from "react";

export interface ReleaseAsset {
  name: string;
  browser_download_url: string;
  size: number;
  /** Only from GitHub itself. */
  download_count?: number;
}

export interface Release {
  id: number;
  tag_name: string;
  published_at: string;
  body: string;
  html_url: string;
  assets: ReleaseAsset[];
}

/** The releases on GitHub. It answers each visitor only so often per hour: then these are the ones saved with the website. */
export function useReleases() {
  // Nothing until it is known whether there are any.
  const [releases, setReleases] = useState<Release[]>();

  useEffect(() => {
    fetch("https://api.github.com/repos/jasperdevs/odd-converter/releases?per_page=20", { signal: AbortSignal.timeout(4000) })
      .then((res) => res.json())
      .then((data) => (Array.isArray(data) && data.length ? data : Promise.reject()))
      .catch(async () => (await import("../data/releases.json")).default)
      .then(setReleases);
  }, []);

  return releases;
}
