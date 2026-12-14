# Documentation website

Use the Node version in [.nvmrc](.nvmrc) and run these commands from this directory in a Git checkout.

```sh
npm ci
npm run dev
```

Search needs the production index. To review the static site, run the following commands and open the printed address.

```sh
npm run check
npm run build
npx playwright install --only-shell chromium
npm run test:site
npm run preview
```

On Linux, Playwright may also need system dependencies. CI installs them with `--with-deps`. Use `npx astro preview stop` to stop the local preview.

## Add a page

1. Write GitHub-compatible Markdown under [docs](../docs/README.md) with one H1. Add a short YAML description for search. Use relative links and images.
2. Add the source path to [the publication list](src/publication.mjs). The sidebar and site tests share this list. For a guide, add its filename without the extension to the appropriate group in `guideTopics` and link it once from the [guide index](../docs/guides/README.md). Numbered decision records are discovered automatically. Link each one once from the [decision index](../docs/adr/README.md).
3. Check the built page, links and navigation in both themes. Use a Mermaid fence for a flowchart and add a plain text description after the language name.

Starlight's default loader expects content inside the site. Astro's glob loader reads the selected repository files directly and supplies their H1s as Starlight titles. The Markdown transform removes the repeated H1, maps links to published routes or GitHub and renders Mermaid to static SVG. Astro processes relative images. Keep the template's conditional files out of the publication list.

Set `SITE_URL` to change the canonical origin. The footer uses the build revision or local Git HEAD. The build writes only static files to `dist/`. No deployment is configured.

The npm overrides select patched releases of css-what and KaTeX used by SVG optimisation and Markdown linting. Remove them when upstream dependency ranges include the fixes.
