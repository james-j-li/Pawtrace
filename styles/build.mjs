// Builds Pawtrace's stylesheets (run with `pnpm build` in styles/; the outputs are committed):
//   ../src/Pawtrace/wwwroot/pawtrace.css  the classes Pawtrace uses that blaizio.css lacks, and its own rules
//   ../site/wwwroot/site.tw.css           BlaizioNw's sheet + Pawtrace's + the site's, in one build
// BlaizioNw's sources come from the external/blaizio-netwasm submodule.
import { readFileSync, writeFileSync, mkdirSync, rmSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { dirname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const blaizioStyles = resolve(here, '../external/blaizio-netwasm/styles');
const blaizioCss = resolve(here, '../external/blaizio-netwasm/src/BlaizioNw.Ui/wwwroot/blaizio.css');
const generated = resolve(here, 'generated');
const tailwind = resolve(here, 'node_modules/.bin/tailwindcss');
mkdirSync(generated, { recursive: true });

// 1. BlaizioNw's inputs with their relative paths pointed into the submodule. Bare imports
//    (tailwindcss, tw-animate-css) then resolve from this folder's node_modules.
const retarget = (file, out) => {
  const css = readFileSync(resolve(blaizioStyles, file), 'utf8').replace(
    /(@(?:import|source)\s+(?:not\s+)?")(\.{1,2}\/[^"]+)"/g,
    (_, head, path) => `${head}${relative(generated, resolve(blaizioStyles, path)).replaceAll('\\', '/')}"`);
  writeFileSync(resolve(generated, out), css);
};
retarget('input.css', 'blaizio.input.css');
retarget('theme-map.css', 'theme-map.css');

const run = (input, output, minify) =>
  execFileSync(tailwind, ['-i', input, '-o', output, ...(minify ? ['--minify'] : [])], { cwd: here, stdio: ['ignore', 'ignore', 'inherit'] });

// 2. Pawtrace's sheet, first without exclusions, to see which utilities its sources produce.
writeFileSync(resolve(generated, 'pawtrace-exclude.css'), '/* written by build.mjs */\n');
const probe = resolve(generated, 'probe.css');
run('pawtrace.input.css', probe, false);
const css = readFileSync(probe, 'utf8');
rmSync(probe);

// The rules of the utilities layer (inside any @media or @supports): each starts with the utility's class.
const start = css.indexOf('@layer utilities {');
const candidates = new Set();
const walk = (from) => {
  // Reads the block that opens just before `from`; returns the index after its closing brace.
  let i = from, head = from;
  while (i < css.length) {
    const c = css[i];
    if (c === '{') {
      const selector = css.slice(head, i).trim();
      if (selector.startsWith('@')) {
        i = walk(i + 1);
      } else {
        const m = /^\.((?:\\.|[^\s.:#\[\](),>+~\\{])+)/.exec(selector);
        if (m) candidates.add(m[1]);
        i = skip(i + 1);
      }
      head = i;
    } else if (c === '}') {
      return i + 1;
    } else {
      if (c === ';') head = i + 1;
      i++;
    }
  }
  return i;
};
const skip = (from) => {
  let depth = 1, i = from;
  for (; i < css.length && depth > 0; i++) {
    if (css[i] === '{') depth++;
    else if (css[i] === '}') depth--;
  }
  return i;
};
if (start >= 0) walk(css.indexOf('{', start) + 1);

// A class blaizio.css already has is left out: re-emitting it after the library's variants of it
// would change which rule wins on the library's own elements.
const library = readFileSync(blaizioCss, 'utf8');
const unescape = (s) => s.replace(/\\(.)/g, '$1');
const inLibrary = (escaped) => {
  const re = new RegExp('\\.' + escaped.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '(?![\\w\\\\-])');
  return re.test(library);
};
const excluded = [...candidates].filter(inLibrary).map(unescape).sort();
const kept = [...candidates].filter((c) => !inLibrary(c)).map(unescape).sort();
writeFileSync(resolve(generated, 'pawtrace-exclude.css'),
  '/* Written by build.mjs: the classes Pawtrace uses that blaizio.css already has. */\n' +
  (excluded.length ? `@source not inline(${JSON.stringify(excluded.join(' '))});\n` : ''));

// 3. The real builds.
run('pawtrace.input.css', '../src/Pawtrace/wwwroot/pawtrace.css', true);
run('site.input.css', '../site/wwwroot/site.tw.css', true);
console.log(`pawtrace.css: ${kept.length} utilities of its own, ${excluded.length} left to blaizio.css`);
