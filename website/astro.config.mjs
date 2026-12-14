import { defineConfig } from 'astro/config';
import { unified } from '@astrojs/markdown-remark';
import starlight from '@astrojs/starlight';
import { pages, slug, repo } from './src/publication.mjs';
import { repositoryMarkdown } from './src/markdown.mjs';

export default defineConfig({
  site: process.env.SITE_URL || 'https://boringdotnetstarter.marcelmichau.dev',
  trailingSlash: 'always',
  vite: { server: { fs: { allow: ['.', '../docs'] } } },
  markdown: { processor: unified({ remarkPlugins: [repositoryMarkdown] }) },
  integrations: [
    starlight({
      title: 'Boring .NET Starter',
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
      sidebar: pages.map((page) => ({
        label: page.group,
        items: [{ slug: slug(page.file), label: page.label }],
      })),
    }),
  ],
});
