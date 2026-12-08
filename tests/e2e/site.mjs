// Browser checks for the demo site's shell: the landing page renders, links to the demo, and the
// header's theme and preset switches change <html>. The "How it connects to your agent" page: it loads,
// never scrolls sideways (its code scrolls inside its blocks), its links work, and the landing page,
// the header and the demo link to it. Usage (from the repo root, after publishing):
//   node tests/e2e/site.mjs artifacts/site [screenshots-dir]
import { join } from 'node:path';
import { serve, playwright, checker } from './serve.mjs';

const root = process.argv[2] ?? 'artifacts/site';
const shots = process.argv[3];
const { server, url } = serve(root);
const { chromium } = playwright();
const { fail, check } = checker();

const browser = await chromium.launch();
try {
  for (const viewport of [{ width: 1280, height: 860 }, { width: 390, height: 844 }]) {
    const page = await browser.newPage({ viewport });
    const errors = [];
    page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
    page.on('pageerror', (e) => errors.push(String(e)));

    await page.goto(url);
    await page.waitForSelector('h1');
    check((await page.textContent('h1')).includes('See what your AI agent is doing'), 'landing: headline');
    check(await page.$('#open-demo') !== null, 'landing: no demo link');
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    check(overflow <= 0, `landing at ${viewport.width}px: page scrolls sideways by ${overflow}px`);
    if (shots) await page.screenshot({ path: join(shots, `site-landing-${viewport.width}.png`) });

    // The theme toggle and the preset switch.
    const dark = await page.evaluate(() => document.documentElement.classList.contains('dark'));
    await page.click('#theme');
    await page.waitForFunction((d) => document.documentElement.classList.contains('dark') !== d, dark);
    await page.click('#preset [data-value="calm"], #preset button:has-text("Calm")');
    await page.waitForFunction(() => document.documentElement.classList.contains('preset-calm'));

    await page.click('#open-demo');
    await page.waitForURL(/\/flow/);
    check(errors.length === 0, `console errors at ${viewport.width}px: ${errors.join(' | ')}`);
    await page.close();
  }

  // ---- How it connects to your agent -------------------------------------------------------------
  for (const viewport of [{ width: 360, height: 740 }, { width: 390, height: 844 }, { width: 844, height: 390 }, { width: 1280, height: 860 }]) {
    const at = `how-it-works ${viewport.width}x${viewport.height}`;
    const touch = viewport.width < 1000;
    const context = await browser.newContext({ viewport, isMobile: touch, hasTouch: touch });
    const page = await context.newPage();
    const errors = [];
    page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
    page.on('pageerror', (e) => errors.push(String(e)));

    // From the landing page.
    await page.goto(url);
    await page.waitForSelector('#open-how-it-works');
    await page.click('#open-how-it-works');
    await page.waitForURL(/\/how-it-works$/);
    await page.waitForSelector('[data-page=how-it-works] h1');
    check((await page.textContent('h1')).includes('How it connects to your agent'), `${at}: headline`);
    check((await page.textContent('[data-slot=scripted-note]')).includes('scripted'), `${at}: no note that the demo is scripted`);
    check((await page.$$('[data-slot=how-steps] > li')).length === 4, `${at}: steps`);
    check((await page.$$('[data-slot=how-mapping] > li')).length >= 8, `${at}: mapping cards`);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    check(overflow <= 0, `${at}: the page scrolls sideways by ${overflow}px`);
    const wide = await page.$$eval('main *', (els) => els
      .filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5 && !e.closest('pre, [data-slot=code-block-content]'))
      .map((e) => e.tagName + '.' + (e.getAttribute('data-slot') ?? '')).slice(0, 5));
    check(wide.length === 0, `${at}: past the right edge: ${wide.join(', ')}`);
    for (const slot of ['how-code-server', 'how-code-browser']) {
      const code = await page.$eval(`[data-slot=${slot}]`, (e) => {
        const r = e.getBoundingClientRect();
        const scroller = [...e.querySelectorAll('*')].find((c) => ['auto', 'scroll'].includes(getComputedStyle(c).overflowX) && c.scrollWidth > c.clientWidth);
        return { right: r.right, scrolls: !!scroller, text: e.textContent };
      });
      check(code.right <= viewport.width + 0.5, `${at}: ${slot} is wider than the screen`);
      check(code.text.includes(slot === 'how-code-server' ? 'MapAGUIServer' : 'ChatUpdate.ToolStarted'), `${at}: ${slot} code`);
      if (viewport.width < 500) check(code.scrolls, `${at}: ${slot} does not scroll inside itself`);
    }
    if (touch) {
      const small = await page.$$eval('header :is(a, button, [role=radio]), main :is(a, button)', (els) => els
        .filter((e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && !e.closest('p') && (r.width < 39.5 || r.height < 39.5); })
        .map((e) => `${(e.textContent.trim() || e.getAttribute('aria-label') || '').slice(0, 24)} ${Math.round(e.getBoundingClientRect().width)}x${Math.round(e.getBoundingClientRect().height)}`));
      check(small.length === 0, `${at}: touch targets under 40x40: ${small.join(', ')}`);
    }
    check(await page.getAttribute('#read-guide', 'href') === 'https://github.com/james-j-li/pawtrace/blob/main/docs/agent-framework.md', `${at}: the guide link`);
    if (shots) await page.screenshot({ path: join(shots, `site-how-it-works-${viewport.width}.png`), fullPage: true });

    // To the demo, and from the header back here.
    await page.click('#how-open-demo');
    await page.waitForURL(/\/flow$/);
    await page.waitForSelector('#demo-how-it-works', { state: 'attached' });
    await page.click('header [data-nav=how-it-works]');
    await page.waitForURL(/\/how-it-works$/);
    check(await page.getAttribute('header [data-nav=how-it-works]', 'aria-current') === 'page', `${at}: the header does not mark the page`);
    check(errors.length === 0, `${at} console errors: ${errors.join(' | ')}`);
    await context.close();
  }

  // The demo's note links here, on a desktop and on a phone (in the Flow pane).
  for (const viewport of [{ width: 1280, height: 860 }, { width: 390, height: 844 }]) {
    const touch = viewport.width < 1000;
    const context = await browser.newContext({ viewport, isMobile: touch, hasTouch: touch });
    const page = await context.newPage();
    await page.goto(url + 'flow');
    await page.waitForSelector('[data-slot=agent-workspace][data-layout]');
    if (touch) await page.tap('[data-slot=workspace-switch] [data-value=flow]');
    await page.waitForSelector('#demo-how-it-works');
    const height = await page.$eval('#demo-how-it-works', (e) => e.getBoundingClientRect().height);
    if (touch) check(height >= 39.5, `${viewport.width}px: the demo's link to how-it-works is ${height}px tall`);
    await page.click('#demo-how-it-works');
    await page.waitForURL(/\/how-it-works$/);
    check(true, 'demo note link');
    await context.close();
  }
} catch (e) {
  fail(String(e));
} finally {
  await browser.close();
  server.close();
}
