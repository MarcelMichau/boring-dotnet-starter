import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { preview } from 'astro';
import { chromium } from 'playwright';
import { AxeBuilder } from '@axe-core/playwright';
import { pages, published, records, slug } from '../src/publication.mjs';

const routes = ['/', ...published.map(({ file }) => '/' + slug(file) + '/')];
let browser, server, origin;
before(async () => {
  server = await preview({ server: { host: '127.0.0.1', port: 4357 }, logLevel: 'error' });
  origin = 'http://127.0.0.1:' + server.port;
  browser = await chromium.launch();
});
after(async () => {
  await browser?.close();
  await server?.stop();
});

function validateLinks(links, ids) {
  for (const [from, href] of links) {
    const url = new URL(href, origin + from);
    if (url.origin !== origin) continue;
    assert.ok(ids.has(url.pathname), from + ' links to missing page ' + href);
    if (url.hash)
      assert.ok(
        ids.get(url.pathname).includes(decodeURIComponent(url.hash.slice(1))),
        from + ' links to missing fragment ' + href,
      );
  }
}

test('reject a broken fragment', () => {
  assert.throws(() => validateLinks([['/', '#missing']], new Map([['/', []]])), /missing fragment/);
});

test('published pages, headings and local assets', async () => {
  assert.equal(new Set(routes).size, routes.length);
  const page = await browser.newPage();
  const ids = new Map(),
    links = [],
    errors = [];
  page.on('response', (res) => {
    if (res.status() >= 400) errors.push(res.url());
  });
  for (const path of routes) {
    await page.goto(origin + path);
    assert.equal(await page.locator('h1').count(), 1, path);
    ids.set(path, await page.locator('[id]').evaluateAll((nodes) => nodes.map((n) => n.id)));
    for (const href of await page
      .locator('a[href]')
      .evaluateAll((nodes) => nodes.map((a) => a.href)))
      links.push([path, href]);
    await page.evaluate(async () => {
      await Promise.all(
        [...document.images].map((img) => {
          img.loading = 'eager';
          return img.decode();
        }),
      );
    });
  }
  assert.deepEqual(errors, []);
  validateLinks(links, ids);
  assert.equal((await page.goto(origin + '/nonexistent/')).status(), 404);
  await page.getByText('Page not found').first().waitFor({ timeout: 3000 });
  await page.close();
});

test('decision index links to every published record exactly once', async () => {
  const page = await browser.newPage();
  await page.goto(origin + '/docs/adr/');
  const links = await page
    .locator('main .sl-markdown-content a[href^="/docs/adr/"]')
    .evaluateAll((nodes) => nodes.map((a) => a.pathname));
  assert.deepEqual(links.sort(), records.map(({ file }) => '/' + slug(file) + '/').sort());
  await page.close();
});

test('guide index links to every guide exactly once', async () => {
  const page = await browser.newPage();
  await page.goto(origin + '/docs/guides/');
  const links = await page
    .locator('main .sl-markdown-content a[href^="/docs/guides/"]')
    .evaluateAll((nodes) => nodes.map((a) => a.pathname));
  const guides = pages.filter((page) => page.topic);
  assert.deepEqual(links.sort(), guides.map(({ file }) => '/' + slug(file) + '/').sort());
  await page.close();
});

test('guide code is highlighted on first load even if the code stylesheet is unavailable', async () => {
  const page = await browser.newPage({ colorScheme: 'light' });
  await page.route('**/_astro/ec.*.css', (route) => route.abort());
  const guide = origin + '/docs/guides/add-an-endpoint/';
  const block = page.locator('pre[data-language="csharp"]').first();
  const colourCount = () =>
    block
      .locator('span')
      .evaluateAll((tokens) => new Set(tokens.map((token) => getComputedStyle(token).color)).size);
  await page.goto(guide);
  assert.ok((await colourCount()) > 1, 'first visit in light mode');
  await page.locator('.tools select').selectOption('dark');
  assert.ok((await colourCount()) > 1, 'after switching to dark mode');
  await page.goto(origin + '/docs/guides/');
  await page.goto(guide);
  assert.ok((await colourCount()) > 1, 'return visit in dark mode');
  await page.close();
});

test('Inventory tutorial links each lesson to the next', async () => {
  const page = await browser.newPage();
  const lessons = pages.filter((page) => page.group === 'Tutorials');
  await page.goto(origin + '/docs/');
  for (const { file } of lessons) {
    const path = '/' + slug(file) + '/';
    await page
      .locator(`main .sl-markdown-content a[href="${path}"]`)
      .first()
      .click({ timeout: 5000 });
    await page.waitForURL(origin + path, { timeout: 5000 });
  }
  await page.close();
});

test('keyboard search finds the guide', async () => {
  const page = await browser.newPage();
  await page.goto(origin + '/');
  await page.locator('[data-open-modal]:enabled').waitFor();
  await page.keyboard.press('Control+k');
  await page.locator('dialog input').fill('Inventory', { timeout: 5000 });
  await page.locator('dialog a[href*="/guides/add-a-module/"]').first().click({ timeout: 5000 });
  await page.waitForURL('**/guides/add-a-module/**', { timeout: 5000 });
  await page.close();
});

for (const [width, colorScheme] of [
  [375, 'dark'],
  [375, 'light'],
  [1280, 'dark'],
  [1280, 'light'],
]) {
  test('layout and accessibility at ' + width + ' in ' + colorScheme, async () => {
    const context = await browser.newContext({ colorScheme, viewport: { width, height: 900 } });
    const page = await context.newPage();
    const issues = [];
    for (const path of routes) {
      await page.goto(origin + path);
      await page.evaluate(() => document.fonts.ready);
      assert.equal(await page.locator('html').getAttribute('data-theme'), colorScheme);
      assert.ok(
        await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
        path,
      );
      const { violations } = await new AxeBuilder({ page })
        .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
        .analyze();
      for (const v of violations)
        issues.push([path, v.id, v.nodes[0].target, v.nodes[0].failureSummary]);
    }
    await context.close();
    assert.deepEqual(issues, []);
  });
}

test('filter navigation and persist theme selection', async () => {
  const page = await browser.newPage({ colorScheme: 'light' });
  await page.goto(origin + '/docs/guides/add-a-module/');
  const filter = page.getByPlaceholder('Filter navigation');
  await filter.fill('reliable');
  const matches = page.locator('.sidebar .top-level a:visible');
  assert.deepEqual(await matches.allTextContents(), ['Reliable messaging']);
  await filter.fill('dead letters');
  assert.deepEqual(await matches.allTextContents(), ['Retries and dead letters']);
  await filter.fill('a background job');
  assert.deepEqual(await matches.allTextContents(), ['Create a background job']);
  await filter.fill('Operations');
  assert.deepEqual(await matches.allTextContents(), [
    'Investigate a request',
    'Run a job manually',
    'Replay dead-lettered messages',
    'Erase an audit identity',
  ]);
  await filter.clear();
  assert.equal(
    await page.locator('.sidebar a[href="/docs/guides/create-a-job/"]').isVisible(),
    false,
  );
  assert.equal(await page.locator('.sidebar .top-level a').count(), pages.length);
  await page.locator('.tools select').selectOption('dark');
  await page.reload();
  assert.equal(await page.locator('html').getAttribute('data-theme'), 'dark');
  await page.close();
});

test('message animation can be paused and respects reduced motion', async () => {
  const page = await browser.newPage({ reducedMotion: 'no-preference' });
  await page.goto(origin + '/');
  const pause = page.getByRole('checkbox', { name: 'Pause message animation' });
  const states = () =>
    page
      .locator('.stack')
      .evaluate((stack) =>
        stack.getAnimations({ subtree: true }).map((animation) => animation.playState),
      );
  assert.deepEqual(await states(), ['running', 'running']);
  await pause.check();
  assert.deepEqual(await states(), ['paused', 'paused']);
  await pause.press('Space');
  assert.deepEqual(await states(), ['running', 'running']);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  assert.deepEqual(await states(), []);
  assert.equal(await pause.isVisible(), false);
  await page.close();
});
