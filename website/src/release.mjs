export const site = process.env.SITE_URL || 'https://boringdotnetstarter.marcelmichau.dev';
export const isPreview =
  process.env.DOCS_PREVIEW === '1' ||
  Boolean(process.env.WORKERS_CI_BRANCH && process.env.WORKERS_CI_BRANCH !== 'main');
