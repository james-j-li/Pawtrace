// [JSImport] module "site.interop" (see SiteJs.cs). Plain values in, plain values out.

export function setTitle(title) {
  document.title = title;
}

// A query-string parameter of the current URL, or "" (/flow?fast=1 skips the demo agent's delays).
export function query(name) {
  return new URLSearchParams(location.search).get(name) ?? '';
}
