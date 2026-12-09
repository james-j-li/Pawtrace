// Browser checks for /usage, "AI usage": 100,000 runs made in the browser, then the dashboard over them.
// In Nova and Nova Calm, light and dark, on a desktop (1440x900) and two phones (390x844 and 360x740,
// touch): the page loads in a sensible time and keeps drawing frames (no gap over 1 s) while the runs
// are made; the figures show numbers; the charts have drawn content in the theme's chart colours; a new
// range and a filter change the figures and the charts; the runs sort, page and search (the grid on a
// desktop, cards on a phone); a run opens in the inspector (a dialog, or a sheet on a phone) and closes
// by its button, the overlay and Escape, leaving no overlay, and a tap afterwards still works; the CSV
// export downloads the query's runs; a run made on /flow shows at the top of /usage; 44px targets on a
// phone; no console errors; no sideways page scroll.
// With a screenshots folder (deviceScaleFactor 2): the dashboard at 1440 (top and full page) in every
// theme; at 390 its top, the charts, the run cards, the run sheet and the open filters.
// Usage (from the repo root, after publishing the site):
//   node tests/e2e/usage.mjs artifacts/site [screenshots-dir]
import { readFile } from 'node:fs/promises';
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
// The grid keeps spare rows hidden for reuse: only the drawn ones carry a row index.
const ROW = '[data-slot=usage-grid] [data-slot=grid-row][aria-rowindex]';

const pageOverflow = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const overlays = (page) => page.evaluate(() => ({
  left: document.querySelectorAll('[data-drawer-overlay], [data-slot=dialog-overlay], [data-slot=usage-run-dialog], [data-slot=usage-run-sheet]').length,
  body: document.body.style.overflow,
  locked: document.body.hasAttribute('data-scroll-locked'),
}));
const closed = (page) => page.waitForFunction(
  () => !document.querySelector('[data-drawer-overlay], [data-slot=dialog-overlay], [data-slot=usage-run-dialog], [data-slot=usage-run-sheet]'),
  null, { timeout: 5000 }).catch(() => {});
const kpi = (page, key) => page.$eval(`[data-kpi=${key}] [data-slot=pt-stat-value]`, (e) => e.textContent.trim());
const subtitle = (page) => page.textContent('[data-slot=usage-subtitle]');
const pageText = (page) => page.textContent('[data-slot=usage-page]');
const settled = (page) => page.waitForFunction(() => !document.querySelector('[data-slot=usage-updating]') &&
  document.querySelector('[data-slot=usage-runs]')?.dataset.state === 'ready', null, { timeout: 15000 }).catch(() => {});

async function open(viewport, theme, options = {}, path = 'usage') {
  const context = await browser.newContext({ viewport, colorScheme: theme.scheme, deviceScaleFactor: shots ? 2 : 1, acceptDownloads: true, ...options });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(String(e)));
  // Frames are watched from the first script on: the longest gap between two while the runs are made.
  await page.addInitScript(() => {
    window.__gap = 0;
    let last = performance.now();
    const tick = (now) => { window.__gap = Math.max(window.__gap, now - last); last = now; if (!window.__stopFrames) requestAnimationFrame(tick); };
    requestAnimationFrame(tick);
  });
  const t0 = Date.now();
  await page.goto(url + path);
  return { page, context, errors, t0 };
}

async function theme(page, t) {
  if (t.preset === 'calm') {
    await page.click('#preset [data-value="calm"], #preset button:has-text("Calm")');
    await page.waitForFunction(() => document.documentElement.classList.contains('preset-calm'));
  }
  await page.waitForFunction((dark) => document.documentElement.classList.contains('dark') === dark, t.scheme === 'dark');
}

async function loaded(page, at, t0) {
  await page.waitForSelector('[data-slot=ai-usage]', { timeout: 30000 });
  const shell = Date.now() - t0;
  await page.waitForSelector('[data-slot=usage-kpis] [data-kpi=runs]', { timeout: 60000 });
  await page.waitForSelector('[data-chart=tokens] [data-slot=pt-chart] svg, [data-chart=tokens] [data-slot=pt-chart] canvas', { timeout: 15000 });
  await settled(page);
  const ready = Date.now() - t0;
  const gap = await page.evaluate(() => { window.__stopFrames = true; return window.__gap; });
  check(ready < 30000, `${at}: the dashboard took ${ready} ms`);
  check(gap < 1000, `${at}: a frame took ${Math.round(gap)} ms while the runs were made`);
  const note = await page.textContent('[data-slot=ai-usage] [data-slot=demo-note]');
  const made = /made in your browser in ([\d,]+) ms/.exec(note)?.[1];
  check(!!made, `${at}: the generation time is not shown (${note})`);
  return { shell, ready, gap: Math.round(gap), made };
}

// The tap or click a viewport uses.
const press = (page, touch, sel) => (touch ? page.tap(sel) : page.click(sel));

async function pick(page, touch, key, option) {
  await press(page, touch, `[data-slot=usage-filter-${key}]`);
  const item = `[role=option]:has-text("${option}")`;
  await page.waitForSelector(item, { timeout: 5000 });
  await press(page, touch, item);
  await page.waitForTimeout(300);
  await settled(page);
}

// Opens the first run of the list (the grid's first cell on a desktop, a card on a phone) and closes it
// three ways.
async function inspect(page, at, touch, first) {
  const opener = touch ? '[data-slot=usage-run-card] >> nth=0' : '[data-slot=usage-grid] [data-slot=usage-grid-open] >> nth=0';
  for (const how of ['button', 'overlay', 'escape']) {
    await page.locator(opener).scrollIntoViewIfNeeded();
    await press(page, touch, opener);
    const surface = touch ? '[data-slot=usage-run-sheet]' : '[data-slot=usage-run-dialog]';
    await page.waitForSelector(`${surface} [data-slot=usage-run-facts]`, { timeout: 5000 });
    await page.waitForSelector(`${surface} [data-slot=run-inspector] [data-slot=waterfall-row]`, { timeout: 10000 }).catch(() => {});
    const rows = await page.$$eval(`${surface} [data-slot=waterfall-row]`, (els) => els.length);
    check(rows >= 3, `${at}: the run's waterfall has ${rows} steps`);
    check(await page.$(`${surface} [data-slot=usage-run-debugger], ${surface} [data-slot=usage-run-inspector]`) !== null, `${at}: no inspector in the run`);
    await page.waitForTimeout(450);
    if (how === 'button' && first && shots) await page.screenshot({ path: join(shots, `usage-run-${touch ? 'sheet' : 'dialog'}-${page.viewportSize().width}.png`) });
    if (how === 'button') {
      const close = touch ? '[data-slot=usage-run-close]' : '[data-slot=usage-run-dialog] .bz-dialog-close';
      if (touch) {
        const b = await page.$eval(close, (e) => { const r = e.getBoundingClientRect(); return { w: r.width, h: r.height }; });
        check(b.w >= 43.5 && b.h >= 43.5, `${at}: the sheet's close button is ${b.w}x${b.h}`);
      }
      await press(page, touch, close);
    } else if (how === 'overlay') {
      if (touch) {
        // The sheet is the full screen: on a phone its close button and Escape close it; the overlay is under it.
        await page.tap('[data-slot=usage-run-close]');
      } else await page.mouse.click(12, page.viewportSize().height - 12);
    } else {
      await page.keyboard.press('Escape');
    }
    await closed(page);
    check(new URL(page.url()).pathname.endsWith('/usage'), `${at}: closing (${how}) went to ${page.url()}`);
    const left = await overlays(page);
    check(left.left === 0 && left.body !== 'hidden' && !left.locked, `${at}: closing (${how}) left ${JSON.stringify(left)}`);
  }
  // A press afterwards still works: the next page.
  const before = await pageText(page);
  await page.locator('[data-slot=usage-next]').scrollIntoViewIfNeeded();
  await press(page, touch, '[data-slot=usage-next]');
  await page.waitForFunction((b) => document.querySelector('[data-slot=usage-page]')?.textContent !== b, before, { timeout: 5000 }).catch(() => {});
  check((await pageText(page)).startsWith('26–50'), `${at}: after closing the run, Next went to ${await pageText(page)}`);
  await press(page, touch, '[data-slot=usage-prev]');
  await page.waitForFunction(() => document.querySelector('[data-slot=usage-page]')?.textContent.startsWith('1–'), null, { timeout: 5000 }).catch(() => {});
}

async function shoot(page, selector, name) {
  if (!shots) return;
  const el = await page.$(selector);
  await el.scrollIntoViewIfNeeded();
  await page.waitForTimeout(400);
  await el.screenshot({ path: join(shots, name + '.png') });
}

try {
  // (1) A run made on /flow shows at the top of /usage (one visit: the store lives in the page).
  {
    const { page, context, errors } = await open(desktop, themes[0], {}, 'flow?fast=1');
    await page.waitForSelector('[data-slot=chat-suggestions] button');
    await page.click('[data-slot=chat-suggestions] button:has-text("Where is my parcel")');
    await page.waitForFunction(() => { const b = document.querySelector('[data-slot=quick-prompts] button'); return b && !b.disabled; }, null, { timeout: 30000 });
    await page.click('header [data-nav=usage]');
    await loaded(page, 'flow->usage', Date.now());
    const top = await page.$eval(`${ROW}`, (e) => e.textContent);
    check(top.includes('Where is my parcel for #1042?') && top.includes('Support agent'), `flow->usage: the top run is ${top}`);
    await page.click('[data-slot=usage-grid] [data-slot=usage-grid-open] >> nth=0');
    await page.waitForSelector('[data-slot=usage-run-dialog] [data-slot=waterfall-row]', { timeout: 5000 });
    const steps = await page.$$eval('[data-slot=usage-run-dialog] [data-slot=waterfall-row]', (els) => els.map((e) => e.dataset.stepId));
    check(steps.includes('c2') && steps.includes('pii'), `flow->usage: the recorded run's steps are ${steps}`);
    check(await page.$('[data-slot=usage-run-dialog] [data-slot=usage-run-debugger] [role=tab]') !== null, 'flow->usage: the Support agent run has no flow tab');
    const facts = await page.textContent('[data-slot=usage-run-facts]');
    check(facts.includes('demo-model-large') && /\$0\.0\d/.test(facts), `flow->usage: the run's facts are ${facts}`);
    await page.keyboard.press('Escape');
    await closed(page);
    check(errors.length === 0, `flow->usage console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // (2) Every theme and size.
  for (const t of themes) {
    for (const viewport of [desktop, ...phones]) {
      const touch = viewport !== desktop;
      const at = `${t.preset}-${t.scheme} ${viewport.width}`;
      const { page, context, errors, t0 } = await open(viewport, t, touch ? { isMobile: true, hasTouch: true } : {});
      const times = await loaded(page, at, t0);
      await theme(page, t);
      if (t.preset === 'nova' && t.scheme === 'light') timings.push({ at, ...times });
      // Interactions: Nova light on a desktop, Nova dark at 390, Calm light at 360.
      const full = (t.preset === 'nova' && t.scheme === 'light' && !touch) || (t.preset === 'nova' && t.scheme === 'dark' && viewport.width === 390) ||
        (t.preset === 'calm' && t.scheme === 'light' && viewport.width === 360);
      const w = viewport.width;

      // Figures with numbers, and their change.
      const values = await page.$$eval('[data-kpi] [data-slot=pt-stat-value]', (els) => els.map((e) => e.textContent.trim()));
      check(values.length === 8 && values.every((v) => /\d/.test(v)), `${at}: the figures are ${values}`);
      const deltas = await page.$$eval('[data-kpi] [data-slot=pt-stat-delta]', (els) => els.length);
      check(deltas >= 6, `${at}: ${deltas} figures show a change`);
      const cols = await page.$$eval('[data-kpi]', (els) => new Set(els.map((e) => Math.round(e.getBoundingClientRect().left))).size);
      check(touch ? cols === 2 : cols === 4, `${at}: the figures are in ${cols} columns`);

      // Charts: five, each with drawn shapes in the chart colours; one column on a phone.
      const charts = await page.$$eval('[data-chart] [data-slot=pt-chart]', (els) => els.map((e) => ({
        renderer: e.dataset.renderer,
        shapes: e.querySelectorAll('svg path, svg rect').length,
        w: e.getBoundingClientRect().width,
        h: e.getBoundingClientRect().height,
      })));
      check(charts.length === 5 && charts.every((c) => c.shapes >= 3 && c.w > 250 && c.h > 200), `${at}: charts ${JSON.stringify(charts)}`);
      const chartCols = await page.$$eval('[data-chart]', (els) => new Set(els.map((e) => Math.round(e.getBoundingClientRect().left))).size);
      check(touch ? chartCols === 1 : chartCols === 2, `${at}: the charts are in ${chartCols} columns`);
      const colours = await page.evaluate(() => {
        const probe = document.createElement('span');
        probe.style.color = 'var(--chart-1)';
        document.body.append(probe);
        const token = getComputedStyle(probe).color;
        probe.remove();
        const fills = [...document.querySelectorAll('[data-chart=runs] svg rect[fill], [data-chart=runs] svg path[fill]')].map((e) => getComputedStyle(e).fill);
        return { token, has: fills.includes(token) };
      });
      check(colours.has, `${at}: no runs bar in --chart-1 (${colours.token})`);
      const models = await page.$$eval('[data-slot=usage-models] [data-model]', (els) => els.map((e) => e.dataset.model));
      check(models.length === 3, `${at}: the models are ${models}`);
      const lists = await page.$$eval('[data-slot=usage-list]', (els) => els.map((e) => e.querySelectorAll('[data-slot=usage-list-run]').length));
      check(lists.length === 3 && lists[0] === 5 && lists[1] === 5 && lists[2] >= 1, `${at}: the run lists hold ${lists}`);

      // The run list: a grid on a desktop, cards on a phone.
      if (touch) {
        const cards = await page.$$eval('[data-slot=usage-run-card]', (els) => els.length);
        check(cards === 25, `${at}: ${cards} run cards`);
        check(!(await page.isVisible('[data-slot=usage-grid]')), `${at}: the grid shows on a phone`);
      } else {
        const rows = await page.$$eval(`${ROW}`, (els) => els.length);
        check(rows >= 10 && rows <= 25, `${at}: the grid draws ${rows} rows`);
      }
      check((await pageText(page)).startsWith('1–25 of '), `${at}: the pager says ${await pageText(page)}`);

      if (shots && t.scheme && !touch) {
        await page.evaluate(() => scrollTo(0, 0));
        await page.waitForTimeout(400);
        await page.screenshot({ path: join(shots, `usage-${t.preset}-${t.scheme}-1440-top.png`) });
        await page.screenshot({ path: join(shots, `usage-${t.preset}-${t.scheme}-1440-full.png`), fullPage: true });
      }
      if (shots && w === 390 && t.preset === 'nova' && t.scheme === 'light') {
        await page.evaluate(() => scrollTo(0, 0));
        await page.waitForTimeout(300);
        await page.screenshot({ path: join(shots, 'usage-390-top.png') });
        await shoot(page, '[data-chart=tokens]', 'usage-390-chart-tokens');
        await shoot(page, '[data-chart=runs]', 'usage-390-chart-runs');
        await shoot(page, '[data-slot=usage-models]', 'usage-390-models');
        await page.locator('[data-slot=usage-runs]').scrollIntoViewIfNeeded();
        await page.waitForTimeout(300);
        await page.screenshot({ path: join(shots, 'usage-390-runs.png') });
      }

      if (full) {
        // A range: 30 days, by day.
        const runs7 = await kpi(page, 'runs');
        const points7 = await page.getAttribute('[data-chart=tokens] [data-slot=pt-chart]', 'data-points');
        await press(page, touch, '[data-slot=usage-range] [data-value="30d"]');
        await page.waitForFunction((r) => document.querySelector('[data-kpi=runs] [data-slot=pt-stat-value]')?.textContent.trim() !== r, runs7, { timeout: 10000 }).catch(() => {});
        await settled(page);
        const runs30 = await kpi(page, 'runs');
        check(runs30 !== runs7, `${at}: 30 days shows ${runs30} runs, as 7 days`);
        const points30 = await page.getAttribute('[data-chart=tokens] [data-slot=pt-chart]', 'data-points');
        check(points30 !== points7 && /30 rows · daily/.test(await page.textContent('[data-chart=tokens] [data-slot=pt-view-meta]')), `${at}: the tokens chart did not change to 30 days (${points7} -> ${points30})`);
        check((await subtitle(page)).includes('runs'), `${at}: the subtitle says ${await subtitle(page)}`);

        // A filter: one model.
        if (touch) {
          check(!(await page.isVisible('[data-slot=usage-filter-model]')), `${at}: the filters show before the button is pressed`);
          await page.tap('[data-slot=usage-filters-toggle]');
          await page.waitForSelector('[data-slot=usage-filter-model]', { state: 'visible' });
          const toggle = await page.$eval('[data-slot=usage-filters-toggle]', (e) => e.getBoundingClientRect().height);
          check(toggle >= 43.5, `${at}: the Filters button is ${toggle}px tall`);
          if (shots && w === 390) await page.screenshot({ path: join(shots, 'usage-390-filters-open.png') });
        }
        await pick(page, touch, 'model', 'demo-model-small');
        const runsSmall = await kpi(page, 'runs');
        check(runsSmall !== runs30, `${at}: the model filter left ${runsSmall} runs`);
        const filteredModels = await page.$$eval('[data-slot=usage-models] [data-model]', (els) => els.map((e) => e.dataset.model));
        // Runs that used the small model; some of them used another model for a step too.
        check(filteredModels.includes('demo-model-small') && !filteredModels.includes('demo-model-reasoning'), `${at}: filtered models ${filteredModels}`);
        if (touch) check((await page.textContent('[data-slot=usage-filter-count]')).trim() === '1', `${at}: the Filters button does not count 1`);
        await press(page, touch, '[data-slot=usage-clear-filters]');
        await page.waitForFunction((r) => document.querySelector('[data-kpi=runs] [data-slot=pt-stat-value]')?.textContent.trim() === r, runs30, { timeout: 10000 }).catch(() => {});
        check(await kpi(page, 'runs') === runs30, `${at}: clearing the filters shows ${await kpi(page, 'runs')} runs, not ${runs30}`);
        // Outcome: errors only; the 90 days hold the burst.
        await pick(page, touch, 'outcome', 'Error');
        check(/^1–\d+ of [\d,]+/.test(await pageText(page)) && (await page.textContent('[data-kpi=error-rate] [data-slot=pt-stat-value]')).startsWith('100'), `${at}: the error filter shows error rate ${await kpi(page, 'error-rate')}`);
        await press(page, touch, '[data-slot=usage-clear-filters]');
        await settled(page);
        if (touch) await page.tap('[data-slot=usage-filters-toggle]');
        await press(page, touch, '[data-slot=usage-range] [data-value="7d"]');
        await settled(page);

        // Sort, page and search.
        if (touch) {
          await page.locator('[data-slot=usage-sort-trigger]').scrollIntoViewIfNeeded();
          await page.tap('[data-slot=usage-sort-trigger]');
          await page.tap('[role=option]:has-text("Slowest first")');
          await settled(page);
          await page.waitForTimeout(300);
          const durations = await page.$$eval('[data-slot=usage-run-card]', (els) => els.slice(0, 5).map((e) => e.textContent));
          check(durations.length === 5 && /(min| s)/.test(durations[0]), `${at}: slowest cards ${durations[0]}`);
          await page.tap('[data-slot=usage-sort-trigger]');
          await page.tap('[role=option]:has-text("Newest first")');
          await settled(page);
        } else {
          await page.click('[data-slot=usage-grid] [role=columnheader][data-col=duration]');
          await settled(page);
          await page.waitForTimeout(300);
          let sort = await page.getAttribute('[data-slot=usage-grid] [role=columnheader][data-col=duration]', 'aria-sort');
          if (sort !== 'descending') {
            await page.click('[data-slot=usage-grid] [role=columnheader][data-col=duration]');
            await settled(page);
            await page.waitForTimeout(300);
            sort = await page.getAttribute('[data-slot=usage-grid] [role=columnheader][data-col=duration]', 'aria-sort');
          }
          const top = await page.$$eval(`${ROW} [data-col=duration]`, (els) => els.slice(0, 5).map((e) => parseFloat(e.textContent.replace(/,/g, ''))));
          const slowest = parseFloat((await page.textContent('[data-list=slowest] [data-slot=usage-list-run] >> nth=0')).match(/([\d.]+) (s|min)$/)?.[1] ?? 'NaN');
          check(sort === 'descending' && top.every((v, i) => i === 0 || v <= top[i - 1]), `${at}: by duration: ${sort} ${top}`);
          check(Math.abs(top[0] - slowest) < 1.5 || top[0] > 59, `${at}: the grid's slowest (${top[0]} s) is not the list's (${slowest})`);
          await page.click('[data-slot=usage-grid] [role=columnheader][data-col=duration]');
          await settled(page);
          await page.click('[data-slot=usage-grid] [role=columnheader][data-col=duration]');
          await settled(page);
        }
        const total = await pageText(page);
        await page.locator('[data-slot=usage-search] input, input[data-slot=usage-search]').first().fill('Norway');
        await page.waitForFunction((t) => document.querySelector('[data-slot=usage-page]')?.textContent !== t, total, { timeout: 5000 }).catch(() => {});
        await settled(page);
        const found = touch
          ? await page.$$eval('[data-slot=usage-run-card]', (els) => els.map((e) => e.textContent))
          : await page.$$eval(`${ROW}`, (els) => els.map((e) => e.textContent));
        check(found.length > 0 && found.every((x) => x.includes('Norway')), `${at}: the search for Norway found ${found.length}: ${found[0]}`);

        // CSV export of the query.
        const [download] = await Promise.all([
          page.waitForEvent('download', { timeout: 15000 }),
          press(page, touch, '[data-slot=usage-export]'),
        ]);
        const csv = (await readFile(await download.path(), 'utf8')).replace(/^﻿/, '');
        const lines = csv.trim().split(/\r?\n/);
        const count = Number((await pageText(page)).replace(/.* of /, '').replace(/,/g, ''));
        check(lines[0].startsWith('id,started,duration_ms,agent,model') && lines.length - 1 === count && lines.slice(1).every((l) => l.includes('Norway')),
          `${at}: the CSV has ${lines.length - 1} lines for ${count} runs: ${lines[0]} / ${lines[1]}`);
        check(/Exported [\d,]+ runs?/.test(await page.textContent('[data-slot=usage-export-note]')), `${at}: the export says ${await page.textContent('[data-slot=usage-export-note]')}`);
        await page.locator('[data-slot=usage-search] input, input[data-slot=usage-search]').first().fill('');
        await page.waitForFunction(() => document.querySelector('[data-slot=usage-page]')?.textContent.includes('of 9') || document.querySelector('[data-slot=usage-page]')?.textContent.includes('of 1'), null, { timeout: 5000 }).catch(() => {});
        await settled(page);

        // A run opens and closes cleanly.
        await inspect(page, at, touch, true);
      }

      if (touch) {
        const small = await page.$$eval('[data-slot=ai-usage] button, [data-slot=ai-usage] [role=combobox], [data-slot=ai-usage] input', (els) => els
          .filter((e) => !e.closest('[data-slot=usage-export-grid]') && !e.closest('[data-slot=usage-grid]'))
          .map((e) => ({ r: e.getBoundingClientRect(), n: e.dataset.slot || e.getAttribute('aria-label') || e.textContent.trim().slice(0, 20) }))
          .filter((x) => x.r.width > 0 && x.r.height > 0 && (x.r.height < 43.5 || x.r.width < 43.5)).map((x) => `${x.n} ${Math.round(x.r.width)}x${Math.round(x.r.height)}`));
        check(small.length === 0, `${at}: controls under 44px: ${small.slice(0, 6).join(', ')}`);
        const header = await page.evaluate(() => { const h = document.querySelector('header > div'); return h.scrollWidth - h.clientWidth; });
        check(header <= 0, `${at}: the header overflows by ${header}px`);
      }
      check(await pageOverflow(page) <= 0, `${at}: the page scrolls sideways by ${await pageOverflow(page)}px`);
      const wide = await page.$$eval('[data-slot=ai-usage] *', (els) => els.filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5 && !e.closest('[data-slot=usage-grid], .bz-grid-root, [data-slot=usage-export-grid]')).length);
      check(wide === 0, `${at}: ${wide} elements pass the right edge`);
      check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
      await context.close();
    }
  }

  // (3) Landscape on a phone: the page still fits sideways.
  {
    const { page, context, errors, t0 } = await open({ width: 844, height: 390 }, themes[0], { isMobile: true, hasTouch: true });
    await loaded(page, 'landscape', t0);
    check(await pageOverflow(page) <= 0, `landscape: the page scrolls sideways by ${await pageOverflow(page)}px`);
    check(errors.length === 0, `landscape console errors: ${errors.join(' | ')}`);
    await context.close();
  }
  console.log('timings', JSON.stringify(timings));
} catch (e) {
  fail(String(e.stack ?? e));
} finally {
  await browser.close();
  server.close();
}
