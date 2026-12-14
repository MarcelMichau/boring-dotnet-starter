# Boring .NET Starter documentation site

**Status** — Inventory tutorial complete. Resume at milestone 8. No deployment yet. Tick each item only after its acceptance checks pass. Record remaining work here during delivery and retire this file after launch.

**Production target** — `https://boringdotnetstarter.marcelmichau.dev` on Cloudflare Workers Static Assets. The hostname is proposed under the existing Cloudflare zone. Confirm availability before binding it.

## Reader outcomes

An engineer familiar with .NET can evaluate the template, run a generated application locally without Azure or a GitHub account, add a feature and find an exact technical answer. Explain Aspire, Azure and architecture choices where they affect the task. Link to upstream documentation for deeper background.

Use British English and the same default `Acme.Shop` solution throughout. Clearly distinguish shipped Orders functionality from reader additions. Show the pre-release status and known limitations. Track the latest default branch with a source revision link and migration guidance. No version selector.

## Content ownership and routes

| Source | Published destination and responsibility |
| --- | --- |
| `website/src/pages/` | Product homepage at `/` and site-specific presentation |
| `docs/README.md` | GitHub index and source for the documentation hub at `/docs/` |
| `docs/{getting-started,tutorials,guides,concepts,reference}/` | Canonical Markdown under matching `/docs/` paths |
| `docs/adr/README.md` and numbered records | Secondary Architecture Decisions index at `/docs/adr/` and stable numbered slugs. Preserve numbering, rationale, evidence and links. Keep authoring instructions in contributor material. |
| `docs/contributing.md`, `docs/known-gaps.md` | Repository only. Surface relevant limitations on affected pages. |
| Root README and changelog | Concise entry point and canonical migration notes respectively. Link to GitHub. |
| Generated solution README and operational guides | Personalised commands and runbooks for the selected switches. Link from public guidance at the point of use. |

Use a publication allowlist. Keep standard GitHub-flavoured Markdown, one visible H1, relative links, minimal YAML metadata, GitHub alerts and Mermaid. Reserve MDX for exceptional optional enhancements. Keep instructions usable on GitHub. Never serve raw template directives, build a second maintained Markdown tree or require .NET to render the site. For conditional examples, verify a generated solution separately and label its switches.

### Target navigation

Keep the sidebar shallow. Group Guides by task. Each row describes coverage, with page boundaries determined by reader needs. Only expose finished pages.

| Section | Pages and tasks |
| --- | --- |
| Getting started | Introduction and suitability, why boring, quickstart, prerequisites, create a solution, run locally, place and retrieve an order, explore the solution |
| Tutorials | Build an Inventory module from generation to tracing and integration tests |
| Guides / Development | Add a module, add and secure an endpoint, create a migration, handle expected failures, integrate an external service |
| Guides / Messaging and background work | Publish and consume integration events, create a durable workflow, create a job |
| Guides / Configuration | Add a feature flag, add a runtime setting, manage secrets |
| Guides / Testing | Run tests, write an integration test, verify module boundaries |
| Guides / Deployment | Prepare Azure, deploy, configure GitHub Actions, tear down an environment |
| Guides / Operations | Investigate a request, replay dead letters, run a job manually, handle data erasure |
| Guides / Upgrades | Upgrade a generated solution and its modules |
| Concepts | Architecture overview, modular monolith, module boundaries, API lifecycle, identity and access, data ownership, reliable messaging, durable workflows, jobs, configuration, observability, audit, testing strategy, Azure infrastructure |
| Reference | Template commands and switches, module template, solution structure, dependency rules, API conventions, permissions and roles, errors, configuration keys, messaging topology, environment defaults, Azure resources, scripts and commands, troubleshooting by symptom |
| Architecture Decisions | Separate header link, browsable index and all 28 current ADRs. Link individual decisions from related topics. |

### Migration map

Before moving each source, extend this table or a companion checklist with its existing heading anchors and destination URLs. Preserve settled decisions and defaults. If an inconsistency would require changing a decision, stop for approval and follow the ADR process. Update links and authority references in the same change as each move.

| Existing source under `docs/` | Primary destinations and details to preserve |
| --- | --- |
| `getting-started.md` | Local walkthrough, switch reference and upgrade guide including provenance, user secrets and migrations |
| `architecture/overview.md` | Introduction, architectural overview, platform assumptions and default values in Reference |
| `architecture/solution-layout.md` | Module boundaries, hosts, persistence, dependency rules, module creation and failure handling |
| `architecture/api-pipeline.md` | Request lifecycle, authentication, Entra provisioning, endpoint guides and API conventions including versioning, validation, idempotency, concurrency, limits and errors |
| `architecture/messaging.md` | Delivery guarantees, workflows, topology, ordering, event versions, publishing, consumption and replay |
| `architecture/configuration.md` | Configuration precedence, keys, flags, runtime settings, external services and secrets |
| `architecture/environments.md` | Azure topology, identity, costs, sizing, environment differences, deployment and migrations |
| `architecture/observability.md` | Telemetry, alerts, dashboards, smoke checks, cost controls and investigation guide |
| `architecture/audit.md` | Audit model, access, retention, reading the trail and erasure |
| `architecture/testing.md` | Strategy, test layers, commands, CI and deployed checks |
| `architecture/template.md` | Template and module options, scripts, generated extras. Move package internals and template testing to contributor material. |
| `adr/` | Preserve numbered sources and index. Repair cross-links to the redistributed material. |

Cross-check `template/content/boring/README.md` and its `docs/{runbooks,data-handling,external-services}.md` against the corresponding public guides. Keep operational procedures in the generated solution. Put common fixes beside the relevant steps and link the troubleshooting index to them. Use short signposts for important retired GitHub paths, and redirects for changed public routes. Check both Markdown and rendered anchors.

## Delivery checklist

### 1. Foundation

- [x] Isolate Astro, Starlight and npm under `website/`. Pin Node, commit the lockfile and keep the template toolchain unchanged. Put components, pages, styles and public assets here. Use open-source dependencies and prefer supported integrations.
- [x] Prove external Markdown loading with an existing page, a linked ADR, a heading fragment and an image. Start with the [Starlight loader](https://starlight.astro.build/reference/configuration/#docsloader). Reconcile required titles with GitHub H1s, resolve relative links and map repository-only targets to GitHub. Test a nested route and index. Document any gap before adding a transform.
- [x] Build static HTML with Pagefind. Configure the canonical origin and source revision per build. Keep runtime free of server code, analytics, third-party services and external font requests.
- [x] Add read-only documentation CI and validation incrementally. Prove a clean Node-only build from a fresh checkout, working navigation and search, and a failing check for a deliberately broken fragment. Remove the broken fixture from published content.

### 2. Local design prototype

- [x] Build six real examples using the final components and canonical content. Include the homepage, a Getting Started page, a code-heavy guide, a diagram-led concept, a dense reference table and one ADR.
- [x] Create an original modular-block SVG mark, wordmark and favicon. Use teal and emerald accents, slate neutrals, self-hosted Geist Sans and Mono, restrained motion and 70–80 character article lines. Support light, dark and system themes with a persisted override.
- [x] Build a short homepage with a pre-release indicator, suitability and limitations, Get started and GitHub links, copyable commands with installation context, linked features, architecture, design philosophy and next steps. Avoid repeating the same diagram twice.
- [x] Illustrate AppHost, API, Worker, modules, SQL, Service Bus, Durable Task and telemetry in an original accessible SVG. Make relationships understandable without hover or JavaScript. Use Mermaid with text explanations for dependencies, request flow, delivery, workflows, Azure and configuration.
- [x] Use Starlight navigation, breadcrumbs, collapsible sidebar, active headings, on-page contents, previous and next links, and mobile navigation. Try sidebar filtering and lower ADR search priority where supported. Provide Ctrl/Cmd+K search, contextual results and heading links.
- [x] Use Expressive Code for filenames, syntax, copy, highlights, diffs and terminals. Use shell tabs only for genuinely different instructions with readable Markdown fallback. Add edit and issue links, revision, accessible tables and a helpful 404. Omit feedback widgets, reading times and per-page dates.

The [website guide](../website/README.md) records the loader and link handling. The prototype demonstrates the diagram approach with the system overview, module catalogue and delivery flow.

### 3. Design review

- [x] Review all six examples locally on mobile and desktop in both themes. Test keyboard navigation, zoom, reduced motion, long lines, table overflow, diagram legibility and search. Check WCAG 2.2 AA manually alongside automation.
- [x] **Pause for design approval before bulk migration.** Record changes, resolve usability issues and reuse the approved prototype. No public preview required for this checkpoint.

The approved layout stays in place. Each homepage label now targets its own block or layer. The review covered six pages in both themes, including a 320 CSS pixel reflow check.

### 4. Local onboarding

- [x] Write the concise quickstart and explanatory walkthrough. Share command sources where practical, otherwise test for drift. Start from a public clone while the package is unpublished. Explain when the template fits, its exclusions and alternatives.
- [x] Verify installation, default generation, tool restore, token creation **before** startup, Aspire resource health, Scalar authorisation, order creation and retrieval, and tracing in Aspire. Point to the corresponding source files. Verify from a clean environment without cloud credentials.
- [x] Validate platform-specific instructions and troubleshooting. Cover the optional Orders sample, workflows, CI and restore behaviour in Reference. Messaging is always present.

Verified the public clone with an isolated home directory on Linux using Docker, the cached NuGet packages and no cloud sign-in. The first tool restore hit the SDK command mismatch and the retry succeeded. The walkthrough uses the generated retry script. Scalar returned 201 for the example, the read returned 200 with the same ID, and both traces appeared in Aspire. Windows and macOS guidance was reviewed without running those platforms.

### 5. Concepts, reference and ADRs

- [x] Migrate one source area at a time using the map. Update `AGENTS.md`, contributor instructions, indexes and affected links together. Retain the settled-decision rule for the new authoritative locations. Confirm all headings are accounted for and all decisions remain accessible.
- [x] Verify defaults against source and generated output. Confirm every ADR is reachable, search includes the new pages and no internal planning material is published.

The [documentation hub](../docs/README.md) links 14 Concepts pages and 24 Reference pages. The [decision index](../docs/adr/README.md) links all 28 records. The ten former architecture files preserve the original 118 section headings and link to their new owners. These compatibility pages and contributor instructions stay outside the published site.

### 6. Practical guides

- [x] Cover every guide group above. Use a short task, prerequisites, numbered steps, expected result, verification, relevant fixes and related links. Explain one model per concept and make reference values easy to scan.
- [x] Show complete changes with filenames, necessary context and real identifiers. Compile representative examples. Avoid unexplained placeholders. Distinguish conceptual examples from verified procedures. Keep costly infrastructure checks explicit and separate.

The [guide index](../docs/guides/README.md) links 25 tasks across seven topics. The site checks that each appears once and tests navigation filtering by topic and page title.

Verified the examples in a disposable default Acme.Shop solution. The build, 19 Orders unit tests, 83 architecture tests, 9 contract tests, 83 Orders integration tests and 10 system tests passed, including extra checks for the examples. Reviewed the generated index SQL, event schema and OpenAPI changes. Repeated the messaging changes with workflows disabled and ran the architecture and Orders integration suites. Tested patch application on scratch copies from the same template version. Bootstrap and teardown used offline previews only. Live Azure operations, GitHub deployment and upgrades across published releases remain unverified.

### 7. Inventory tutorial

- [x] Generate Inventory with the solution's own module template. Add stock items, persistence, a migration and a protected endpoint. Follow the template's module boundaries.
- [x] Verify the event design before writing the consumer. [OrderPlacedV1](../template/content/boring/src/Modules/Orders/Starter.Orders.Contracts/IntegrationEvents/OrderPlacedV1.cs) lacks SKU and quantity. Proposed exercise — publish a separate stock request from Orders with the required lines, preserving the shipped contract. Keep all tutorial changes in the example solution.
- [x] Consume the event, verify stock changes exactly once on redelivery, run integration tests and follow the trace. Reproduce the tutorial from a fresh default solution without relying on earlier guides.

The [five-part Inventory tutorial](../docs/tutorials/inventory.md) starts from a default solution. A local run returned 401 without a token and 200 with `Inventory.Read`. Ordering two units reduced `SKU-1` from 100 to 98 and left `SKU-2` at 100. The API and both Worker consumers shared a trace ID. The `inventory` verifier used the Markdown examples in a fresh packaged solution and passed 288 tests, including a targeted Service Bus replay. No template output changed.

### 8. Release and maintenance

- [ ] Finish the checks below. Add titles, descriptions, canonical URLs, sitemap, robots rules, social metadata and sharing images. Verify direct deep links and real 404 responses.
- [ ] Keep the root README concise with status, installation, feature summary, documentation links, contributing and licence. Add a contributor style guide and a documentation-impact checklist to repository instructions. Cover switches, conventions, decisions, examples, deployment, breaking changes and migration notes.
- [ ] After explicit authorisation for remote changes, configure Cloudflare, verify a preview and publish. Check TLS, production canonical URLs, search, assets, redirects, edit links and rollback procedure. Retire this plan after moving durable maintenance instructions into contributor documentation.

## Verification and release mechanics

The following npm scripts are the proposed interface to implement in milestone 1. Run from `website/`.

```sh
npm ci
npm run dev
npm run check
npm run build
npm run test:site
npm run preview
```

Run the dev and preview servers interactively. CI runs install, check, build and site tests. Check Astro and TypeScript diagnostics, Markdown formatting and lint, metadata, duplicate routes, internal links and fragments, assets, Mermaid rendering and accessibility. Test rendered pages and Pagefind after building. Run external link checks on a schedule as advisory. Measure Lighthouse on representative pages, aiming for performance ≥95 and accessibility 100. Keep scores advisory until reproducible.

Use `.github/workflows/docs-ci.yml` for relevant pull requests and pushes to `main`, plus manual runs. Include docs, website, linked root documents and workflow inputs. Include relevant template and verifier changes for example tests. Leave Template CI intact. Require documentation checks before merge, accounting for skipped workflows when configuring branch protection.

Run existing checks from the repository root for template-dependent examples.

```sh
dotnet eng/verify-template.cs -- default modules orders-modules inventory
```

The `inventory` case applies the tutorial examples and checks the migration, endpoints and message replay. Verify the live onboarding and trace steps separately. Keep repository tooling in .NET file-based apps under `eng/`. Run full template verification when generated output changes. Never provision Azure in the ordinary site build.

Use [Workers Builds](https://developers.cloudflare.com/workers/ci-cd/builds/configuration/) with repository-root access to both content and website. Build and validate before deploying only `website/dist/` with pinned Wrangler. Configure relevant watch paths. The Cloudflare build runs independently of GitHub checks, so repeat essential validation there. Keep deployment credentials out of GitHub.

Enable [branch previews](https://developers.cloudflare.com/workers/ci-cd/builds/build-branches/) after design approval and remote authorisation. Label previews and send `X-Robots-Tag: noindex` on preview responses. Verify the header is absent in production. Publish relevant pushes to `main` automatically only after launch readiness. Check the existing zone and hostname for conflicts before attaching the [Worker custom domain](https://developers.cloudflare.com/workers/configuration/routing/custom-domains/). Leave existing DNS records untouched if there is a conflict.

## Open checks

- [x] Prove the Markdown integration and record any necessary exceptions to GitHub-compatible authoring.
- [x] Review the prototype and agree on final page boundaries, navigation and visual details.
- [x] Verify the tutorial event proposal against the generated module and messaging conventions.
- [ ] Confirm the proposed subdomain, preview controls and deployment settings before launch.
