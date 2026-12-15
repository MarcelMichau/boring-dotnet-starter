import { defineConfig } from 'cf/config';

export default defineConfig({
  worker: {
    name: 'boring-dotnet-starter',
    compatibilityDate: '2026-12-08',
    workersDev: false,
    previewUrls: true,
    assets: {
      htmlHandling: 'force-trailing-slash',
      notFoundHandling: '404-page',
    },
  },
});
