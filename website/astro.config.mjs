import { defineConfig } from 'astro/config';
import { writeFile } from 'node:fs/promises';
import { isPreview, site } from './src/release.mjs';
import { unified } from '@astrojs/markdown-remark';
import starlight from '@astrojs/starlight';
import { pages, slug, repo } from './src/publication.mjs';
import { repositoryMarkdown } from './src/markdown.mjs';

function sidebarItems(entries) {
  const link = (page) => ({ slug: slug(page.file), label: page.label });
  return Object.entries(Object.groupBy(entries, (page) => page.topic ?? '')).flatMap(
    ([label, pages]) =>
      label ? [{ label, collapsed: true, items: pages.map(link) }] : pages.map(link),
  );
}

const image = new URL('/share.png', site).href;
export default defineConfig({
  site,
  trailingSlash: 'always',
  vite: { server: { fs: { allow: ['.', '../docs'] } } },
  markdown: { processor: unified({ remarkPlugins: [repositoryMarkdown] }) },
  integrations: [
    {
      name: 'preview-headers',
      hooks: {
        'astro:build:done': async ({ dir }) => {
          if (isPreview) await writeFile(new URL('_headers', dir), '/*\n  X-Robots-Tag: noindex\n');
        },
      },
    },
    starlight({
      title: 'Boring .NET Starter',
      head: [
        { tag: 'meta', attrs: { property: 'og:image', content: image } },
        { tag: 'meta', attrs: { property: 'og:image:width', content: '1200' } },
        { tag: 'meta', attrs: { property: 'og:image:height', content: '630' } },
        {
          tag: 'meta',
          attrs: {
            property: 'og:image:alt',
            content: 'Boring .NET Starter with its Aspire application diagram',
          },
        },
        { tag: 'meta', attrs: { name: 'twitter:image', content: image } },
        ...(isPreview ? [{ tag: 'meta', attrs: { name: 'robots', content: 'noindex' } }] : []),
      ],
      expressiveCode: { emitExternalStylesheet: false },
      disable404Route: true,
      favicon: '/mark.svg',
      social: [{ icon: 'github', label: 'GitHub', href: repo }],
      customCss: ['./src/styles/site.css'],
      components: {
        Header: './src/components/Header.astro',
        Sidebar: './src/components/Sidebar.astro',
        PageTitle: './src/components/Title.astro',
        Footer: './src/components/Footer.astro',
        MarkdownContent: './src/components/Content.astro',
      },
      sidebar: Object.entries(Object.groupBy(pages, (page) => page.group)).map(
        ([label, entries]) =>
          ['Documentation', 'Decisions'].includes(label)
            ? { slug: slug(entries[0].file), label: entries[0].label }
            : {
                label,
                collapsed: label === 'Reference' || label === 'Concepts',
                items: sidebarItems(entries),
              },
      ),
    }),
  ],
});
