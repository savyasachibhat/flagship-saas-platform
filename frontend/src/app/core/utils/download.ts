/** Triggers a browser download for a Blob fetched via HttpClient (so the auth interceptor applies) - a plain <a href> can't carry the bearer token. */
export function triggerBlobDownload(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  URL.revokeObjectURL(url);
}
