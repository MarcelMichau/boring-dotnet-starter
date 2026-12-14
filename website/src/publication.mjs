import { readdirSync } from 'node:fs';

export const repo = 'https://github.com/MarcelMichau/boring-dotnet-starter';
export const slug = (file) => ('docs/' + file).replace(/\.md$/, '').replace(/\/README$/, '');
const section = (group, folder, names) =>
  names.map((name) => ({ group, file: folder + '/' + name + '.md' }));

const guideTopics = {
  Development: [
    'add-a-module',
    'add-an-endpoint',
    'secure-an-endpoint',
    'create-a-migration',
    'handle-failures',
    'external-service',
  ],
  'Messaging and background work': [
    'publish-an-event',
    'consume-an-event',
    'create-a-workflow',
    'create-a-job',
  ],
  Configuration: ['add-a-feature-flag', 'add-a-runtime-setting', 'manage-secrets'],
  Testing: ['run-tests', 'write-an-integration-test', 'verify-boundaries'],
  Deployment: ['prepare-azure', 'github-actions', 'deploy-to-azure', 'tear-down'],
  Operations: ['investigate-a-request', 'run-a-job', 'replay-dead-letters', 'erase-audit-identity'],
  Upgrades: ['upgrade'],
};

export const pages = [
  { group: 'Documentation', file: 'README.md', label: 'Documentation' },
  { group: 'Getting started', file: 'getting-started/introduction.md', label: 'Introduction' },
  ...section('Getting started', 'getting-started', ['quickstart', 'first-order', 'explore']),
  ...section('Tutorials', 'tutorials', [
    'inventory',
    'stock-endpoint',
    'stock-event',
    'stock-replay',
    'stock-trace',
  ]),
  { group: 'Guides', file: 'guides/README.md', label: 'All guides' },
  ...Object.entries(guideTopics).flatMap(([topic, names]) =>
    section('Guides', 'guides', names).map((page) => ({ ...page, topic })),
  ),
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
