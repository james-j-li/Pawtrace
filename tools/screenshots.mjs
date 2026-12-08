// Screenshots of the /flow demo in its states, themes and sizes, for reviewing the design.
// Usage (after publishing the site, see CONTRIBUTING.md):
//   node tools/screenshots.mjs artifacts/site out-dir [filter]
// Desktop shots are 1280 px wide at device scale 2 (tall, so the whole debugger shows). Phone shots
// are the screen a person sees (viewport-sized, touch, scale 2) of the Chat and Flow panes: 390 px in
// Nova Calm light and Nova dark, plus 360 px and a phone held sideways. Not part of CI.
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
const touch = { isMobile: true, hasTouch: true, deviceScaleFactor: 2 };
const devices = {
  desktop: { viewport: { width: 1280, height: 1500 }, deviceScaleFactor: 2 },
  phone: { viewport: { width: 390, height: 844 }, ...touch },
  small: { viewport: { width: 360, height: 740 }, ...touch },
  landscape: { viewport: { width: 844, height: 390 }, ...touch },
};

async function open(device, theme, fast) {
  const page = await (await browser.newContext(devices[device])).newPage();
  const [mode, preset] = themes[theme];
  await page.addInitScript(([m, p]) => { localStorage.setItem('blaizio-theme', m); localStorage.setItem('blaizio-preset', p); }, [mode, preset]);
  await page.goto(url + 'flow' + (fast ? '?fast=1' : ''));
  await page.waitForSelector('[data-slot=agent-workspace][data-layout]');
  await page.waitForTimeout(400);
  return page;
}

const send = (page, n) => page.click(`[data-slot=chat-suggestions] button >> nth=${n}`);
const settle = (page) => page.waitForTimeout(500);
const narrow = (device) => device !== 'desktop';
const attached = { state: 'attached', timeout: 15000 };
async function pane(page, name) {
  await page.tap(`[data-slot=workspace-switch] [data-value=${name}]`);
  await page.waitForSelector(`[data-slot=workspace-${name}][data-active=true]`);
}
async function shoot(page, name) {
  await page.screenshot({ path: join(out, name + '.png') });
  console.log('wrote', name);
}

// The phone's screens, in the order a person meets them.
async function phone(device, theme) {
  const at = `${device}-${theme}`;
  let page = await open(device, theme, false);
  await shoot(page, `p1-chat-start-${at}`);
  await send(page, 0);
  // The flow waits in the hidden pane (no nodes yet): the pill says where the agent is.
  await page.waitForFunction(() => document.querySelector('[data-slot=workspace-status-text]')?.textContent === 'Calling query_orders', null, { timeout: 15000 });
  await page.waitForTimeout(150);
  await shoot(page, `p2-chat-midrun-${at}`);
  await pane(page, 'flow');
  await page.waitForTimeout(700);
  await shoot(page, `p4-flow-midrun-${at}`);
  await pane(page, 'chat');
  await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
  await settle(page);
  await shoot(page, `p3-chat-approval-${at}`);
  await pane(page, 'flow');
  await page.$eval('[data-slot=workspace-flow]', (e) => { e.style.scrollBehavior = 'auto'; e.scrollTop = 0; });
  await settle(page);
  await shoot(page, `p4b-flow-approval-${at}`);
  await page.close();

  page = await open(device, theme, true);
  await send(page, 0);
  await page.click('[data-slot=approval] button >> nth=0', { timeout: 15000 });
  await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', attached);
  await pane(page, 'flow');
  await page.$eval('[data-slot=flow-steps]', (e) => e.scrollIntoView({ block: 'end' }));
  await settle(page);
  await shoot(page, `p5-flow-finished-${at}`);
  await page.tap('[data-node="tool:query_orders"]');
  await page.waitForSelector('[data-slot=flow-detail-sheet] [data-slot=flow-call]');
  await page.waitForTimeout(700);
  await shoot(page, `p6-sheet-${at}`);
  await page.tap('[data-slot=flow-detail-close]');
  await page.waitForSelector('[data-slot=flow-detail-sheet]', { state: 'detached' });
  await page.$eval('[data-slot=workspace-flow]', (e) => { e.style.scrollBehavior = 'auto'; e.scrollTop = 0; });
  await page.tap('[data-tab=waterfall]');
  await page.waitForSelector('[data-slot=waterfall-row]');
  await settle(page);
  await shoot(page, `p7-waterfall-${at}`);
  await page.close();
}

const shots = {
  async blueprint(device, theme) {
    const page = await open(device, theme, true);
    await shoot(page, `blueprint-${device}-${theme}`);
    await page.close();
  },
  async midrun(device, theme) {
    const page = await open(device, theme, false);
    await send(page, 0);
    await page.waitForSelector('[data-node="tool:query_orders"][data-state=active]', { timeout: 15000 });
    await page.waitForTimeout(150);
    await shoot(page, `midrun-${device}-${theme}`);
    await page.close();
  },
  async approval(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 15000 });
    await settle(page);
    await shoot(page, `approval-${device}-${theme}`);
    await page.close();
  },
  async finished(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 0);
    await page.click('[data-slot=approval] button >> nth=0', { timeout: 15000 });
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 15000 });
    await page.click('[data-node="tool:query_orders"]');
    await settle(page);
    await shoot(page, `finished-${device}-${theme}`);
    await page.close();
  },
  async blocked(device, theme) {
    const page = await open(device, theme, true);
    await send(page, 2);
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 15000 });
    await page.click('[data-node="guard:Prompt-injection check"]');
    await settle(page);
    await shoot(page, `blocked-${device}-${theme}`);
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
    await shoot(page, `waterfall-${device}-${theme}`);
    await page.close();
  },
};

shots.phone = phone;
const plan = [];
for (const name of Object.keys(shots).filter((n) => n !== 'phone')) {
  plan.push([name, 'desktop', 'calm-light'], [name, 'desktop', 'nova-dark']);
}
plan.push(['finished', 'desktop', 'nova-light'], ['finished', 'desktop', 'calm-dark']);
plan.push(['phone', 'phone', 'calm-light'], ['phone', 'phone', 'nova-dark'], ['phone', 'small', 'calm-light'], ['phone', 'landscape', 'nova-dark']);

try {
  for (const [name, device, theme] of plan) {
    if (filter && !`${name}-${device}-${theme}`.includes(filter)) continue;
    try { await shots[name](device, theme); } catch (e) { console.error('FAIL', name, device, theme, String(e).split('\n')[0]); process.exitCode = 1; }
  }
} finally {
  await browser.close();
  server.close();
}
