# Ignixa openEHR docs site

The documentation website, built with [Astro](https://astro.build) and [Starlight](https://starlight.astro.build). It is published at <https://brendankowitz.github.io/ignixa-openehr/>.

## Requirements

Node.js 22.23.4 or later (see `engines` in `package.json`) and npm.

## Commands

Run these from `docs/site`.

| Command | What it does |
|---|---|
| `npm ci` | Install the pinned dependencies from `package-lock.json`. |
| `npm run dev` | Sync the canonical docs, then start the dev server on <http://localhost:4327/ignixa-openehr/>. |
| `npm run build` | Sync, build to `dist/`, validate internal links (a broken link fails the build), then run `scripts/check-build.mjs`. |
| `npm run preview` | Serve the built `dist/` on port 4327. |
| `npm test` | Run the unit tests (`node:test`) in `scripts/` and `src/lib/`. |
| `npm run sync` | Run only the docs sync. |

The dev server does not re-run the sync. After you edit `docs/adr` or `docs/guides`, run `npm run sync`.

## Where content lives

| Content | Edit here | Notes |
|---|---|---|
| Hand-written pages (Getting Started, Server, Core SDK, FHIR Integration, Conformance, landing page) | `src/content/docs/**` | Each page needs `title` and `description` frontmatter. |
| ADRs | `docs/adr/*.md` at the repository root | Synced to `src/content/docs/adr/`. |
| Guides | `docs/guides/**/*.md` at the repository root | Synced to `src/content/docs/guides/`. |
| Sidebar | `sidebar.mjs` | `scripts/check-build.mjs` asserts a built page exists for every entry. |
| Site settings | `astro.config.mjs` | Site URL, base path `/ignixa-openehr/`, social link, edit link. |

## How the sync works

`docs/adr` and `docs/guides` are the single source of truth. `scripts/sync-docs.mjs` (which parses markdown with `mdast-util-from-markdown`) runs automatically before `dev` and `build` and:

1. Reads every `*.md` under `docs/adr` and `docs/guides`, recursively. Paths are resolved relative to the script, never the working directory.
2. Writes each file to `src/content/docs/adr/` or `src/content/docs/guides/` with the same relative path. These two folders are generated: they are cleared and rewritten on every run and are gitignored, so never edit or add files there.
3. Takes the page `title` from the first `# ` H1 and removes that H1 (Starlight renders the title). It adds an `editUrl` pointing at the source file on GitHub.
4. Rewrites relative links. A link to another synced file becomes a site route, anchors included. Any other relative link becomes a `https://github.com/brendankowitz/ignixa-openehr/blob/main/...` URL. Relative images become `https://raw.githubusercontent.com/...` URLs. Apart from the H1 and those destinations, the markdown is copied unchanged. Text the CommonMark parser treats as code or HTML is never rewritten, nor are external, `mailto:`, `#anchor` or `?query` links. Raw HTML must therefore not use relative URLs: the sync fails on a relative URL in a raw HTML attribute (outside comments), so write such links and images in Markdown. The attributes checked are `href`, `src`, `srcset`, `imagesrcset`, `poster`, `data` (on `<object>`), `action`, `formaction`, `cite`, `background`, `longdesc` and, in inline SVG, `href` and `xlink:href`. A URL passes if it has a scheme (`http:` and `https:` also need `//host`), is protocol-relative (`//`) or is a `#fragment`.
5. Generates `src/content/docs/adr/index.md` (an index of every ADR, sorted by file name).

The sync fails, naming the file, if `docs/adr` or `docs/guides` is missing or not a directory, or if a source has no H1, already has frontmatter, links outside the repository or to a repository path that does not exist (GitHub URLs are not covered by the link validator, so the sync checks them), or is itself `docs/adr/index.md`. Source files must therefore be plain markdown with an H1 and no frontmatter. Nothing is deleted if any file fails.

Mermaid blocks in the ADRs render as plain code blocks; the site has no Mermaid plugin.

## Conformance page

`src/content/docs/conformance.mdx` renders `src/components/ConformanceReport.astro`. It reads an optional `src/data/conformance/report.json` at build time, which CI drops in later (the file is gitignored). Without it the page shows a "Not yet published" note. A malformed or unsupported report fails the build. The input schema stub is in `src/data/conformance/README.md`.

## Build checks

- `starlight-links-validator` fails `astro build` on any broken internal link.
- `scripts/check-build.mjs` (`postbuild`) fails if the synced ADR 2612 or feature matrix page is missing or lacks its title, or if any sidebar entry has no page in `dist/`.

## Dependencies

Versions are pinned exactly in `package.json`, and `package-lock.json` is committed and resolves from the public npm registry. Keep `npm audit` free of high and critical findings; use `overrides` in `package.json` for transitive fixes.
