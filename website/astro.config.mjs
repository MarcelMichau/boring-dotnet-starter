import { defineConfig } from 'astro/config';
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

export default defineConfig({
  site: process.env.SITE_URL || 'https://boringdotnetstarter.marcelmichau.dev',
  trailingSlash: 'always',
  vite: { server: { fs: { allow: ['.', '../docs'] } } },
  markdown: { processor: unified({ remarkPlugins: [repositoryMarkdown] }) },
  integrations: [
    starlight({
      title: 'Boring .NET Starter',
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
