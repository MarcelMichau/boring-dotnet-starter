import { readFileSync } from 'node:fs';
import { defineCollection } from 'astro:content';
import { glob } from 'astro/loaders';
import { docsSchema } from '@astrojs/starlight/schema';
import { published, slug, repo } from './publication.mjs';

export const collections = {
  docs: defineCollection({
    loader: glob({
      base: '../docs',
      pattern: published.map((page) => page.file),
      generateId({ entry, base, data }) {
        const source = readFileSync(new URL(entry, base), 'utf8');
        data.title = source.match(/^# (.+)$/m)?.[1].replaceAll('`', '');
        data.editUrl = repo + '/edit/main/docs/' + entry;
        return slug(entry);
      },
    }),
    schema: docsSchema(),
  }),
};
