// Browser checks for /data, "Ask your data" (views in chat), with ?fast=1 so the scripted analyst's
// waits are short. In Nova and Nova Calm, light and dark, on a desktop (1440x900) and two phones
// (390x844 and 360x740, touch): each view renders; the chart has a size and drawn content (WebGL for the
// million rows, SVG for five bars); the table has rows and sorts; Expand opens and closes by its
// button, a tap on the overlay and Escape, leaving no overlay and no locked body, and a tap after it
// still works; Copy data copies CSV and says "Copied"; the error card shows and the agent corrects
// itself; no console errors; no sideways page scroll; the page keeps drawing frames (no gap over 1 s)
// while the million rows are made and charted; and the Chat | Flow switch still works on a phone.
// With a screenshots folder (deviceScaleFactor 2): each view at 1440 and 390 in Nova light, the
// expanded chart and table, the error card, and the chart + table reply in every theme.
// Usage (from the repo root, after publishing the site):
//   node tests/e2e/data.mjs artifacts/site [screenshots-dir]
import { join } from 'node:path';
import { serve, playwright, checker } from './serve.mjs';

const root = process.argv[2] ?? 'artifacts/site';
const shots = process.argv[3];
const { server, url } = serve(root);
const { chromium } = playwright();
const { fail, check } = checker();
const browser = await chromium.launch();

const desktop = { width: 1440, height: 900 };
const phones = [{ width: 390, height: 844 }, { width: 360, height: 740 }];
const themes = [
  { preset: 'nova', scheme: 'light' },
  { preset: 'nova', scheme: 'dark' },
  { preset: 'calm', scheme: 'light' },
  { preset: 'calm', scheme: 'dark' },
];
const timings = [];

const pageOverflow = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const overlays = (page) => page.evaluate(() => ({
  left: document.querySelectorAll('[data-drawer-overlay], [data-slot=dialog-overlay], .pt-view-dialog, .pt-view-sheet').length,
  body: document.body.style.overflow,
  locked: document.body.hasAttribute('data-scroll-locked'),
}));
const closed = (page) => page.waitForFunction(
  () => !document.querySelector('[data-drawer-overlay], [data-slot=dialog-overlay], .pt-view-dialog, .pt-view-sheet'),
  null, { timeout: 5000 }).catch(() => {});
const views = (page) => page.$$eval('[data-slot=pt-view]', (els) => els.map((e) => `${e.dataset.kind}:${e.dataset.state}`));
const lastView = (kind) => `[data-slot=pt-view][data-kind=${kind}] >> nth=-1`;

// The canvas (WebGL, its buffer may be cleared) is read from a screenshot: how many of its pixels are
// not the background.
async function drawnPixels(page, selector) {
  const el = await page.$(selector);
  const png = (await el.screenshot()).toString('base64');
  return page.evaluate(async (data) => {
    const img = new Image();
    img.src = 'data:image/png;base64,' + data;
    await img.decode();
    const c = document.createElement('canvas');
    c.width = img.width; c.height = img.height;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0);
    const d = g.getImageData(0, 0, c.width, c.height).data;
    const [r0, g0, b0] = [d[0], d[1], d[2]];
    let n = 0;
    for (let i = 0; i < d.length; i += 4) {
      if (Math.abs(d[i] - r0) + Math.abs(d[i + 1] - g0) + Math.abs(d[i + 2] - b0) > 60) n++;
    }
    return n / (c.width * c.height);
  }, png);
}

async function open(viewport, theme, options = {}) {
  const context = await browser.newContext({ viewport, colorScheme: theme.scheme, deviceScaleFactor: shots ? 2 : 1, ...options });
  await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: url.replace(/\/$/, '') });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(String(e)));
  await page.goto(url + 'data?fast=1');
  await page.waitForSelector('[data-slot=chat-suggestions] button');
  if (theme.preset === 'calm') {
    await page.click('#preset [data-value="calm"], #preset button:has-text("Calm")');
    await page.waitForFunction(() => document.documentElement.classList.contains('preset-calm'));
  }
  await page.waitForFunction((dark) => document.documentElement.classList.contains('dark') === dark, theme.scheme === 'dark');
  return { page, context, errors };
}

// The reply has finished: the quick prompts (disabled while the agent works) can be pressed.
const idle = (page) => page.waitForFunction(() => {
  const b = document.querySelector('[data-slot=quick-prompts] button');
  return b && !b.disabled && !document.querySelector('[data-slot=pt-view][data-state=loading]');
}, null, { timeout: 30000 });

// Asks one question (a suggestion while the chat is empty, else a quick prompt) and waits for the reply.
async function ask(page, prompt) {
  const before = await page.$$eval('[data-slot=pt-view]', (els) => els.length);
  const suggestion = await page.$(`[data-slot=chat-suggestions] button:has-text("${prompt}")`);
  if (suggestion) await suggestion.click();
  else await page.click(`[data-slot=quick-prompts] button[title="${prompt}"]`);
  await page.waitForFunction((n) => document.querySelectorAll('[data-slot=pt-view]').length > n, before, { timeout: 30000 });
  await idle(page);
  await page.waitForTimeout(300);
}

// Expand opens the large view; its close button, the overlay and Escape each close it, leaving
// nothing behind.
async function expandAndClose(page, kind, at, touch) {
  const tap = (sel) => (touch ? page.tap(sel) : page.click(sel));
  for (const how of ['button', 'overlay', 'escape']) {
    await page.$eval(`[data-slot=pt-view][data-kind=${kind}]:last-of-type, [data-slot=pt-view][data-kind=${kind}]`, (e) => e.scrollIntoView({ block: 'center' }));
    await tap(`${lastView(kind)} >> [data-slot=pt-view-expand]`);
    await page.waitForSelector('[data-slot=pt-view-large-body]');
    await page.waitForTimeout(500);
    const sheet = await page.$('.pt-view-sheet');
    check(touch ? sheet !== null : sheet === null, `${at} ${kind}: expanded as a ${sheet ? 'sheet' : 'dialog'}`);
    if (kind === 'table') {
      const rows = await page.$$eval('[data-slot=pt-view-large-body] [data-slot=grid-row]', (els) => els.length);
      check(rows > 5, `${at}: the expanded table has ${rows} rows`);
    }
    if (kind === 'chart') {
      const size = await page.$eval('[data-slot=pt-view-large-body] [data-slot=pt-chart]', (e) => e.getBoundingClientRect().height);
      check(size > 200, `${at}: the expanded chart is ${Math.round(size)}px tall`);
    }
    if (how === 'button' && shots && (kind === 'chart' || kind === 'table')) {
      await page.waitForTimeout(600);
      await page.screenshot({ path: join(shots, `views-${kind}-expanded-${page.viewportSize().width}.png`) });
    }
    if (how === 'button') {
      const close = '[data-slot=pt-view-large-close], .pt-view-dialog [data-slot=dialog-close], .pt-view-dialog .bz-dialog-close';
      if (touch) {
        const b = await page.$eval(close, (e) => { const r = e.getBoundingClientRect(); return { w: r.width, h: r.height }; });
        check(b.w >= 43.5 && b.h >= 43.5, `${at}: the sheet's close button is ${b.w}x${b.h}`);
      }
      await tap(close);
    } else if (how === 'overlay') {
      // Over the header's links: the tap closes the sheet and must not follow a link (site.interop.mjs).
      if (touch) await page.touchscreen.tap(Math.round(page.viewportSize().width / 2), 30);
      else await page.mouse.click(12, page.viewportSize().height - 12);
    } else {
      await page.keyboard.press('Escape');
    }
    await closed(page);
    check(new URL(page.url()).pathname.endsWith('/data'), `${at} ${kind}: closing (${how}) went to ${page.url()}`);
    const left = await overlays(page);
    check(left.left === 0 && left.body !== 'hidden' && !left.locked, `${at} ${kind}: closing (${how}) left ${JSON.stringify(left)}`);
  }
}

// A view card, or a whole reply, at its full height: the page grows tall enough for it first.
async function shoot(page, selector, name) {
  if (!shots) return;
  const size = page.viewportSize();
  const el = await page.$(selector);
  const height = await el.evaluate((e) => e.getBoundingClientRect().height);
  if (height + 160 > size.height) await page.setViewportSize({ width: size.width, height: Math.ceil(height) + 400 });
  await el.scrollIntoViewIfNeeded();
  await page.waitForTimeout(400);
  await el.screenshot({ path: join(shots, name + '.png') });
  await page.setViewportSize(size);
  await page.waitForTimeout(200);
}
const shotsOf = (viewport) => viewport.width === 1440 ? '1440' : String(viewport.width);

try {
  for (const theme of themes) {
    for (const viewport of [desktop, ...phones]) {
      const touch = viewport !== desktop;
      // Every theme on the desktop and the larger phone; the 360px phone in Nova light and Calm dark.
      if (viewport.width === 360 && !(theme.preset === 'nova' && theme.scheme === 'light') && !(theme.preset === 'calm' && theme.scheme === 'dark')) continue;
      const at = `${theme.preset}-${theme.scheme} ${viewport.width}`;
      const { page, context, errors } = await open(viewport, theme, touch ? { isMobile: true, hasTouch: true } : {});
      const first = theme.preset === 'nova' && theme.scheme === 'light';

      // (a) The million-row chart and its figures, with the frames watched.
      await page.evaluate(() => {
        window.__gap = 0;
        let last = performance.now();
        const tick = (now) => { window.__gap = Math.max(window.__gap, now - last); last = now; if (!window.__stopFrames) requestAnimationFrame(tick); };
        requestAnimationFrame(tick);
      });
      const t0 = Date.now();
      await page.click('[data-slot=chat-suggestions] button >> nth=0');
      await page.waitForSelector('[data-slot=pt-chart][data-renderer=plot] canvas', { timeout: 30000 });
      await page.waitForFunction(() => document.querySelector('[data-slot=pt-view][data-kind=chart]')?.dataset.state === 'ready');
      await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
      const firstRender = Date.now() - t0;
      await idle(page);
      const gap = await page.evaluate(() => { window.__stopFrames = true; return window.__gap; });
      check(gap < 1000, `${at}: a frame took ${Math.round(gap)} ms while the million rows were made and charted`);
      const made = await page.textContent('[data-dataset=cold_room] [data-slot=dataset-detail]');
      check(/made in [\d,]+ ms/.test(made), `${at}: the generation time is not shown (${made})`);
      if (theme.scheme === 'light' && theme.preset === 'nova') timings.push({ at, generated: made.replace(/.*made in /, ''), firstRenderMs: firstRender, maxFrameGapMs: Math.round(gap) });
      check((await views(page)).join() === 'chart:ready,stats:ready', `${at}: sensor views ${await views(page)}`);
      check(await page.getAttribute('[data-slot=pt-chart]', 'data-points') === '1000000', `${at}: the chart does not hold a million points`);
      const chartBox = await page.$eval('[data-slot=pt-chart] .bz-plot-stage', (e) => { const r = e.getBoundingClientRect(); return { w: r.width, h: r.height }; });
      check(chartBox.w > 200 && chartBox.h > 180, `${at}: the plot is ${JSON.stringify(chartBox)}`);
      const ink = await drawnPixels(page, '[data-slot=pt-chart] .bz-plot-stage');
      check(ink > 0.03, `${at}: the plot has little drawn (${(ink * 100).toFixed(1)}%)`);
      check((await page.$$('[data-slot=pt-stat]')).length === 4, `${at}: not four figures`);
      const statCols = await page.$$eval('[data-slot=pt-stat]', (els) => new Set(els.map((e) => Math.round(e.getBoundingClientRect().left))).size);
      check(touch ? statCols === 2 : statCols >= 2, `${at}: the figures are in ${statCols} columns`);
      const solo = first && viewport.width !== 360;
      if (solo) {
        await shoot(page, '[data-slot=pt-view][data-kind=chart]', `views-chart-line-${shotsOf(viewport)}`);
        await shoot(page, '[data-slot=pt-view][data-kind=stats]', `views-stats-${shotsOf(viewport)}`);
      }
      if (first) await expandAndClose(page, 'chart', at, touch);

      // (b) A bar chart (SVG) and a table that sorts.
      await ask(page, 'Compare revenue by region and list the largest orders');
      const svgBars = await page.$$eval(`[data-slot=pt-view][data-kind=chart] [data-slot=pt-chart][data-renderer=svg] svg rect, [data-slot=pt-view][data-kind=chart] [data-slot=pt-chart][data-renderer=svg] svg path`, (els) => els.length);
      check(svgBars >= 5, `${at}: the bar chart draws ${svgBars} shapes`);
      const svgBox = await page.$eval('[data-slot=pt-chart][data-renderer=svg] svg', (e) => { const r = e.getBoundingClientRect(); return { w: r.width, h: r.height }; });
      check(svgBox.w > 200 && svgBox.h > 150, `${at}: the SVG chart is ${JSON.stringify(svgBox)}`);
      const table = '[data-slot=pt-view][data-kind=table]';
      if (viewport.width !== 360) {
        const reply = '[data-role=assistant]:has([data-slot=pt-view][data-kind=table])';
        await shoot(page, reply, `views-reply-chart-table-${theme.preset}-${theme.scheme}-${shotsOf(viewport)}`);
        if (solo) {
          await shoot(page, '[data-slot=pt-view][data-kind=chart] >> nth=1', `views-chart-bar-${shotsOf(viewport)}`);
          await shoot(page, table, `views-table-${shotsOf(viewport)}`);
        }
      }
      const rows = await page.$$eval(`${table} [data-slot=grid-row]`, (els) => els.length);
      check(rows >= 5, `${at}: the table shows ${rows} rows`);
      check(await page.getAttribute(`${table} [role=columnheader][data-col=total]`, 'aria-sort') === 'descending', `${at}: the table is not sorted by total`);
      const firstCustomer = () => page.$eval(`${table} [data-slot=grid-row] [role=gridcell]:nth-child(4)`, (e) => e.textContent.trim()).catch(() => '');
      const before = await page.$eval(`${table} [data-slot=grid-row]`, (e) => e.textContent);
      await page.$eval(`${table} [role=columnheader][data-col=customer]`, (e) => e.scrollIntoView({ block: 'nearest', inline: 'nearest' }));
      if (touch) await page.tap(`${table} [role=columnheader][data-col=customer]`);
      else await page.click(`${table} [role=columnheader][data-col=customer]`);
      await page.waitForFunction((t) => document.querySelector(`${t} [role=columnheader][data-col=customer]`)?.getAttribute('aria-sort'), table, { timeout: 3000 }).catch(() => {});
      const sort = await page.getAttribute(`${table} [role=columnheader][data-col=customer]`, 'aria-sort');
      check(sort === 'ascending' || sort === 'descending', `${at}: a header tap did not sort (${sort})`);
      check((await page.$eval(`${table} [data-slot=grid-row]`, (e) => e.textContent)) !== before || (await firstCustomer()) === 'Avery Chen', `${at}: the rows did not change order`);

      // Copy data: CSV on the clipboard, "Copied" on the button.
      await page.$eval(table, (e) => e.scrollIntoView({ block: 'center' }));
      const copy = `${table} [data-slot=pt-view-copy]`;
      if (touch) await page.tap(copy); else { await page.hover(copy); await page.click(copy); }
      await page.waitForFunction((c) => document.querySelector(c)?.getAttribute('data-copied') !== null || /Copied/.test(document.querySelector(c)?.textContent ?? '') || document.querySelector(c)?.getAttribute('data-state') === 'copied', copy, { timeout: 3000 }).catch(() => {});
      const clip = await page.evaluate(() => navigator.clipboard.readText()).catch((e) => 'error: ' + e);
      check(clip.startsWith('Order,Date,Region,Customer,Total (€),Status') && clip.split('\r\n').length > 300, `${at}: the clipboard has ${JSON.stringify(clip.slice(0, 80))}`);
      const copied = await page.$eval(copy, (e) => ({ text: e.textContent, label: e.getAttribute('aria-label'), state: e.getAttribute('data-state'), title: e.getAttribute('title') }));
      check(JSON.stringify(copied).includes('Copied') || copied.state === 'copied', `${at}: the button does not say Copied (${JSON.stringify(copied)})`);
      if (first) await expandAndClose(page, 'table', at, touch);

      // A later tap still works: the next question goes through.
      // (c) The timeline.
      await ask(page, 'What happened in the cold room this year?');
      const items = await page.$$eval('[data-slot=pt-timeline-item]', (els) => els.length);
      check(items === 6, `${at}: the timeline has ${items} items`);
      if (solo) await shoot(page, '[data-slot=pt-view][data-kind=timeline]', `views-timeline-${shotsOf(viewport)}`);
      if (first) await expandAndClose(page, 'stats', at, touch);

      // (d) The bad call: the error card, then the corrected chart.
      await ask(page, 'Chart profit by region');
      await page.waitForFunction(() => [...document.querySelectorAll('[data-slot=pt-view]')].slice(-2).map((e) => e.dataset.state).join() === 'error,ready', null, { timeout: 10000 }).catch(() => {});
      const last2 = (await views(page)).slice(-2).join();
      check(last2 === 'chart:error,chart:ready', `${at}: the bad call and its fix are ${last2}`);
      const problem = await page.textContent('[data-slot=pt-view][data-state=error] [data-slot=pt-view-problem]');
      check(problem.includes('Unknown column "profit"') && problem.includes('margin (number)'), `${at}: the error card says ${problem}`);
      if (solo) {
        await shoot(page, '[data-slot=pt-view][data-state=error]', `views-error-${shotsOf(viewport)}`);
        await shoot(page, '[data-role=assistant]:has([data-slot=pt-view][data-state=error])', `views-reply-error-fixed-${shotsOf(viewport)}`);
        await page.evaluate(() => document.querySelector('[data-slot=chat-transcript] [data-role=assistant]:last-of-type')?.scrollIntoView({ block: 'end' }));
        await page.screenshot({ path: join(shots, `views-page-${shotsOf(viewport)}.png`) });
      }

      // The views look like one system: series colours from the theme's chart tokens.
      const colours = await page.evaluate(() => {
        const bar = document.querySelector('[data-slot=pt-chart][data-renderer=svg] svg rect[fill], [data-slot=pt-chart][data-renderer=svg] svg path[fill]');
        const probe = document.createElement('span');
        probe.style.color = 'var(--chart-1)';
        document.body.append(probe);
        const token = getComputedStyle(probe).color;
        probe.remove();
        return { fill: bar ? getComputedStyle(bar).fill : null, token };
      });
      check(colours.fill === colours.token, `${at}: the bars are ${colours.fill}, --chart-1 is ${colours.token}`);

      const header = await page.evaluate(() => ({
        nav: Math.max(...[...document.querySelectorAll('header nav a')].map((e) => e.getBoundingClientRect().right)),
        preset: document.querySelector('#preset').getBoundingClientRect().left,
      }));
      check(header.nav <= header.preset - 2, `${at}: the header's links run into the preset switch (${JSON.stringify(header)})`);
      check(await pageOverflow(page) <= 0, `${at}: the page scrolls sideways by ${await pageOverflow(page)}px`);
      const wide = await page.$$eval('[data-slot=pt-view]', (els) => els.filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5).length);
      check(wide === 0, `${at}: ${wide} view cards pass the right edge`);

      if (touch) {
        // 44px targets on the cards' buttons.
        const small = await page.$$eval('[data-slot=pt-view-copy], [data-slot=pt-view-expand]', (els) => els
          .map((e) => e.getBoundingClientRect()).filter((r) => r.width > 0 && (r.width < 43.5 || r.height < 43.5)).length);
        check(small === 0, `${at}: ${small} card buttons under 44px`);
        // The Chat | Flow switch, and back; then a tap in the chat still works.
        await page.tap('[data-slot=workspace-switch] [data-value=flow]');
        await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-node][data-node="tool:show_chart"]');
        check(await page.getAttribute('[data-slot=flow-node][data-node="tool:show_chart"]', 'data-state') === 'done', `${at}: show_chart is not done on the flow`);
        await page.tap('[data-slot=workspace-switch] [data-value=chat]');
        await page.waitForSelector('[data-slot=workspace-chat][data-active=true]', { timeout: 5000 }).catch(() => {});
        check(await page.isVisible('[data-slot=workspace-chat][data-active=true]'), `${at}: Chat did not come back after Flow`);
        await page.tap('[data-slot=quick-prompts] [data-scenario=timeline]');
        await page.waitForFunction(() => document.querySelectorAll('[data-slot=pt-view][data-kind=timeline]').length === 2, null, { timeout: 15000 }).catch(() => {});
        check((await page.$$('[data-slot=pt-view][data-kind=timeline]')).length === 2, `${at}: a tap after Flow did not ask again`);
      } else {
        // The flow beside the chat: the view tools are blueprint nodes, and a step names its spec.
        check(await page.getAttribute('[data-slot=flow-node][data-node="tool:show_chart"]', 'data-state') === 'done', `${at}: show_chart is not done on the flow`);
        await page.click('[data-slot=flow-node][data-node="tool:show_chart"]');
        await page.waitForSelector('[data-slot=flow-detail][data-node="tool:show_chart"] [data-slot=flow-call-output]');
        const output = await page.textContent('[data-slot=flow-detail][data-node="tool:show_chart"]');
        check(output.includes('show_chart') && output.includes('a bar chart titled "Margin by region, 2026"'), `${at}: the step's details do not name the spec`);
      }

      check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
      await context.close();
    }
  }
  console.log('timings', JSON.stringify(timings));
} catch (e) {
  fail(String(e.stack ?? e));
} finally {
  await browser.close();
  server.close();
}
