// Browser checks for the /flow demo (PtAgentDebugger beside BzChat), with ?fast=1 so the scripted
// agent's waits are short: run (a) through its approval to "Done" with call counts on the nodes, a
// tool's input and output in the detail pane, the blocked run, the replay scrubber, the waterfall,
// no running animation under reduced motion; on phones (360 and 390 px, touch) the Chat | Flow panes,
// the status pill, 40px touch targets, the details' bottom sheet, the step strip that scrolls inside
// itself and no sideways page scrolling; in landscape and on a tablet, the panes and a whole run.
// And the review fixes: the scenarios stay one press away (quick prompts), a new or picked run is shown
// live whatever the replay said, Stop reads as stopped (not done, not failed), a rejected approval as a
// tool that did not run, the replay slider's keys, names that never truncate on a desktop, a phone page
// exactly as tall as the screen, the chat header's subtitle that hides rather than being cut. And a
// phone that must not get stuck: the focus leaves a pane that hides and the page stays at the top,
// following a run never scrolls the page, the details sheet closes (its button, the overlay, Escape,
// a swipe) leaving nothing behind, and on short screens the transcript keeps its room.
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
  '[data-slot=quick-prompts] button',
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
const nodeNames = (page) => page.$$eval('[data-slot=flow-node-name]', (els) => els
  .filter((e) => e.scrollHeight > e.clientHeight + 1 || e.scrollWidth > e.clientWidth + 1)
  .map((e) => e.textContent));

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
    check(['horizontal', 'compact'].includes(await page.getAttribute('[data-slot=flow-canvas]', 'data-layout')), 'desktop: the spine does not run left to right');
    check(await page.$('[data-slot=quick-prompts]') === null, 'quick prompts: shown beside the welcome\'s own suggestions');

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

    // The scenarios stay one press away once the chat has messages.
    check((await page.$$('[data-slot=quick-prompts] button')).length === 3, 'quick prompts: not three after the first run');
    check(await page.$('[data-slot=quick-prompts] button:not([disabled])') !== null, 'quick prompts: disabled after the run');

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

    // The slider's keys: an arrow moves 1% of the run, PageUp and PageDown 10%, Home and End the ends.
    const thumb = '[data-slot=flow-replay-slider] [data-slot=slider-thumb]';
    const now = () => page.getAttribute(thumb, 'aria-valuenow').then(Number);
    await page.focus(thumb);
    await page.keyboard.press('End');
    await page.waitForFunction((t) => document.querySelector(t)?.getAttribute('aria-valuenow') === '100', thumb);
    await page.keyboard.press('ArrowLeft');
    await page.waitForFunction((t) => document.querySelector(t)?.getAttribute('aria-valuenow') === '99', thumb).catch(() => {});
    check(await now() === 99, `slider: ArrowLeft moved to ${await now()} of 100`);
    await page.keyboard.press('PageDown');
    await page.waitForFunction((t) => document.querySelector(t)?.getAttribute('aria-valuenow') === '89', thumb).catch(() => {});
    check(await now() === 89, `slider: PageDown moved to ${await now()} of 100`);
    for (let i = 0; i < 9; i++) await page.keyboard.press('PageDown');
    await page.waitForTimeout(200);
    check(await now() === 0, `slider: ten PageDowns end at ${await now()}`);
    check(await page.$('[data-slot=agent-flow][data-state=replay]') !== null, 'slider: the flow does not say it replays');
    await page.keyboard.press('End');
    await page.waitForSelector('[data-slot=agent-flow][data-state=finished]');

    // A new run while the replay is scrubbed back: it shows live, not as of the old moment.
    await page.keyboard.press('Home');
    await page.waitForSelector('[data-slot=flow-replay][data-replaying=true]');
    await page.click('[data-slot=quick-prompts] [data-scenario=parcel]');
    await page.waitForFunction(() => document.querySelector('[data-slot=flow-replay-time]')?.textContent === 'Live', null, { timeout: 5000 }).catch(() => {});
    check(await page.textContent('[data-slot=flow-replay-time]') === 'Live', 'new run while scrubbed: the replay does not follow it live');
    check(await page.$('[data-slot=flow-replay][data-replaying=true]') === null, 'new run while scrubbed: still replaying');
    await finished(page);
    check(/^Done in /.test(await status(page)), `new run while scrubbed: status "${await status(page)}"`);
    check(await nodeState(page, 'tool:track_shipment') === 'error', 'new run while scrubbed: its failed tool is not shown');

    // Picking the earlier run while this one is scrubbed: the picked run shows whole, as it ended.
    await page.focus(thumb);
    await page.keyboard.press('Home');
    await page.waitForSelector('[data-slot=flow-replay][data-replaying=true]');
    await page.click('[data-slot=run-summary] >> nth=0');
    await page.waitForFunction(() => document.querySelector('[data-node="tool:issue_refund"]')?.getAttribute('data-state') === 'done', null, { timeout: 5000 }).catch(() => {});
    check(await nodeState(page, 'tool:issue_refund') === 'done' && await page.$('[data-slot=flow-replay][data-replaying=true]') === null,
      'picking a run while scrubbed: it is not shown as it ended');
    check((await page.$$('[data-slot=flow-step][data-step-id=c2] .font-mono')).length === 1 && (await page.textContent('[data-slot=flow-step][data-step-id=c2]')).includes('query_orders'),
      'picking a run: a step chip keeps the other run\'s name');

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

  // ---- a rejected approval: the tool did not run ---------------------------------------------------
  {
    const { page, context, errors } = await open({ width: 1440, height: 900 });
    await ask(page, 0);
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.click('[data-slot=approval] button >> text=Reject');
    await finished(page);
    check(/^Done in /.test(await status(page)), `rejected: status "${await status(page)}"`);
    check(await nodeState(page, 'tool:issue_refund') === 'rejected', `rejected: the refund tool is "${await nodeState(page, 'tool:issue_refund')}"`);
    check(await nodeCount(page, 'tool:issue_refund') === '0', 'rejected: the refund tool counts a call');
    check((await page.textContent('[data-node="tool:issue_refund"] [data-slot=flow-asks-first]')).includes('rejected'), 'rejected: the card does not say so');
    check((await page.textContent('[data-slot=summary-not-run]')).includes('issue_refund'), 'rejected: the summary does not list the tool as not run');
    check((await page.textContent('[data-slot=summary-rejected-note]')).includes('not executed'), 'rejected: the summary does not say the refund was not executed');
    check(await page.getAttribute('[data-slot=flow-step][data-kind=approval]', 'data-status') === 'rejected', 'rejected: the approval chip');
    if (shots) await page.screenshot({ path: join(shots, 'flow-rejected.png') });
    check(errors.length === 0, `rejected console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- Stop mid-run (the real waits, so a tool is running when Stop is pressed) --------------------
  {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await context.newPage();
    const errors = [];
    page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
    page.on('pageerror', (e) => errors.push(String(e)));
    await page.goto(url + 'flow');
    await page.waitForSelector('[data-slot=flow-node][data-node=agent]');
    await ask(page, 0);
    await page.waitForFunction(() => document.querySelector('[data-slot=flow-status-text]')?.textContent === 'Calling query_orders', null, { timeout: 20000 });
    await page.click('[data-slot=prompt-input-stop]');
    await finished(page);
    check(/^Stopped after /.test(await status(page)), `stopped: status "${await status(page)}"`);
    check(await page.getAttribute('[data-slot=flow-status]', 'data-tone') === 'stopped', 'stopped: tone');
    check(await nodeState(page, 'reply') === 'stopped', `stopped: Reply is "${await nodeState(page, 'reply')}"`);
    check(await nodeState(page, 'tool:query_orders') === 'stopped', `stopped: the running tool is "${await nodeState(page, 'tool:query_orders')}"`);
    check(await page.$('[data-slot=flow-node][data-state=error]') === null, 'stopped: a node shows as failed');
    check(await page.getAttribute('[data-slot=flow-step][data-step-id=c2]', 'data-status') === 'stopped', 'stopped: the running step\'s chip');
    check(await page.$('[data-slot=summary-stopped-note]') !== null, 'stopped: no note in the summary');
    if (shots) await page.screenshot({ path: join(shots, 'flow-stopped.png') });
    check(errors.length === 0, `stopped console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- desktops: names never truncate, the flow takes the room, the chat's subtitle --------------
  {
    let canvas1440 = 0;
    for (const width of [1024, 1280, 1440, 1920]) {
      const { page, context, errors } = await open({ width, height: 1000 });
      await ask(page, 0);
      await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
      await page.click('[data-slot=approval] button >> text=Approve');
      await finished(page);
      const layout = await page.getAttribute('[data-slot=flow-canvas]', 'data-layout');
      check(layout !== 'vertical', `${width}px: the flow runs top to bottom`);
      const cut = await nodeNames(page);
      check(cut.length === 0, `${width}px: names cut short: ${cut.join(', ')}`);
      const clipped = await page.$$eval('[data-slot=flow-node] .tabular-nums', (els) => els.filter((e) => {
        const r = e.getBoundingClientRect(), c = e.closest('[data-slot=flow-node]').getBoundingClientRect();
        return r.width > 0 && (r.right > c.right - 1 || e.scrollWidth > e.clientWidth + 1);
      }).map((e) => e.textContent));
      check(clipped.length === 0, `${width}px: durations clipped: ${clipped.join(', ')}`);
      const canvas = (await box(page, '[data-slot=flow-canvas]')).width;
      if (width === 1440) canvas1440 = canvas;
      if (width === 1920) check(canvas >= canvas1440, `1920px: the canvas (${canvas}px) is narrower than at 1440 (${canvas1440}px)`);
      const subtitle = await page.$eval('[data-slot=chat-subtitle]', (e) => ({ shown: getComputedStyle(e).display !== 'none', cut: e.scrollWidth > e.clientWidth + 1 }));
      check(!subtitle.cut, `${width}px: the chat's subtitle is cut short`);
      if (width === 1024 && shots) await page.screenshot({ path: join(shots, 'flow-1024.png') });
      check(errors.length === 0, `${width}px console errors: ${errors.join(' | ')}`);
      await context.close();
    }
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

    // The page is exactly as tall as the screen: nothing to scroll.
    const tall = await page.evaluate(() => { window.scrollTo(0, 10); return { over: document.documentElement.scrollHeight - window.innerHeight, y: window.scrollY }; });
    check(tall.over <= 0 && tall.y === 0, `${at}: the page is taller than the screen (${JSON.stringify(tall)})`);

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

    // The other scenarios, one tap away above the prompt box: one row that scrolls inside itself.
    const prompts = await page.$eval('[data-slot=quick-prompts]', (e) => ({ count: e.querySelectorAll('button').length, height: e.getBoundingClientRect().height, scrolls: e.scrollWidth > e.clientWidth, overflowX: getComputedStyle(e).overflowX }));
    check(prompts.count === 3 && prompts.height < 70 && (!prompts.scrolls || prompts.overflowX === 'auto'), `${at}: quick prompts (${JSON.stringify(prompts)})`);
    const [quick, composer2] = await Promise.all([box(page, '[data-slot=quick-prompts]'), box(page, '[data-slot=chat-composer]')]);
    check(quick.bottom <= composer2.top + 1, `${at}: the quick prompts are not above the prompt box`);
    await bigEnough('quick prompts');
    if (shots) await page.screenshot({ path: join(shots, `flow-phone-${viewport.width}-prompts.png`) });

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
    await page.tap('[data-slot=flow-detail-sheet-close]');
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

  // ---- a phone stuck after a pane switch (the iPhone report): focus, page scroll, the sheet --------
  // Safari on an iPhone does not move the focus to a tapped button, so the prompt box kept it inside the
  // hidden chat pane (the keyboard stayed up, and the page could be left offset once it closed). The
  // init script below does the same here: a press on a button does not take the focus.
  {
    const at = 'stuck 390';
    const { page, context, errors } = await open({ width: 390, height: 844 }, { isMobile: true, hasTouch: true });
    await page.evaluate(() => document.addEventListener('mousedown', (e) => { if (e.target.closest?.('button, [role=radio]')) e.preventDefault(); }, true));
    const field = '[data-slot=chat-composer] textarea';
    const settled = () => page.evaluate(() => ({
      field: document.activeElement === document.querySelector('[data-slot=chat-composer] textarea'),
      y: window.scrollY,
      main: document.getElementById('main').scrollTop,
    }));
    const overlays = () => page.evaluate(() => ({
      left: document.querySelectorAll('[data-slot=flow-detail-sheet], [data-drawer-overlay], [data-slot=dialog-overlay]').length,
      body: document.body.style.overflow,
      locked: document.body.hasAttribute('data-scroll-locked'),
    }));
    // The sheet leaves before its overlay has faded out: wait for both (a stuck one still fails below).
    const closed = () => page.waitForFunction(
      () => !document.querySelector('[data-slot=flow-detail-sheet], [data-drawer-overlay], [data-slot=dialog-overlay]'),
      null, { timeout: 5000 }).catch(() => {});
    check(await page.$eval('#main', (e) => getComputedStyle(e).overflowY) === 'clip', `${at}: the page's main is not clipped`);

    // (a) Typed with the keyboard, sent; the approval waits; Flow, then Chat, then Approve.
    await page.tap(field);
    await page.keyboard.type('My order #1042 arrived damaged, I want a refund');
    await page.keyboard.press('Enter');
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    check((await settled()).field, `${at}: the prompt box lost the focus before the switch (the check would prove nothing)`);
    await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true]');
    await page.waitForTimeout(400);
    const afterFlow = await settled();
    check(!afterFlow.field && afterFlow.y === 0 && afterFlow.main === 0, `${at}: after Flow, the focus or the scroll is left behind (${JSON.stringify(afterFlow)})`);
    await page.tap('[data-slot=workspace-switch] [data-value=chat]');
    await page.waitForSelector('[data-slot=workspace-chat][data-active=true] [data-slot=approval] button', { timeout: 5000 }).catch(() => {});
    check(await page.isVisible('[data-slot=workspace-chat][data-active=true]'), `${at}: Chat did not come back after Flow`);
    await page.tap('[data-slot=approval] button >> text=Approve');
    await finished(page);

    // (b) The same round trip through the status pill, after the finished run.
    await page.waitForFunction(() => /^Done in /.test(document.querySelector('[data-slot=workspace-status-text]')?.textContent ?? ''));
    await page.tap(field);
    check((await settled()).field, `${at}: the prompt box did not take the focus`);
    await page.tap('[data-slot=workspace-status]');
    await page.waitForSelector('[data-slot=workspace-flow][data-active=true]');
    await page.waitForTimeout(400);
    const afterPill = await settled();
    check(!afterPill.field && afterPill.y === 0 && afterPill.main === 0, `${at}: after the pill, the focus or the scroll is left behind (${JSON.stringify(afterPill)})`);
    await page.tap('[data-slot=workspace-switch] [data-value=chat]');
    await page.waitForSelector('[data-slot=workspace-chat][data-active=true]', { timeout: 5000 }).catch(() => {});
    check(await page.isVisible('[data-slot=workspace-chat][data-active=true]'), `${at}: Chat did not come back after the pill`);

    // (e) Following a live run scrolls the flow pane, never main or the page.
    await page.evaluate(() => {
      const main = document.getElementById('main');
      window.__scrolled = { y: 0, main: 0 };
      const note = () => { window.__scrolled.y = Math.max(window.__scrolled.y, window.scrollY); window.__scrolled.main = Math.max(window.__scrolled.main, main.scrollTop); };
      window.addEventListener('scroll', note, true);
      window.__scrollPoll = setInterval(note, 20);
    });
    await page.tap('[data-slot=quick-prompts] [data-scenario=refund]');
    await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForFunction(() => document.querySelector('[data-slot=flow-status-text]')?.textContent === 'Waiting for approval', null, { timeout: 20000 });
    await page.waitForTimeout(700);
    const [flowPane, activeNode] = await Promise.all([box(page, '[data-slot=workspace-flow]'), box(page, '[data-slot=flow-node][data-node="tool:issue_refund"]')]);
    check(activeNode.bottom > flowPane.top && activeNode.top < flowPane.bottom, `${at}: following did not bring the active node into the flow pane`);
    const scrolled = await page.evaluate(() => { clearInterval(window.__scrollPoll); return window.__scrolled; });
    check(scrolled.y === 0 && scrolled.main === 0, `${at}: following the run scrolled the page (${JSON.stringify(scrolled)})`);

    // (c) The details sheet while the approval waits (the node shows a spinner): its close button,
    // then the overlay, Escape and a swipe down; nothing is left behind, and Chat comes back.
    for (const how of ['button', 'overlay', 'escape']) {
      await page.$eval('[data-slot=flow-node][data-node="tool:issue_refund"]', (e) => e.scrollIntoView({ block: 'center' }));
      await page.tap('[data-slot=flow-node][data-node="tool:issue_refund"]');
      await page.waitForSelector('[data-slot=flow-detail-sheet-close]');
      await page.waitForTimeout(600);
      if (how === 'button') {
        const close = await box(page, '[data-slot=flow-detail-sheet-close]');
        const sheetBox = await box(page, '[data-slot=flow-detail-sheet]');
        check(close.width >= 44 && close.height >= 44 && close.right > sheetBox.right - 60 && close.top < sheetBox.top + 80,
          `${at}: the sheet's close button is not a 44px target at its top right (${JSON.stringify(close)})`);
        check(await page.getAttribute('[data-slot=flow-detail-sheet-close]', 'aria-label') === 'Close details', `${at}: the sheet's close button has no name`);
        check(await page.isVisible('[data-slot=flow-detail-sheet] [data-slot=flow-detail-title]') && (await page.textContent('[data-slot=flow-detail-sheet] [data-slot=flow-detail-title]')) === 'issue_refund',
          `${at}: the sheet's title is not the node's name, shown`);
        await page.tap('[data-slot=flow-detail-sheet-close]');
      } else if (how === 'overlay') {
        await page.touchscreen.tap(195, 40);
      } else {
        await page.keyboard.press('Escape');
      }
      await closed();
      const left = await overlays();
      check(left.left === 0 && left.body !== 'hidden' && !left.locked, `${at}: closing the sheet (${how}) left ${JSON.stringify(left)}`);
    }
    // A swipe down on its header closes it too.
    {
      const cdp = await context.newCDPSession(page);
      await page.tap('[data-slot=flow-node][data-node="tool:issue_refund"]');
      await page.waitForSelector('[data-slot=flow-detail-sheet-close]');
      await page.waitForTimeout(600);
      const head = await box(page, '[data-slot=flow-detail-sheet-header]');
      const x = 150, y = head.top + 10;
      await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] });
      for (let i = 1; i <= 12; i++) {
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x, y: y + 40 * i }] });
        await page.waitForTimeout(16);
      }
      await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
      await closed();
      const left = await overlays();
      check(left.left === 0 && left.body !== 'hidden' && !left.locked, `${at}: closing the sheet (swipe) left ${JSON.stringify(left)}`);
    }
    await page.tap('[data-slot=workspace-switch] [data-value=chat]');
    await page.waitForSelector('[data-slot=workspace-chat][data-active=true] [data-slot=approval] button', { timeout: 5000 }).catch(() => {});
    check(await page.isVisible('[data-slot=workspace-chat][data-active=true]'), `${at}: Chat did not come back after the sheet`);
    await page.tap('[data-slot=approval] button >> text=Approve');
    await finished(page);
    check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // (d) Short screens (a phone held sideways, or upright with the keyboard up): the transcript keeps
  // its room and Approve can be tapped.
  for (const viewport of [{ width: 844, height: 340 }, { width: 740, height: 360 }, { width: 667, height: 375 }, { width: 390, height: 420 }]) {
    const at = `short ${viewport.width}x${viewport.height}`;
    const { page, context, errors } = await open(viewport, { isMobile: true, hasTouch: true });
    await page.tap('[data-slot=chat-suggestions] button >> nth=0');
    await page.waitForSelector('[data-slot=approval] button', { timeout: 20000 });
    await page.waitForTimeout(500);
    const transcript = await box(page, '[data-slot=chat-transcript]');
    check(transcript.height >= 100, `${at}: the transcript is ${Math.round(transcript.height)}px tall`);
    if (shots && viewport.height === 340) await page.screenshot({ path: join(shots, 'flow-short-844x340.png') });
    await page.tap('[data-slot=approval] button >> text=Approve', { timeout: 5000 });
    await finished(page);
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
    // A quick prompt sends its scenario.
    await page.tap('[data-slot=workspace-switch] [data-value=chat]');
    await page.tap('[data-slot=quick-prompts] [data-scenario=injection]');
    await page.waitForFunction(() => /^Blocked by /.test(document.querySelector('[data-slot=workspace-status-text]')?.textContent ?? ''), null, { timeout: 20000 }).catch(() => {});
    check(/^Blocked by /.test(await page.textContent('[data-slot=workspace-status-text]')), `${at}: the injection quick prompt did not run its scenario`);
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
