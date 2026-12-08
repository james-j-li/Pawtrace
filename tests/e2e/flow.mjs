// Browser checks for the /flow demo (PtAgentDebugger beside BzChat), with ?fast=1 so the scripted
// agent's waits are short: run (a) through its approval to "Done" with call counts on the nodes, a
// tool's input and output in the detail pane, the blocked run, the replay scrubber, the waterfall,
// no sideways scrolling on a 390px phone, and no running animation under reduced motion.
// Usage (from the repo root, after publishing the site):
//   node tests/e2e/flow.mjs artifacts/site [screenshots-dir]
import { join } from 'node:path';
import { serve, playwright, checker } from './serve.mjs';

const root = process.argv[2] ?? 'artifacts/site';
const shots = process.argv[3];
const { server, url } = serve(root);
const { chromium } = playwright();
const { fail, check } = checker();
const browser = await chromium.launch();

const status = (page) => page.textContent('[data-slot=flow-status-text]');
const nodeState = (page, id) => page.getAttribute(`[data-slot=flow-node][data-node="${id}"]`, 'data-state');
const nodeCount = (page, id) => page.getAttribute(`[data-slot=flow-node][data-node="${id}"]`, 'data-count');
const finished = (page) => page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 20000 });
const ask = (page, n) => page.click(`[data-slot=chat-suggestions] button >> nth=${n}`);

async function open(viewport, options = {}) {
  const context = await browser.newContext({ viewport, ...options });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(String(e)));
  await page.goto(url + 'flow?fast=1');
  await page.waitForSelector('[data-slot=flow-node][data-node=agent]');
  return { page, context, errors };
}

try {
  // ---- desktop: run (a), detail, replay, waterfall -----------------------------------------------
  {
    const { page, context, errors } = await open({ width: 1280, height: 900 });
    check((await status(page)).includes('no run yet'), 'blueprint: status');
    check((await page.$$('[data-slot=flow-node]')).length === 12, 'blueprint: nodes missing');
    check(await page.getAttribute('[data-slot=flow-canvas]', 'data-layout') === 'horizontal', 'desktop: the spine is not horizontal');

    await ask(page, 0);
    // Live: the approval waits, the refund tool's node says so.
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.waitForFunction(() => document.querySelector('[data-slot=flow-status-text]')?.textContent === 'Waiting for approval');
    check(await nodeState(page, 'tool:issue_refund') === 'active', 'approval: the gated tool is not active');
    check(await page.$('[data-slot=flow-edge-active][data-to="tool:issue_refund"]') !== null, 'approval: the edge into the tool is not active');
    check(await page.$('[data-slot=flow-replay-slider] [data-disabled], [data-slot=flow-replay-slider][data-disabled]') !== null, 'live: replay not disabled');

    // Approve from the chat; the run finishes.
    await page.click('[data-slot=approval] button >> text=Approve');
    await finished(page);
    check(/^Done in /.test(await status(page)), `run (a): status "${await status(page)}"`);
    for (const id of ['tool:lookup_customer', 'tool:query_orders', 'tool:issue_refund', 'sub:Billing specialist', 'guard:PII filter', 'guard:Policy and tone check']) {
      check(await nodeState(page, id) === 'done', `run (a): ${id} not done`);
      check(await nodeCount(page, id) === '1', `run (a): ${id} count ${await nodeCount(page, id)}`);
    }
    check(await nodeCount(page, 'agent') === '3', 'run (a): model calls');
    check(await nodeState(page, 'tool:track_shipment') === 'idle', 'run (a): an unused tool is not idle');
    check(await page.getAttribute('[data-slot=flow-sub-tool][data-node="sub:Billing specialist/tool:get_invoice"]', 'data-state') === 'done', 'run (a): sub-agent tool');
    check((await page.$$('[data-slot=flow-step]')).length === 14, `run (a): ${(await page.$$('[data-slot=flow-step]')).length} step chips`);
    check(await page.$('[data-slot=flow-step-group]') !== null, 'run (a): the hand-off\'s steps are not grouped');

    // A tool's input and output in the detail pane.
    await page.click('[data-slot=flow-node][data-node="tool:query_orders"]');
    await page.waitForSelector('[data-slot=flow-detail][data-node="tool:query_orders"] [data-slot=flow-call]');
    check((await page.textContent('[data-slot=flow-call] [data-slot=flow-call-input]')).includes('cus_3318'), 'detail: input');
    check((await page.textContent('[data-slot=flow-call] [data-slot=flow-call-output]')).includes('delivered'), 'detail: output');
    check(await page.$('[data-slot=flow-detail-parameters]') !== null, 'detail: parameters');
    if (shots) await page.screenshot({ path: join(shots, 'flow-finished.png') });

    // A step chip selects its node and its call.
    await page.click('[data-slot=flow-step][data-kind=agent]');
    await page.waitForSelector('[data-slot=flow-detail][data-node="sub:Billing specialist"]');
    check(await page.$('[data-slot=flow-call].border-ring') !== null, 'chip: its call is not marked');

    // Replay: the start shows nothing done, the end everything.
    await page.focus('[data-slot=flow-replay-slider] [data-slot=slider-thumb]');
    await page.keyboard.press('Home');
    await page.waitForFunction(() => document.querySelector('[data-node="tool:query_orders"]')?.getAttribute('data-state') === 'idle');
    check(!/^Done/.test(await status(page)), 'replay: status at the start');
    check(await page.$('[data-slot=flow-replay][data-replaying=true]') !== null, 'replay: not replaying');
    await page.click('[data-slot=flow-replay-play]');
    await page.waitForFunction(() => document.querySelector('[data-node="tool:lookup_customer"]')?.getAttribute('data-state') !== 'idle', null, { timeout: 10000 });
    await page.keyboard.press('End');
    await page.focus('[data-slot=flow-replay-slider] [data-slot=slider-thumb]');
    await page.keyboard.press('End');
    await page.waitForFunction(() => document.querySelector('[data-node="tool:query_orders"]')?.getAttribute('data-state') === 'done', null, { timeout: 10000 });

    // The waterfall.
    await page.click('[data-tab=waterfall]');
    await page.waitForSelector('[data-slot=waterfall-row]');
    check((await page.$$('[data-slot=waterfall-row]')).length === 14, 'waterfall: rows');
    await page.click('[data-slot=waterfall-row][data-step-id=c2] button');
    await page.waitForSelector('[data-slot=waterfall-detail] [data-slot=waterfall-output]');
    check(errors.length === 0, `desktop console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- the blocked run and the failing tool ------------------------------------------------------
  {
    const { page, context, errors } = await open({ width: 1280, height: 900 });
    await ask(page, 2);
    await finished(page);
    check((await status(page)).startsWith('Blocked by Prompt-injection check'), `blocked: status "${await status(page)}"`);
    check(await nodeState(page, 'guard:Prompt-injection check') === 'error', 'blocked: guardrail not in error');
    check(await nodeState(page, 'guard:PII filter') === 'done', 'blocked: the first check did not pass');
    check(await nodeState(page, 'agent') === 'idle', 'blocked: the agent was reached');
    check((await page.textContent('[data-node="guard:Prompt-injection check"] [data-slot=flow-guard-result]')).includes('blocked'), 'blocked: no "blocked" word');
    if (shots) await page.screenshot({ path: join(shots, 'flow-blocked.png') });

    await page.click('#chat-new');
    await ask(page, 1);
    await finished(page);
    check(await nodeState(page, 'tool:track_shipment') === 'error', 'recover: the failed tool');
    check(await nodeState(page, 'tool:query_orders') === 'done', 'recover: the fallback tool');
    check(/^Done in /.test(await status(page)), 'recover: status');
    check(errors.length === 0, `blocked run console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- phone: vertical, nothing wider than the screen ---------------------------------------------
  {
    const { page, context, errors } = await open({ width: 390, height: 844 }, { isMobile: true, hasTouch: true });
    check(await page.getAttribute('[data-slot=flow-canvas]', 'data-layout') === 'vertical', 'phone: the spine is not vertical');
    await ask(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.click('[data-slot=approval] button >> text=Approve');
    await finished(page);
    await page.click('[data-slot=flow-node][data-node="tool:query_orders"]');
    await page.waitForTimeout(300);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    check(overflow <= 0, `phone: the page scrolls sideways by ${overflow}px`);
    const wide = await page.$$eval('[data-slot=flow-node], [data-slot=flow-detail], [data-slot=flow-step]', (els) =>
      els.filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5).map((e) => e.getAttribute('data-node') ?? e.getAttribute('data-slot')));
    check(wide.length === 0, `phone: past the right edge: ${wide.join(', ')}`);
    if (shots) await page.screenshot({ path: join(shots, 'flow-phone.png'), fullPage: true });
    check(errors.length === 0, `phone console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- reduced motion: nothing animates in the flow, mid-run ------------------------------------
  {
    const { page, context } = await open({ width: 1280, height: 900 }, { reducedMotion: 'reduce' });
    await ask(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.waitForSelector('[data-slot=flow-edge-active]');
    await page.waitForTimeout(400);
    const running = await page.evaluate(() => document.getAnimations()
      .filter((a) => a.playState === 'running' && a.constructor.name === 'CSSAnimation' && a.effect?.target?.closest?.('[data-slot=agent-flow]'))
      .map((a) => a.animationName));
    check(running.length === 0, `reduced motion: running animations ${running.join(', ')}`);
    await context.close();
  }

  // And with motion allowed, the active node pulses and its edge flows.
  {
    const { page, context } = await open({ width: 1280, height: 900 });
    await ask(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.waitForSelector('[data-slot=flow-edge-active]');
    const names = await page.evaluate(() => document.getAnimations().filter((a) => a.playState === 'running').map((a) => a.animationName));
    check(names.includes('pt-pulse') && names.includes('pt-dash'), `motion: expected pt-pulse and pt-dash, got ${names.join(', ')}`);
    await context.close();
  }
} catch (e) {
  fail(String(e));
} finally {
  await browser.close();
  server.close();
}
