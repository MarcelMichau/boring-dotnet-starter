import { relative, resolve, dirname } from 'node:path';
import { existsSync } from 'node:fs';
import { visit } from 'unist-util-visit';
import { renderMermaidSVG } from 'beautiful-mermaid';
import { published, slug, repo } from './publication.mjs';

export function repositoryMarkdown() {
  return (tree, file) => {
    const root = resolve('..');
    if (!file.path || !file.path.startsWith(resolve('../docs') + '/')) return;
    tree.children = tree.children.filter((node) => node.type !== 'heading' || node.depth !== 1);
    visit(tree, 'link', (node) => {
      if (/^(?:[a-z]+:|#|\/)/i.test(node.url)) return;
      const [path, hash] = node.url.split('#');
      const target = resolve(dirname(file.path), path);
      const source = relative(root, target);
      if (source.startsWith('..') || !existsSync(target))
        file.fail('Missing repository target: ' + node.url, node);
      const entry = relative(resolve('../docs'), target);
      const href = published.some((p) => p.file === entry)
        ? '/' + slug(entry) + '/'
        : repo + '/blob/main/' + source;
      node.url = href + (hash ? '#' + hash : '');
    });
    visit(tree, 'code', (node, i, parent) => {
      if (node.lang !== 'mermaid') return;
      const svg = renderMermaidSVG(node.value, { bg: '#f1faf7', fg: '#103f39', accent: '#007562' });
      parent.children[i] = {
        type: 'image',
        alt: node.meta || 'Flow diagram',
        url: 'data:image/svg+xml;base64,' + Buffer.from(svg).toString('base64'),
      };
    });
  };
}
