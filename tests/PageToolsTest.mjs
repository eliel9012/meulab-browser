// node --test tests/PageToolsTest.mjs
// Reads the scripts out of PageTools.cs, wraps them as Script.Wrap does and runs them in headless Chrome
// (installed Chrome + an already installed playwright-core; only local HTML, nothing from the network).
// The C# that composes the calls is repeated here, so it is not what this test covers.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
const cs = readFileSync(root + 'src/Navegador/Core/PageTools.cs', 'utf8');

const js = {};
for (const m of cs.matchAll(/const string (\w+)Js = @"((?:[^"]|"")*)";/g)) js[m[1]] = m[2].replaceAll('""', '"');
const joined = name => {
  const m = cs.match(new RegExp(`const string ${name} =([\\s\\S]*?);\\r?\\n\\r?\\n`));
  return [...m[1].matchAll(/"((?:[^"\\]|\\.)*)"/g)].map(x => x[1]).join('');
};
const guard = joined('Guard'), ads = joined('AdSelectors').split(',');

const wrap = code => '/* */' + code.replace(/[ \r\n]/g, '\t') + ';void\t0';
const call = (name, ...args) => wrap(`(${js[name]})(${args.map(a => JSON.stringify(a)).join(',')})`);
const reader = (dark = false, size = 100, en = true) => call('Reader', dark, size, en);

const candidates = [
  root + 'browser-server/node_modules/'
].filter(p => existsSync(p + 'playwright-core'));
assert.ok(candidates.length, 'playwright-core not installed');
const { chromium } = createRequire(candidates[0])('playwright-core');

let browser;
test.before(async () => { browser = await chromium.launch({ channel: 'chrome', headless: true }); });
test.after(async () => { await browser?.close(); });

async function on(html, fn) {
  const page = await browser.newPage({ viewport: { width: 360, height: 640 } });
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  await page.route('**/*', r => r.abort());
  try {
    await page.setContent(html);
    await fn(page);
    assert.deepEqual(errors, []);
  } finally { await page.close(); }
}
const display = (page, sel) => page.$eval(sel, e => getComputedStyle(e).display);
const para = 'This is a long sentence of the story, with commas, details and more than enough words to count. ';
const article = `<!DOCTYPE html><html lang="en"><head><title>Site - Story</title>
<meta name="author" content="Ana Writer"></head><body><nav><a href="/a">Home</a> <a href="/b">News</a></nav>
<div class="content has-sidebar"><article><h1>The Story</h1><p>${para.repeat(3)}<a href="https://example.com/x">a link</a></p>
<p>${para.repeat(3)}</p><img src="https://example.com/p.jpg" alt="photo"><p onclick="alert(1)">${para.repeat(2)}</p>
<div class="share">Share this now</div></article></div>
<aside><p>${para}</p></aside><footer>Footer text</footer></body></html>`;

test('every script is found, stays small, and parses after wrapping', () => {
  assert.deepEqual(Object.keys(js).sort(), ['HideAds', 'Lighten', 'Media', 'PageInfo', 'Reader', 'ScrollTop']);
  for (const [name, code] of Object.entries(js)) {
    assert.ok(Buffer.byteLength(code) < 7168, `${name} is ${Buffer.byteLength(code)} bytes`);
    assert.ok(!/innerHTML|eval\(/.test(code), name);
    new Function(wrap(`(${code})()`));
  }
  assert.ok(guard.includes('captcha') && ads.length > 10);
});

test('reader shows the article and Close restores the page', () => on(article, async page => {
  await page.evaluate(reader());
  const r = await page.$eval('ml-reader', h => ({
    text: h.shadowRoot.textContent, link: h.shadowRoot.querySelector('a')?.href,
    img: h.shadowRoot.querySelector('img')?.src, handlers: h.shadowRoot.querySelectorAll('[onclick]').length
  }));
  assert.match(r.text, /The Story/);
  assert.match(r.text, /Ana\s+Writer/);
  assert.doesNotMatch(r.text, /Footer text|Share\s+this|News/);
  assert.equal(r.link, 'https://example.com/x');
  assert.equal(r.img, 'https://example.com/p.jpg');
  assert.equal(r.handlers, 0);
  assert.equal(await display(page, 'body'), 'none');
  await page.locator('ml-reader button').click();
  assert.equal(await display(page, 'body'), 'block');
  assert.equal(await page.$('ml-reader'), null);
  await page.evaluate(reader());
  await page.evaluate(reader());
  assert.equal(await page.$('ml-reader'), null);
}));

test('reader styles itself under a strict CSP with Trusted Types', () => on(
  article.replace('<head>', `<head><meta http-equiv="Content-Security-Policy"
    content="default-src 'none'; style-src 'none'; require-trusted-types-for 'script'">`), async page => {
    await page.evaluate(reader(true, 150));
    const s = await page.$eval('ml-reader', h => [getComputedStyle(h).backgroundColor, getComputedStyle(h).fontSize]);
    assert.deepEqual(s, ['rgb(17, 17, 17)', '27px']);
  }));

test('reader says so when there is no article', () => on('<body><a href="/1">one</a><a href="/2">two</a></body>', async page => {
  await page.evaluate(reader(false, 100, false));
  assert.match(await page.$eval('ml-reader', h => h.shadowRoot.textContent), /Não\s+há\s+um\s+artigo/);
  assert.equal(await display(page, 'body'), 'block');
  await page.locator('ml-reader button').click();
  assert.equal(await page.$('ml-reader'), null);
}));

const cover = 'position:fixed;left:0;top:0;width:100%;height:70%;background:#fff';
const heavy = `<style>.spin{animation:s 2s infinite}@keyframes s{to{opacity:.5}}</style>
<body style="overflow:hidden"><p>${para.repeat(20)}</p>
<div id="nag" style="${cover}"><button onclick="window.clicked=1">Subscribe</button></div>
<div id="consent" style="${cover}">We use cookies <button onclick="window.clicked=1">Accept</button></div>
<div id="check" style="${cover}"><div class="cf-turnstile">x</div></div>
<div id="login" style="${cover}"><form><input type="password"></form></div>
<div id="bar" style="position:fixed;bottom:0;height:40px;width:100%">bar</div>
<video autoplay muted></video><div class="spin">s</div><img style="margin-top:3000px" src="data:,"></body>`;

test('lighten hides only the plain overlay, clicks nothing, twice is fine', () => on(heavy, async page => {
  await page.evaluate(call('Lighten', guard));
  await page.evaluate(call('Lighten', guard));
  assert.equal(await display(page, '#nag'), 'none');
  for (const id of ['#consent', '#check', '#login', '#bar']) assert.equal(await display(page, id), 'block', id);
  assert.equal(await page.evaluate(() => window.clicked), undefined);
  assert.equal(await display(page, 'body'), 'block');
  assert.equal(await page.$eval('body', b => getComputedStyle(b).overflowY), 'auto');
  assert.equal(await page.$eval('video', v => v.autoplay), false);
  assert.equal(await page.$eval('.spin', e => getComputedStyle(e).animationIterationCount), '1');
  assert.equal(await page.$eval('img', e => e.loading), 'lazy');
  assert.equal(await page.evaluate(() => document.adoptedStyleSheets.length), 1);
}));

test('lighten and hide-ads leave a verification page alone', () => on(
  `<div id="challenge-stage"></div><div id="nag" style="${cover}">wait</div><div class="ad-slot">a</div>`, async page => {
    await page.evaluate(call('Lighten', guard));
    await page.evaluate(call('HideAds', ads));
    assert.equal(await display(page, '#nag'), 'block');
    assert.equal(await display(page, '.ad-slot'), 'block');
  }));

test('hide-ads covers present and later elements and skips a bad selector', () => on(
  '<div class="ad-slot">a</div><div class="mine">m</div><p>text</p>', async page => {
    await page.evaluate(call('HideAds', [...ads, ':::', '.mine']));
    await page.evaluate(() => document.body.insertAdjacentHTML('beforeend', '<ins class="adsbygoogle">b</ins>'));
    for (const s of ['.ad-slot', '.mine', 'ins']) assert.equal(await display(page, s), 'none', s);
    assert.equal(await display(page, 'p'), 'block');
    await page.evaluate(() => { document.adoptedStyleSheets = []; document.body.append(document.createElement('i')); });
    await page.waitForTimeout(1300);
    assert.equal(await display(page, '.ad-slot'), 'none');
  }));

test('media, scroll to top and page info run', () => on(
  article + '<div style="height:4000px"></div><audio></audio>', async page => {
    await page.evaluate(call('Media', true));
    await page.evaluate(call('Media', false));
    await page.evaluate(() => scrollTo(0, 2000));
    await page.evaluate(call('ScrollTop'));
    assert.equal(await page.evaluate(() => scrollY), 0);
    await page.evaluate(call('PageInfo', true));
    const text = await page.$eval('ml-info', h => h.shadowRoot.textContent);
    assert.match(text, /Title:\s+Site - Story/);
    assert.match(text, /Language:\s+en/);
    assert.match(text, /Images:\s+1/);
    await page.evaluate(call('PageInfo', true));
    assert.equal(await page.$('ml-info'), null);
  }));

test('runs as a javascript: address, spaces written as + like the search template', () => on(article, async page => {
  const address = 'javascript:' + encodeURIComponent(reader()).replaceAll('%20', '+');
  await page.evaluate(a => { location.href = a; }, address);
  await page.waitForSelector('ml-reader', { state: 'attached' });
}));
