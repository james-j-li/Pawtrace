// Screenshots of the /flow demo in its states, themes and sizes, for reviewing the design.
// Usage (after publishing the site, see CONTRIBUTING.md):
//   node tools/screenshots.mjs artifacts/site out-dir [filter]
// Desktop shots are 1280 px wide at device scale 2 (tall, so the whole debugger shows); phone shots
// are 390 px wide at scale 1. Not part of CI.
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { serve, playwright } from '../tests/e2e/serve.mjs';

const root = process.argv[2] ?? 'artifacts/site';
const out = process.argv[3] ?? 'artifacts/shots';
const filter = process.argv[4] ?? '';
mkdirSync(out, { recursive: true });
const { server, url } = serve(root);
const { chromium } = playwright();
const browser = await chromium.launch();

const themes = { 'calm-light': ['light', 'calm'], 'nova-dark': ['dark', 'nova'], 'nova-light': ['light', 'nova'], 'calm-dark': ['dark', 'calm'] };
const devices = { desktop: { viewport: { width: 1280, height: 1500 }, deviceScaleFactor: 2 }, phone: { viewport: { width: 390, height: 844 }, deviceScaleFactor: 1 } };

async function open(device, theme, fast) {
  const page = await browser.newPage(devices[device]);
  const [mode, preset] = themes[theme];
  await page.addInitScript(([m, p]) => { localStorage.setItem('blaizio-theme', m); localStorage.setItem('blaizio-preset', p); }, [mode, preset]);
  await page.goto(url + 'flow' + (fast ? '?fast=1' : ''));
  await page.waitForSelector('[data-slot=agent-flow] [data-slot=flow-node]');
  await page.waitForTimeout(400);
  return page;
}

const send = (page, n) => page.click(`[data-slot=chat-suggestions] button >> nth=${n}`);
const settle = (page) => page.waitForTimeout(500);
async function shoot(page, name, device) {
  if (device === 'phone') {
    // The debugger at the top of the screen, as a person scrolls to it, and the whole page.
    await page.$eval('#debugger', (e) => e.scrollIntoView({ block: 'start' }));
    await page.evaluate(() => window.scrollBy(0, -64));
    await page.waitForTimeout(250);
    await page.screenshot({ path: join(out, name + '.png') });
    await page.evaluate(() => window.scrollTo(0, 0));
    await page.waitForTimeout(250);
    await page.screenshot({ path: join(out, name + '-full.png'), fullPage: true });
  } else {
    await page.screenshot({ path: join(out, name + '.png') });
  }
  console.log('wrote', name);
}

const shots = {
  async blueprint(device, theme) {
    const page = await open(device, theme, true);
    await shoot(page, `blueprint-${device}-${theme}`, device);
    await page.close();
  },
  async midrun(device, theme) {
    const page = await open(device, theme, false);
    await send(page, 0);
    await page.waitForSelector('[data-node="tool:query_orders"][data-state=active]', { timeout: 15000 });
    await page.waitForTimeout(150);
    await shoot(page, `midrun-${device}-${theme}`, device);
    await page.close();
  },
  async approval(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 15000 });
    await settle(page);
    await shoot(page, `approval-${device}-${theme}`, device);
    await page.close();
  },
  async finished(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 0);
    await page.click('[data-slot=approval] button >> nth=0', { timeout: 15000 });
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 15000 });
    await page.click('[data-node="tool:query_orders"]');
    await settle(page);
    await shoot(page, `finished-${device}-${theme}`, device);
    await page.close();
  },
  async blocked(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 2);
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 15000 });
    await page.click('[data-node="guard:Prompt-injection check"]');
    await settle(page);
    await shoot(page, `blocked-${device}-${theme}`, device);
    await page.close();
  },
  async waterfall(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 1);
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 15000 });
    await page.click('[data-tab=waterfall]');
    await page.waitForSelector('[data-slot=waterfall-row]');
    await page.click('[data-slot=waterfall-row][data-status=failed] button');
    await settle(page);
    await shoot(page, `waterfall-${device}-${theme}`, device);
    await page.close();
  },
};

const plan = [];
for (const name of Object.keys(shots)) {
  plan.push([name, 'desktop', 'calm-light'], [name, 'desktop', 'nova-dark'], [name, 'phone', 'calm-light']);
}
plan.push(['finished', 'desktop', 'nova-light'], ['finished', 'desktop', 'calm-dark'], ['finished', 'phone', 'nova-dark']);

try {
  for (const [name, device, theme] of plan) {
    if (filter && !`${name}-${device}-${theme}`.includes(filter)) continue;
    try { await shots[name](device, theme); } catch (e) { console.error('FAIL', name, device, theme, String(e).split('\n')[0]); process.exitCode = 1; }
  }
} finally {
  await browser.close();
  server.close();
}
