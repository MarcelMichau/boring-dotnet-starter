import { readFileSync } from 'node:fs';
import { defineCollection } from 'astro:content';
import { glob } from 'astro/loaders';
import { docsSchema } from '@astrojs/starlight/schema';
import { published, slug, repo } from './publication.mjs';

const sentences = new Intl.Segmenter('en', { granularity: 'sentence' });

function summary(source: string) {
  const intro = (source.split(/^## Context\s*$/m)[1] ?? source.split(/^# .+$/m)[1] ?? '')
    .trim()
    .split(/\r?\n\r?\n/)[0]
    .replace(/\[([^\]]+)\]\([^)]+\)/g, '$1')
    .replace(/[`*]/g, '')
    .replace(/\s+/g, ' ');
  let description = '';
  for (const { segment } of sentences.segment(intro)) {
    if (description && description.length + segment.length > 165) break;
    description += segment;
  }
  return description.length > 165
    ? description.slice(0, 162).replace(/\s+\S*$/, '') + '…'
    : description.trim();
}

// Astro caches rendered Markdown here. Changes to Starlight integrations alone do not
// invalidate it, so use `npm run build -- --force` after changing code rendering.
export const collections = {
  docs: defineCollection({
    loader: glob({
      base: '../docs',
      pattern: published.map((page) => page.file),
      generateId({ entry, base, data }) {
        const source = readFileSync(new URL(entry, base), 'utf8');
        data.title = source.match(/^# (.+)$/m)?.[1].replaceAll('`', '');
        data.description ??= summary(source);
        data.editUrl = repo + '/edit/main/docs/' + entry;
        return slug(entry);
      },
    }),
    schema: docsSchema(),
  }),
};
