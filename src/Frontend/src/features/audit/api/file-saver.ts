/**
 * Saves a file the SPA fetched: an object URL for the blob, a click on a temporary `<a download>`, then the URL is
 * revoked. A download through `fetch` rather than a link, because the BFF requires `X-CSRF: 1` on every `/api` request
 * (ADR-018 §1), which a link cannot send. An object, so a test can replace `save` (`vi.spyOn(fileSaver, "save")`):
 * jsdom has no object URLs and cannot download.
 */
export const fileSaver = {
  save(blob: Blob, fileName: string): void {
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    link.hidden = true;
    document.body.append(link);
    link.click();
    link.remove();
    // After the click has handed the URL to the download; revoking it at once can cancel the download in some browsers.
    setTimeout(() => {
      URL.revokeObjectURL(url);
    }, 0);
  },
};

/** Characters a saved file name keeps; any other becomes `_`, so a header cannot name a path or a hidden file. */
const unsafeFileNameCharacters = /[^\w.-]/g;

/**
 * The file name a `Content-Disposition` header gives (`attachment; filename=audit-trail-1.csv`, quoted or not, or
 * RFC 5987's `filename*=UTF-8''...`, which wins), made safe; `fallback` when it gives none.
 */
export function fileNameFromDisposition(
  header: string | null,
  fallback: string,
): string {
  if (header === null) {
    return fallback;
  }
  const extended = /filename\*\s*=\s*(?:UTF-8|utf-8)''([^;]+)/.exec(header);
  const plain = /filename\s*=\s*(?:"([^"]*)"|([^;\s]+))/.exec(header);
  let name: string | undefined;
  if (extended?.[1] !== undefined) {
    try {
      name = decodeURIComponent(extended[1].trim());
    } catch {
      name = undefined;
    }
  }
  name ??= plain?.[1] ?? plain?.[2];
  const safe = name?.replace(unsafeFileNameCharacters, "_").replace(/^\.+/, "");
  return safe === undefined || safe === "" ? fallback : safe;
}
