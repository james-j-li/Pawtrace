// [JSImport] module "site.interop" (see SiteJs.cs). Plain values in, plain values out.

export function setTitle(title) {
  document.title = title;
}

// A query-string parameter of the current URL, or "" (/flow?fast=1 skips the demo agent's delays).
export function query(name) {
  return new URLSearchParams(location.search).get(name) ?? '';
}

// This page's origin ("https://james-j-li.github.io"), for the CORS hint of the live demo.
export function origin() {
  return location.origin;
}

// Loads a page of the site afresh (relative to <base href>): the demo switches between the scripted and
// a live agent this way.
export function navigate(relativeUrl) {
  location.assign(new URL(relativeUrl, document.baseURI).href);
}

// A page that fits the screen (the /flow demo) has nothing to scroll, yet Safari on an iPhone can leave it
// offset once its keyboard has closed: taps then land beside what they aim at. Back to the top, now and
// again once the keyboard has gone. A page taller than the screen is left alone.
const fits = () => document.documentElement.scrollHeight <= window.innerHeight + 1;

export function resetScroll() {
  const reset = () => {
    if (!fits()) return;
    if (window.scrollX !== 0 || window.scrollY !== 0) window.scrollTo(0, 0);
    const main = document.getElementById('main');
    if (main && main.scrollTop !== 0) main.scrollTop = 0;
  };
  reset();
  requestAnimationFrame(reset);
  setTimeout(reset, 350);
}

// On a touch screen, a text field losing the focus (the keyboard closing) resets the scroll as above.
const editable = (e) => e instanceof HTMLElement && (e.isContentEditable || e.matches('textarea, input:not([type=button], [type=checkbox], [type=radio], [type=range], [type=submit])'));
let guarded = false;

export function guardKeyboardScroll() {
  if (guarded) return;
  guarded = true;
  guardOverlayTaps();
  document.addEventListener('focusout', (e) => {
    if (!editable(e.target) || !matchMedia('(pointer: coarse)').matches) return;
    setTimeout(() => { if (!editable(document.activeElement)) resetScroll(); }, 0);
  }, true);
}

// A dialog's or a sheet's overlay closes it on pointerdown and is gone (or no longer hit) by the time
// the tap's click arrives; on a touch screen the browser then hands that click to what lay under the
// overlay, a header link say, snapping to it if it is near. The click that ends a tap on an overlay is
// dropped.
function guardOverlayTaps() {
  let at = -1, x = 0, y = 0;
  document.addEventListener('pointerdown', (e) => {
    if (e.pointerType !== 'mouse' && e.target instanceof Element && e.target.matches('[data-bz-dialog-overlay]')) {
      at = e.timeStamp; x = e.clientX; y = e.clientY;
    }
  }, true);
  document.addEventListener('click', (e) => {
    if (at < 0) return;
    const recent = e.timeStamp - at < 800 && Math.abs(e.clientX - x) < 48 && Math.abs(e.clientY - y) < 48;
    at = -1;
    if (recent) {
      e.preventDefault();
      e.stopImmediatePropagation();
    }
  }, true);
}
