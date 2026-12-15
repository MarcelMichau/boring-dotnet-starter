# Documentation website

Use the Node version in [.nvmrc](.nvmrc) and run these commands from this directory in a Git checkout.

```sh
npm ci
npm run dev
```

Search needs the production index. To review the static site, run the following commands and open the printed address.

```sh
npm run build:release
npm run deploy -- --dry-run
npm run upload:preview -- --dry-run --preview-name check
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


The npm overrides select patched releases of css-what and KaTeX used by SVG optimisation and Markdown linting. Remove them when upstream dependency ranges include the fixes.

## Write for engineers

Start with the outcome and prerequisites. Give each task one home and link to it from related pages. Use a descriptive title, a short opening paragraph and headings that name the task. Explain why a step matters when the reason is easy to miss.

Use `Acme.Shop` for a generated solution. Name the working directory, exact file paths and code fence languages. Show the complete change, including imports and registration, then a command and an observable result. Test from a fresh solution with the documented switches. Keep local walkthroughs independent of cloud accounts.

Update reference defaults and switch combinations alongside the code. Follow [Changing a decision](../docs/contributing.md#changing-a-decision) for architecture changes. Put migration steps for existing projects in the [changelog](../CHANGELOG.md).

## Release

[Workers Builds](https://developers.cloudflare.com/workers/ci-cd/builds/configuration/) needs the repository root so Astro can read Markdown outside this directory. Configure `boring-dotnet-starter` with the following settings.

| Setting | Value |
| --- | --- |
| Watch paths | `docs/*`, `website/*`, `README.md`, `CHANGELOG.md` |
| Build | `npm --prefix website ci && npm --prefix website run build:release` |
| Production branch | `main` |
| Deploy | `npm --prefix website run deploy` |
| Other branches | `npm --prefix website run upload:preview` with `DOCS_PREVIEW=1` |
| Environment | `NODE_VERSION=24.22.0`, `SKIP_DEPENDENCY_INSTALL=true` |

If manual builds work but pushes do not start a build, check that the [Cloudflare Workers & Pages GitHub App](https://developers.cloudflare.com/workers/ci-cd/builds/git-integration/github-integration/) has access to this repository under **GitHub → Settings → Applications → Installed GitHub Apps**. A successful manual build of a public repository does not verify webhook delivery.

Use [Cloudflare watch paths](https://developers.cloudflare.com/workers/ci-cd/builds/build-watch-paths/) here. A single trailing wildcard covers nested directories. When triggering a build manually with `cf builds create`, pass both `--branch main` and `--commit-hash <sha>` so the source link identifies the deployed commit.

Keep the build token in Cloudflare. The pinned [Cloudflare CLI](https://developers.cloudflare.com/cf/projects/#deploy-a-static-assets-directory) reads [cloudflare.config.ts](cloudflare.config.ts). Both `cf deploy dist` and `cf previews deploy dist` upload the static files that Astro already built. Keep the directory argument so the CLI skips framework setup. Manage the custom domain `boringdotnetstarter.marcelmichau.dev` in Cloudflare. The footer identifies the build revision. Leave `SITE_URL` unset to keep canonical links on the production domain.

Run `DOCS_PREVIEW=1 npm run build:release` to check the preview label and indexing rules. Rebuild without that variable before testing production. Use `npm run preview` for local content checks. Test redirects, response headers and 404s on the Cloudflare branch preview. The preview CLI dry run validates only the arguments. Workers Builds runs independently of GitHub. Check Documentation CI before merging. The weekly Documentation links workflow reports external failures for review.

After deployment, open a guide directly over HTTPS. Check its canonical URL, edit link, code styles and images. Search for the guide with Ctrl+K. Verify the missing slash redirects and an unknown path returns 404. Check for `X-Robots-Tag: noindex` on previews and its absence on production. Run Lighthouse on the home page, quickstart and representative guides. Aim for performance of at least 95 and accessibility of 100. Scores are advisory.

For a bad release, open **Workers & Pages → boring-dotnet-starter → Deployments**. Match the last working version to the build history, roll back to it and repeat the smoke checks. Revert or fix the source before the next automatic deployment.
