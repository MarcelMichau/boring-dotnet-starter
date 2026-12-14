import { readdirSync } from 'node:fs';

export const repo = 'https://github.com/MarcelMichau/boring-dotnet-starter';
export const slug = (file) => ('docs/' + file).replace(/\.md$/, '').replace(/\/README$/, '');
const section = (group, folder, names) =>
  names.map((name) => ({ group, file: folder + '/' + name + '.md' }));

export const pages = [
  { group: 'Documentation', file: 'README.md', label: 'Documentation' },
  { group: 'Getting started', file: 'getting-started/introduction.md', label: 'Introduction' },
  ...section('Getting started', 'getting-started', ['quickstart', 'first-order', 'explore']),
  ...section('Guides', 'guides', ['add-a-module']),
  ...section('Concepts', 'concepts', [
    'overview',
    'modules',
    'data',
    'api-lifecycle',
    'identity',
    'failures',
    'reliable-messaging',
    'workflows',
    'jobs',
    'configuration',
    'observability',
    'audit',
    'testing',
    'azure',
  ]),
  ...section('Reference', 'reference', [
    'defaults',
    'template-options',
    'module-template',
    'repository',
    'solution-structure',
    'dependencies',
    'api',
    'permissions',
    'entra',
    'configuration',
    'feature-flags',
    'runtime-settings',
    'messaging',
    'delivery',
    'environments',
    'deployment',
    'scripts',
    'telemetry',
    'alerts',
    'audit',
    'tests',
    'architecture-tests',
    'verification',
    'platform',
  ]),
  { group: 'Decisions', file: 'adr/README.md', label: 'Architecture decisions' },
];

export const records = readdirSync('../docs/adr')
  .filter((name) => /^\d{4}-.+\.md$/.test(name))
  .sort()
  .map((name) => ({ group: 'Decisions', file: 'adr/' + name }));
export const published = [...pages, ...records];
