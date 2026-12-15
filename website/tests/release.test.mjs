import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { fromHtml } from 'hast-util-from-html';
import { visit } from 'unist-util-visit';
import { published, repo, slug } from '../src/publication.mjs';
import { site, isPreview } from '../src/release.mjs';

const read = (path) => readFileSync('dist/' + path, 'utf8');
const url = (path) => new URL(path, site).href;
const pages = new Map([
  ['/', undefined],
  ...published.map(({ file }) => ['/' + slug(file) + '/', file]),
]);

test('canonical pages have unique titles, metadata, working edit links and local assets', () => {
  const titles = new Set();
  const ids = new Map();
  const links = [];
  assert.equal(pages.size, published.length + 1);
  for (const [path, file] of pages) {
    const html = read(path.slice(1) + 'index.html');
    const meta = new Map();
    const anchors = new Set();
    ids.set(path, anchors);
    const canonical = [];
    visit(fromHtml(html), 'element', ({ tagName, properties: props, children }) => {
      if (props.id) anchors.add(props.id);
      if (tagName === 'title' && !props.id && children[0]?.value?.includes('Boring .NET Starter')) {
        assert.ok(!titles.has(children[0].value), path);
        titles.add(children[0].value);
      }
      if (tagName === 'meta') meta.set(props.property ?? props.name, props.content);
      if (tagName === 'link' && props.rel?.includes('canonical')) canonical.push(props.href);
      if (tagName === 'a' && props.href) links.push([path, props.href]);
      const src = tagName === 'link' && props.rel?.includes('stylesheet') ? props.href : props.src;
      if (src?.startsWith('/')) assert.ok(existsSync('dist' + src), path + ' missing ' + src);
    });
    assert.deepEqual(canonical, [url(path)], path);
    assert.ok(meta.get('description')?.trim(), path);
    assert.equal(meta.get('og:description'), meta.get('description'), path);
    assert.equal(meta.get('og:url'), url(path), path);
    assert.ok(meta.get('og:title'), path);
    assert.equal(meta.get('og:image'), url('/share.png'), path);
    assert.equal(meta.get('twitter:image'), meta.get('og:image'), path);
    assert.equal(meta.get('robots'), isPreview ? 'noindex' : undefined, path);
    assert.equal(html.includes('Docs preview'), isPreview, path);
    if (file) assert.ok(html.includes(repo + '/edit/main/docs/' + file), path);
  }
  assert.equal(titles.size, pages.size);
  for (const [from, href] of links) {
    const target = new URL(href, url(from));
    if (target.origin !== new URL(site).origin) continue;
    const anchors = ids.get(target.pathname);
    assert.ok(anchors, from + ' links to ' + href);
    if (target.hash)
      assert.ok(anchors.has(decodeURIComponent(target.hash.slice(1))), from + ' links to ' + href);
  }
});

test('sitemap, indexing policy, error page, search and sharing image are ready', () => {
  const sitemap = [...read('sitemap-0.xml').matchAll(/<loc>([^<]+)<\/loc>/g)].map(
    (match) => match[1],
  );
  assert.deepEqual(sitemap.sort(), [...pages.keys()].map(url).sort());
  assert.ok(read('sitemap-index.xml').includes(url('/sitemap-0.xml')));
  assert.ok(read('robots.txt').includes('Sitemap: ' + url('/sitemap-index.xml')));
  assert.match(read('404.html'), /name="robots" content="noindex"/);
  assert.ok(existsSync('dist/pagefind/pagefind.js'));
  const image = readFileSync('dist/share.png');
  assert.equal(image.readUInt32BE(16), 1200);
  assert.equal(image.readUInt32BE(20), 630);
  const headers = existsSync('dist/_headers') ? read('_headers') : '';
  assert.equal(headers.includes('X-Robots-Tag: noindex'), isPreview);
});
