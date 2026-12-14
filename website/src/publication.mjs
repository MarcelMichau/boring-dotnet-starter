export const repo = 'https://github.com/MarcelMichau/boring-dotnet-starter';
export const pages = [
  { group: 'Getting started', file: 'getting-started/introduction.md', label: 'Introduction' },
  { group: 'Getting started', file: 'getting-started/quickstart.md' },
  { group: 'Getting started', file: 'getting-started/first-order.md' },
  { group: 'Getting started', file: 'getting-started/explore.md' },
  { group: 'Guides', file: 'guides/add-a-module.md' },
  { group: 'Concepts', file: 'concepts/reliable-messaging.md' },
  { group: 'Reference', file: 'reference/template-options.md' },
  {
    group: 'Architecture decisions',
    file: 'adr/0026-add-modules-with-a-generated-item-template.md',
    label: '0026 · Module generation',
  },
];
export const slug = (file) => 'docs/' + file.replace(/\.md$/, '').replace(/\/README$/, '');
