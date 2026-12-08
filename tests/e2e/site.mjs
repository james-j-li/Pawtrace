// Browser checks for the demo site's shell: the landing page renders, links to the demo, and the
// header's theme and preset switches change <html>. Usage (from the repo root, after publishing):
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
} catch (e) {
  fail(String(e));
} finally {
  await browser.close();
  server.close();
}
