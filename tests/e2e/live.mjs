// Browser checks for the demo's live mode: /flow?agent=... talks to a real agent over AG-UI. Starts the
// server sample (samples/Pawtrace.Sample.Server, Microsoft Agent Framework with its scripted model, no
// key) and runs the refund through its approval in the real site, at 1440x900 and on a 390x844 touch
// phone: the badge says live, the flow's nodes light up (tools, the Billing specialist, the guardrails),
// the approval works, Chat | Flow switches, no console errors, no sideways scrolling, 44px controls for
// "Connect to your agent". And the friendly error when no agent answers, the Connect form, and the
// scripted default. Screenshots (2x) in light and dark.
// Usage (from the repo root, after `dotnet build Pawtrace.slnx` and publishing the site):
//   node tests/e2e/live.mjs artifacts/site [screenshots-dir]
// AGENT_URL=http://localhost:5179 uses an agent already running instead of starting the sample.
import { spawn } from 'node:child_process';
import { createServer } from 'node:net';
import { join } from 'node:path';
import { serve, playwright, checker } from './serve.mjs';

const root = process.argv[2] ?? 'artifacts/site';
const shots = process.argv[3];
const { server, url } = serve(root);
const { chromium } = playwright();
const { fail, check } = checker();

const freePort = () => new Promise((resolve) => {
  const s = createServer().listen(0, '127.0.0.1', () => { const { port } = s.address(); s.close(() => resolve(port)); });
});

// The sample server, on a free port, with the scripted model.
let agentProcess;
let agent = process.env.AGENT_URL;
if (!agent) {
  const port = await freePort();
  agent = `http://127.0.0.1:${port}`;
  agentProcess = spawn('dotnet', ['run', '--no-build', '--project', 'samples/Pawtrace.Sample.Server', '--', '--urls', agent, '--Scripted:DelayMs=60', '--Model:Provider=Scripted'], {
    stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: '1' },
  });
  let log = '';
  agentProcess.stdout.on('data', (d) => { log += d; });
  agentProcess.stderr.on('data', (d) => { log += d; });
  agentProcess.on('exit', (code) => { if (code) console.error(log); });
  const started = Date.now();
  while (true) {
    try {
      const res = await fetch(agent + '/health');
      if (res.ok) break;
    } catch { /* not yet */ }
    if (Date.now() - started > 90000) {
      console.error(log);
      fail('the server sample did not start');
      process.exit(1);
    }
    await new Promise((r) => setTimeout(r, 300));
  }
}

const host = new URL(agent).host;
const browser = await chromium.launch();
const nodeState = (page, id) => page.getAttribute(`[data-slot=flow-node][data-node="${id}"]`, 'data-state');
const pageOverflow = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const finished = (page) => page.waitForSelector('[data-slot=agent-flow][data-state=finished]', { timeout: 30000, state: 'attached' });
const smallTargets = (page, scope) => page.$$eval(scope, (els) => els
  .filter((e) => {
    const r = e.getBoundingClientRect();
    return r.width > 0 && r.height > 0 && (r.width < 43.5 || r.height < 43.5);
  })
  .map((e) => `${e.getAttribute('data-slot') ?? e.tagName.toLowerCase()} ${Math.round(e.getBoundingClientRect().width)}x${Math.round(e.getBoundingClientRect().height)}`));

async function open(path, viewport, { phone = false, dark = false, expectErrors = false } = {}) {
  const context = await browser.newContext({ viewport, deviceScaleFactor: 2, ...(phone ? { isMobile: true, hasTouch: true } : {}) });
  if (dark) await context.addInitScript(() => localStorage.setItem('blaizio-theme', 'dark'));
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(String(e)));
  await page.goto(url + path);
  return { page, context, errors, expectErrors };
}

// The wait lets a tap's highlight fade first, so the shot shows the page at rest.
const shot = async (page, name) => { if (shots) { await page.waitForTimeout(600); await page.screenshot({ path: join(shots, name) }); } };
const press = (page, phone, selector) => (phone ? page.tap(selector) : page.click(selector));

try {
  // ---- the refund through its approval, live, on a desktop and on a phone ----------------------
  for (const { viewport, phone, dark, tag } of [
    { viewport: { width: 1440, height: 900 }, phone: false, dark: false, tag: '1440' },
    { viewport: { width: 390, height: 844 }, phone: true, dark: false, tag: '390' },
    { viewport: { width: 1440, height: 900 }, phone: false, dark: true, tag: '1440-dark' },
  ]) {
    const at = `live ${tag}`;
    const { page, context, errors } = await open(`flow?agent=${encodeURIComponent(agent)}`, viewport, { phone, dark });
    await page.waitForSelector('[data-slot=agent-workspace]', { timeout: 30000 });
    check(await page.getAttribute('main', 'data-mode') === 'live', `${at}: the page is not in live mode`);

    // The badge says live, on the debugger (in the flow pane on a phone) and as the chat's subtitle.
    const badge = await page.textContent('[data-slot=agent-mode]');
    check(badge.includes(`Live: ${host}`), `${at}: badge "${badge}"`);
    check(await page.getAttribute('[data-slot=agent-mode]', 'data-mode') === 'live', `${at}: badge mode`);

    // The blueprint is the server's: its sub-agent and guardrails are nodes.
    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=flow]');
      await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-node][data-node=agent]');
    }

    for (const id of ['tool:issue_refund', 'sub:Billing specialist', 'guard:Prompt-injection check']) {
      check(await page.$(`[data-slot=flow-node][data-node="${id}"]`) !== null, `${at}: no ${id} node`);
    }

    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=chat]');
      await page.waitForSelector('[data-slot=workspace-chat][data-active=true]');
    }

    // The refund: the approval waits in the chat.
    await press(page, phone, '[data-slot=chat-suggestions] button >> nth=0');
    await page.waitForSelector('[data-slot=approval] button', { timeout: 30000 });
    await page.waitForFunction(() => document.querySelector('[data-slot=flow-status-text]')?.textContent === 'Waiting for approval', null, { timeout: 30000 });
    const pending = await page.textContent('[data-slot=approval]');
    check(pending.includes('issue_refund'), `${at}: the approval does not name the tool: "${pending}"`);
    if (!phone || tag === '390') await shot(page, `live-${tag}-approval.png`);

    // On a phone: to the flow and back while the approval waits, then approve.
    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=flow]');
      await page.waitForSelector('[data-slot=workspace-flow][data-active=true]');
      check(await nodeState(page, 'tool:issue_refund') === 'active', `${at}: the gated tool is not waiting`);
      await shot(page, `live-${tag}-approval-flow.png`);
      await press(page, phone, '[data-slot=workspace-switch] [data-value=chat]');
      await page.waitForSelector('[data-slot=workspace-chat][data-active=true]');
    }

    await press(page, phone, '[data-slot=approval] button >> text=Approve');
    await finished(page);
    const reply = await page.textContent('#chat');
    check(reply.includes('refund re_5512'), `${at}: the reply is not the agent's`);

    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=flow]');
      await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=flow-node][data-node=agent]');
    }

    const status = await page.textContent('[data-slot=flow-status-text]');
    check(/^Done in /.test(status), `${at}: status "${status}"`);
    for (const id of ['tool:lookup_customer', 'tool:query_orders', 'tool:issue_refund', 'sub:Billing specialist', 'guard:PII filter', 'guard:Prompt-injection check', 'guard:Policy and tone check']) {
      check(await nodeState(page, id) === 'done', `${at}: ${id} is ${await nodeState(page, id)}`);
    }

    check(await nodeState(page, 'tool:track_shipment') === 'idle', `${at}: an unused tool lit up`);
    await shot(page, `live-${tag}-finished.png`);

    // Chat | Flow still switches after the run, and the page never scrolls sideways.
    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=chat]');
      await page.waitForSelector('[data-slot=workspace-chat][data-active=true]');
      check((await page.textContent('#chat')).includes('refund re_5512'), `${at}: back in the chat, the reply is gone`);
      await press(page, phone, '[data-slot=workspace-switch] [data-value=flow]');
      await page.waitForSelector('[data-slot=workspace-flow][data-active=true]');
      const small = await smallTargets(page, '[data-slot=agent-mode-bar] button');
      check(small.length === 0, `${at}: controls under 44px: ${small.join(', ')}`);
    }

    const overflow = await pageOverflow(page);
    check(overflow <= 0, `${at}: the page scrolls sideways by ${overflow}px`);
    check(errors.length === 0, `${at}: console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // ---- no agent at the address: a friendly message with the fix ---------------------------------
  for (const { viewport, phone, dark, tag } of [
    { viewport: { width: 1440, height: 900 }, phone: false, dark: false, tag: '1440' },
    { viewport: { width: 390, height: 844 }, phone: true, dark: false, tag: '390' },
    { viewport: { width: 390, height: 844 }, phone: true, dark: true, tag: '390-dark' },
  ]) {
    const at = `error ${tag}`;
    const nobody = `http://127.0.0.1:${await freePort()}`;
    const { page, context } = await open(`flow?agent=${encodeURIComponent(nobody)}`, viewport, { phone, dark });
    await page.waitForSelector('[data-slot=live-error]', { timeout: 30000 });
    const text = await page.textContent('[data-slot=live-error]');
    check(text.includes("Can't connect to the agent"), `${at}: no title`);
    check(text.includes('dotnet run --project samples/Pawtrace.Sample.Server'), `${at}: no way to start the server`);
    check(text.includes('Cors:Origins') && text.includes(new URL(url).origin), `${at}: no CORS hint with this origin`);
    check(await page.$('[data-slot=live-retry]') !== null && await page.$('[data-slot=live-scripted]') !== null, `${at}: no retry or way back`);
    const overflow = await pageOverflow(page);
    check(overflow <= 0, `${at}: the page scrolls sideways by ${overflow}px`);
    if (phone) {
      const small = await smallTargets(page, '[data-slot=live-error] button, [data-slot=live-error] input');
      check(small.length === 0, `${at}: controls under 44px: ${small.join(', ')}`);
    }

    await shot(page, `live-${tag}-error.png`);

    // Try again finds the same nothing; the form connects to the real agent.
    await press(page, phone, '[data-slot=live-retry]');
    await page.waitForSelector('[data-slot=live-error]', { timeout: 30000 });
    if (tag === '1440') {
      await page.fill('#agent-url', agent);
      await page.click('[data-slot=agent-connect-go]');
      await page.waitForSelector('[data-slot=agent-workspace]', { timeout: 30000 });
      check((await page.textContent('[data-slot=agent-mode]')).includes(`Live: ${host}`), `${at}: the form did not connect`);
    }

    await context.close();
  }

  // ---- the default stays scripted; Connect to your agent opens the form ------------------------
  for (const { viewport, phone } of [{ viewport: { width: 1440, height: 900 }, phone: false }, { viewport: { width: 390, height: 844 }, phone: true }]) {
    const at = `scripted ${viewport.width}`;
    const { page, context, errors } = await open('flow?fast=1', viewport, { phone });
    await page.waitForSelector('[data-slot=agent-workspace]');
    if (phone) {
      await press(page, phone, '[data-slot=workspace-switch] [data-value=flow]');
      await page.waitForSelector('[data-slot=workspace-flow][data-active=true] [data-slot=agent-mode]');
    }

    check(await page.getAttribute('main', 'data-mode') === 'scripted', `${at}: not scripted by default`);
    check((await page.textContent('[data-slot=agent-mode]')).includes('Scripted demo'), `${at}: badge`);
    await press(page, phone, '[data-slot=agent-connect-toggle]');
    await page.waitForSelector('[data-slot=agent-connect] #agent-url');
    if (phone) {
      const small = await smallTargets(page, '[data-slot=agent-mode-bar] button, #agent-url');
      check(small.length === 0, `${at}: controls under 44px: ${small.join(', ')}`);
    }

    const overflow = await pageOverflow(page);
    check(overflow <= 0, `${at}: the page scrolls sideways by ${overflow}px`);
    await page.fill('#agent-url', agent);
    await press(page, phone, '[data-slot=agent-connect-go]');
    await page.waitForURL(/agent=/);
    await page.waitForSelector('[data-slot=agent-workspace]', { timeout: 30000 });
    check(await page.getAttribute('main', 'data-mode') === 'live', `${at}: Connect did not switch to live`);
    check(errors.length === 0, `${at}: console errors: ${errors.join(' | ')}`);
    await context.close();
  }
} catch (e) {
  fail(String(e?.stack ?? e));
} finally {
  await browser.close();
  server.close();
  agentProcess?.kill();
}
