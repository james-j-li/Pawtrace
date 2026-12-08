// Browser checks for the /flow demo (PtAgentDebugger beside BzChat), with ?fast=1 so the scripted
// agent's waits are short: run (a) through its approval to "Done" with call counts on the nodes, a
// tool's input and output in the detail pane, the blocked run, the replay scrubber, the waterfall,
// no running animation under reduced motion; on phones (360 and 390 px, touch) the Chat | Flow panes,
// the status pill, 40px touch targets, the details' bottom sheet, the step strip that scrolls inside
// itself and no sideways page scrolling; in landscape and on a tablet, the panes and a whole run.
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
// Attached, not visible: on a phone the flow may be in the hidden pane.
const finished = (page) => page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 20000, state: 'attached' });
const pageOverflow = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const box = (page, selector) => page.$eval(selector, (e) => {
  const r = e.getBoundingClientRect();
  return { top: r.top, bottom: r.bottom, left: r.left, right: r.right, width: r.width, height: r.height };
});

// The controls a finger must hit: in the flow, the debugger's tabs, the pane switch and its pill,
// and the site header. Each visible one must be at least 40x40 CSS px on a touch screen.
const touchScope = [
  '[data-slot=agent-flow] :is(button, a, [role=slider], [role=radio], [role=tab])',
  '[data-slot=debugger-tabs] [role=tab]',
  '[data-slot=workspace-switch] [role=radio]',
  '[data-slot=workspace-status]',
  'header :is(a, button, [role=radio])',
].join(', ');
// BlaizioNw-owned controls Pawtrace cannot size. None is inside the scope above today; the chat's
// copy-reply button (BzChat's reply actions) would be one, which is why the chat is not in it.
const blaizioOwned = [];
const smallTargets = (page, scope = touchScope) => page.$$eval(scope, (els, skip) => els
  .filter((e) => !skip.some((s) => e.matches(s)))
  .filter((e) => {
    const r = e.getBoundingClientRect();
    return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden' && (r.width < 39.5 || r.height < 39.5);
  })
  .map((e) => `${e.getAttribute('data-slot') ?? e.tagName.toLowerCase()}[${e.getAttribute('aria-label') ?? e.textContent.trim().slice(0, 20)}] ${Math.round(e.getBoundingClientRect().width)}x${Math.round(e.getBoundingClientRect().height)}`), blaizioOwned);
const ask = (page, n) => page.click(`[data-slot=chat-suggestions] button >> nth=${n}`);

async function open(viewport, options = {}) {
  const context = await browser.newContext({ viewport, ...options });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(String(e)));
  await page.goto(url + 'flow?fast=1');
  // On a phone the flow waits in the hidden pane (no nodes until it shows): wait for the layout.
  await page.waitForSelector('[data-slot=agent-workspace][data-layout=split] [data-slot=flow-node][data-node=agent], [data-slot=agent-workspace][data-layout=panes] [data-slot=agent-flow]', { state: 'attached' });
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

  // ---- phone: the Chat | Flow panes, touch targets, the bottom sheet, the step strip -------------
  for (const viewport of [{ width: 360, height: 740 }, { width: 390, height: 844 }]) {
    const at = `phone ${viewport.width}`;
    const { page, context, errors } = await open(viewport, { isMobile: true, hasTouch: true });
    const noOverflow = async (when) => {
      const overflow = await pageOverflow(page);
      check(overflow <= 0, `${at} ${when}: the page scrolls sideways by ${overflow}px`);
    };
    const bigEnough = async (when) => {
      const small = await smallTargets(page);
      check(small.length === 0, `${at} ${when}: touch targets under 40x40: ${small.join(', ')}`);
    };

    // The pane switch, the chat first.
    check(await page.getAttribute('[data-slot=agent-workspace]', 'data-layout') === 'panes', `${at}: no pane switch`);
    check(await page.isVisible('[data-slot=workspace-chat]') && !(await page.isVisible('[data-slot=workspace-flow]')), `${at}: the chat pane is not the one shown`);
    await noOverflow('start');
    await bigEnough('start');
    await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-canvas][data-layout=vertical]');
    check(!(await page.isVisible('[data-slot=workspace-chat]')), `${at}: the chat still shows beside the flow`);
    await bigEnough('blueprint');
    await page.tap('[data-slot=workspace-switch] [data-value=chat]');
    await page.waitForSelector('[data-slot=workspace-chat][data-active=true]');

    // A run: the status pill above the prompt box, live.
    await page.tap('[data-slot=chat-suggestions] button >> nth=0');
    await page.waitForSelector('[data-slot=workspace-status] [data-slot=workspace-status-live]');
    check((await page.textContent('[data-slot=workspace-status-text]')).length > 0, `${at}: the pill says nothing`);
    const [pill, composer] = await Promise.all([box(page, '[data-slot=workspace-status]'), box(page, '[data-slot=chat-composer]')]);
    check(pill.bottom <= composer.top + 1, `${at}: the pill is not above the prompt box`);
    await noOverflow('mid-run');
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.waitForFunction(() => document.querySelector('[data-slot=workspace-status-text]')?.textContent === 'Waiting for approval');
    if (shots) await page.screenshot({ path: join(shots, `flow-phone-${viewport.width}-chat.png`) });

    // The pill opens the flow; the node the agent is in is in view; the status line leads back.
    await page.tap('[data-slot=workspace-status]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true]');
    await page.waitForTimeout(900);
    const [pane, active] = await Promise.all([box(page, '[data-slot=workspace-flow]'), box(page, '[data-slot=flow-node][data-node="tool:issue_refund"]')]);
    check(active.bottom > pane.top && active.top < pane.bottom, `${at}: the active node is not scrolled into view`);
    check(await page.$('[data-slot=flow-replay-slider] [role=slider][aria-disabled=true]') !== null, `${at}: the replay slider is not aria-disabled while live`);
    await page.$eval('[data-slot=workspace-flow]', (e) => { e.style.scrollBehavior = 'auto'; e.scrollTop = 0; });
    await bigEnough('flow, live');
    await noOverflow('flow, live');
    await page.tap('[data-slot=flow-status-answer]');
    await page.waitForSelector('[data-slot=workspace-chat][data-active=true] [data-slot=approval] button');

    // Approve from the chat; the run finishes and the pill says so.
    await page.tap('[data-slot=approval] button >> text=Approve');
    await finished(page);
    await page.waitForFunction(() => /^Done in /.test(document.querySelector('[data-slot=workspace-status-text]')?.textContent ?? ''));
    check(await page.$('[data-slot=workspace-status-live]') === null, `${at}: the pill still pulses after the run`);
    await noOverflow('finished');

    // The flow, finished: the steps in one row that scrolls inside itself.
    await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-step-strip]');
    check(await page.getAttribute('[data-slot=flow-canvas]', 'data-layout') === 'vertical', `${at}: the spine is not vertical`);
    const strip = await page.$eval('[data-slot=flow-step-strip]', (e) => {
      const before = e.getBoundingClientRect().height;
      e.style.scrollBehavior = 'auto';
      e.scrollLeft = 200;
      return { scrolls: e.scrollWidth > e.clientWidth, left: e.scrollLeft, overflowX: getComputedStyle(e).overflowX, height: before };
    });
    check(strip.scrolls && strip.left > 0 && strip.overflowX === 'auto', `${at}: the step strip does not scroll sideways inside itself (${JSON.stringify(strip)})`);
    check(strip.height < 70, `${at}: the step strip wraps (${strip.height}px tall)`);
    check(await page.$('[data-slot=flow-step-strip] [data-slot=flow-step-group]') !== null, `${at}: the hand-off's steps are not grouped`);
    await noOverflow('strip scrolled');
    await page.$eval('[data-slot=flow-step-strip]', (e) => { e.scrollLeft = 0; });
    await bigEnough('flow, finished');
    const wide = await page.$$eval('[data-slot=flow-node], [data-slot=flow-detail], [data-slot=flow-steps]', (els) =>
      els.filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5).map((e) => e.getAttribute('data-node') ?? e.getAttribute('data-slot')));
    check(wide.length === 0, `${at}: past the right edge: ${wide.join(', ')}`);

    // A node opens its details in a bottom sheet, its step chip scrolls into the strip's view.
    await page.$eval('[data-slot=flow-node][data-node="tool:issue_refund"]', (e) => e.scrollIntoView({ block: 'center' }));
    await page.tap('[data-slot=flow-node][data-node="tool:issue_refund"]');
    await page.waitForSelector('[data-slot=flow-detail-sheet] [data-slot=flow-detail][data-node="tool:issue_refund"] [data-slot=flow-call-output]');
    check((await page.textContent('[data-slot=flow-detail-sheet] [data-slot=flow-call-input]')).length > 0, `${at}: the sheet has no input`);
    const sheet = await box(page, '[data-slot=flow-detail-sheet]');
    check(sheet.bottom >= viewport.height - 1 && sheet.height <= viewport.height * 0.86, `${at}: the sheet is not a bottom sheet under 85% (${JSON.stringify(sheet)})`);
    await page.waitForTimeout(500);
    const chip = await page.$eval('[data-slot=flow-step-strip]', (s) => {
      const c = s.querySelector('[data-slot=flow-step][aria-pressed=true]');
      if (!c) return null;
      const a = s.getBoundingClientRect(), b = c.getBoundingClientRect();
      return { inView: b.left >= a.left - 1 && b.right <= a.right + 1, scrolled: s.scrollLeft };
    });
    check(chip?.inView && chip.scrolled > 0, `${at}: the selected node's chip is not scrolled into view (${JSON.stringify(chip)})`);
    await noOverflow('details open');
    const sheetSmall = await smallTargets(page, '[data-slot=flow-detail-sheet] :is(button, a, [role=button])');
    check(sheetSmall.length === 0, `${at}: touch targets in the sheet under 40x40: ${sheetSmall.join(', ')}`);
    if (shots) await page.screenshot({ path: join(shots, `flow-phone-${viewport.width}-sheet.png`) });
    await page.tap('[data-slot=flow-detail-close]');
    await page.waitForSelector('[data-slot=flow-detail-sheet]', { state: 'detached' });
    check(await page.isVisible('[data-slot=workspace-flow][data-active=true]'), `${at}: closing the sheet left the flow`);

    // The waterfall.
    await page.$eval('[data-slot=workspace-flow]', (e) => { e.style.scrollBehavior = 'auto'; e.scrollTop = 0; });
    await page.tap('[data-tab=waterfall]');
    await page.waitForSelector('[data-slot=waterfall-row]');
    check((await page.$$('[data-slot=waterfall-row]')).length === 14, `${at}: waterfall rows`);
    await noOverflow('waterfall');
    const rows = await page.$$eval('[data-slot=waterfall-row] > button', (els) => els.filter((e) => e.getBoundingClientRect().height < 39.5).length);
    check(rows === 0, `${at}: ${rows} waterfall rows under 40px`);
    const bars = await page.$$eval('[data-slot=waterfall-bar]', (els) => Math.min(...els.map((e) => e.parentElement.getBoundingClientRect().width)));
    check(bars >= 100, `${at}: the waterfall's bars have ${bars}px`);
    check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- landscape phone and tablet: the pane switch, a whole run ----------------------------------
  for (const viewport of [{ width: 844, height: 390 }, { width: 768, height: 1024 }]) {
    const at = `${viewport.width}x${viewport.height}`;
    const { page, context, errors } = await open(viewport, { isMobile: true, hasTouch: true });
    check(await page.isVisible('[data-slot=workspace-switch]'), `${at}: no pane switch`);
    const composer = await box(page, '[data-slot=chat-composer]');
    check(composer.bottom <= viewport.height + 1 && composer.top > 0, `${at}: the prompt box is off screen`);
    await page.tap('[data-slot=chat-suggestions] button >> nth=0');
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.tap('[data-slot=approval] button >> text=Approve');
    await finished(page);
    check(/^Done in /.test(await page.textContent('[data-slot=workspace-status-text]')), `${at}: the run did not finish`);
    await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-canvas]');
    const overflow = await pageOverflow(page);
    check(overflow <= 0, `${at}: the page scrolls sideways by ${overflow}px`);
    const small = await smallTargets(page);
    check(small.length === 0, `${at}: touch targets under 40x40: ${small.join(', ')}`);
    check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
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
