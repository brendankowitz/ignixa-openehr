# Ignixa openEHR docs site

The documentation website, built with [Astro](https://astro.build) and [Starlight](https://starlight.astro.build). It is published at <https://brendankowitz.github.io/ignixa-openehr/>.

## Requirements

Node.js 22.23.4 or later (see `engines` in `package.json`), npm, and `git` on `PATH` (the sync checks link targets against the files git tracks).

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

The dev server does not re-run the sync. After you edit `docs/adr`, `docs/guides` or a listed project README, run `npm run sync`.

## Where content lives

| Content | Edit here | Notes |
|---|---|---|
| Hand-written pages (Getting Started, Server, Core SDK, FHIR Integration, Conformance, landing page) | `src/content/docs/**` | Each page needs `title` and `description` frontmatter. |
| ADRs | `docs/adr/*.md` at the repository root | Synced to `src/content/docs/adr/`. |
| Guides | `docs/guides/**/*.md` at the repository root | Synced to `src/content/docs/guides/`. |
| Project reference | Each project's `README.md` under `src/`, as listed in `REFERENCE_READMES` in `scripts/sync-docs.mjs` | Synced to `src/content/docs/reference/`. To publish another README, add it to that list. |
| Sidebar | `sidebar.mjs` | `scripts/check-build.mjs` asserts a built page exists for every entry. |
| Site settings | `astro.config.mjs` | Site URL, base path `/ignixa-openehr/`, social link, edit link. |

## How the sync works

`docs/adr`, `docs/guides` and the listed project READMEs are the single source of truth. `scripts/sync-docs.mjs` (which parses markdown with `mdast-util-from-markdown`) runs automatically before `dev` and `build` and:

1. Reads every git-tracked `*.md` under `docs/adr` and `docs/guides`, recursively, and each README in `REFERENCE_READMES`, an ordered list that gives every README a fixed route under `reference/` (for example `src/Core/Ignixa.OpenEhr.Rm/README.md` becomes `reference/rm`). An untracked or gitignored `.md` file there, such as a local draft, is not published (and a link to it fails), so `git add` a new doc before previewing it. Each listed README path must be canonical (repo-relative, `/` separators, no `.` or `..` segments, `src/<dir>/.../README.md`) and tracked by git with exactly that case. Every source must resolve inside the checkout, symlinks and junctions included. Paths are resolved relative to the script, never the working directory.
2. Writes each doc to `src/content/docs/adr/` or `src/content/docs/guides/` with the same relative path, and each README to `src/content/docs/reference/<name>.md`. These three folders are generated: they are cleared and rewritten on every run and are gitignored, so never edit or add files there.
3. Takes the page `title` from the plain text of the first `# ` H1 (its text and code spans, with each `<br>` read as a space, the tag identified by an HTML parser so a `>` in a quoted attribute, as in `<br title=">">`, does not end it; other raw HTML, images and Markdown syntax are dropped) and removes that H1 (Starlight renders the title). The ADR and reference indexes label each page with the same plain text, escaped for Markdown link text. It adds an `editUrl` pointing at the source file (the doc or the README) on GitHub.
4. Rewrites relative links. A link to another synced file (a doc or a listed README) becomes its site route, anchors included, so docs and READMEs can link to each other. Any other relative link becomes a GitHub URL: `https://github.com/brendankowitz/ignixa-openehr/blob/main/...` for a file, or `.../tree/main/...` for a directory. A trailing slash means a directory: `dir/` becomes the tree URL, but a file or synced page written with one (`Foo.cs/`, `guide.md/`) fails. Relative images become `https://raw.githubusercontent.com/...` URLs; an image (or a reference definition an image uses) that resolves to a directory fails. Apart from the H1 and those destinations, the markdown is copied unchanged. Text the CommonMark parser treats as code or HTML is never rewritten, nor are external, `mailto:`, `#anchor` or `?query` links. Raw HTML must therefore not use relative URLs: the sync fails on a relative URL in a raw HTML attribute (outside comments), so write such links and images in Markdown. The attributes checked are `href`, `src`, `srcset`, `imagesrcset`, `poster`, `data` (on `<object>`), `action`, `formaction`, `cite`, `background`, `longdesc`, `ping` (each URL of its space-separated list) and, in inline SVG, `href` and `xlink:href`. A URL passes if it has a scheme (`http:` and `https:` also need `//host`, with a non-empty host that `new URL` parses, so `https:///x`, `http://`, `https://@/x` and `https://:443/x` fail, and with no userinfo: an `@` before the host, as in `https://user@example.org/x`, fails, since docs have no reason to embed credentials and such a URL is phishing-shaped; this reverses the earlier acceptance of userinfo), is protocol-relative (`//`, checked as the `https:` URL it becomes on both sites, so it too needs a host `new URL` parses and no userinfo: `///x`, `//:443/x` and `//user@example.org/x` fail) or is a `#fragment` (except in `ping`, where a fragment-only URL would ping the page's own path, which differs between GitHub and the site), judged after trimming only HTML's ASCII whitespace (tab, line feed, form feed, carriage return, space), as a browser does: a Unicode space such as `&nbsp;` before an absolute URL makes it page-relative, so it fails. The check exists to stop links breaking on the site; it is not a security filter. The sources are trusted repository content, so any URL with a scheme is accepted by design, `C:/...`, `javascript:` and `file:` included. Raw HTML in the H1 is checked too, although the page drops the H1. A failure names the file, the attribute and the reason (a relative URL, a leading Unicode space, an `http:`, `https:` or protocol-relative URL with no host or with userinfo, a fragment-only `ping`), but never the attribute value or the URL, which could hold credentials or a query token and would be written to the build log. A failing Markdown link, image or reference definition is reported by the file, the node's line:column, its kind and a fixed reason only (outside the repository, an invalid percent-escape, a missing target, a file written with a trailing slash, an image of a directory). Nothing derived from the destination is printed, not even the repository path it resolves to, since any part of it (path, `?query` or `#fragment`) could hold a token; the line:column finds it.
5. Generates `src/content/docs/adr/index.md` (an index of every ADR, sorted by file name) and `src/content/docs/reference/index.md` ("Project reference", listing the README pages in list order). The sidebar's Reference group is autogenerated from `reference/`.

Every relative link target that is not a synced file must be tracked by git. The sync runs `git ls-files` once, enumerates the docs from that list and checks link targets and listed READMEs against it, not the file system, so a path that exists only on your machine (`bin/`, `node_modules/`, an untracked or gitignored settings file) fails, because it would 404 on GitHub. A directory counts as tracked if any tracked file is under it. Matching is case-sensitive, as on GitHub. If `git` is missing or the repository is not a git work tree, the sync fails rather than fall back to the file system.

The sync fails, naming the file, if `docs/adr` or `docs/guides` is missing, not a directory or has no tracked file, if a listed README path is not canonical, is not tracked by git or is missing from the working tree, if a source resolves outside the repository through a link, or if a source has no H1 (or one with no text, or one whose text GFM strikes through: the sync parses the source with the GFM strikethrough extension (`micromark-extension-gfm-strikethrough`, with `singleTilde` on, as the site renderer strikes through `~text~` too) for this check only, and refuses an H1 that holds a strikethrough, which the title would show as literal tildes; tildes GFM leaves as text, such as `~5 minutes`, `~~~`, `a~(b)~c` (the runs fail GFM's punctuation-aware flanking), escaped `\~` or `&#126;`, and tildes in inline code, are allowed), already has frontmatter, links outside the repository or to a path git does not track (GitHub URLs are not covered by the link validator, so the sync checks them), or takes the route of a generated index (`docs/adr/index.md`, for example). Source files, READMEs included, must therefore be plain markdown with an H1 and no frontmatter. Nothing is deleted if any file fails.

Mermaid blocks in the ADRs render as plain code blocks; the site has no Mermaid plugin.

## Conformance page

`src/content/docs/conformance.mdx` renders `src/components/ConformanceReport.astro`, which reads the committed report `docs/conformance-report.json` (written by `test/conformance/run_cnf.py`; see "Outputs" in `test/conformance/README.md`) from the repository at build time. The report is the page's single source: it is not copied into the site, so regenerating and committing it is all it takes to update the page.

`summarizeReport` in `src/lib/conformance.mjs` validates the report (schema `"1.0"`) before anything renders. A missing file, invalid JSON, an unsupported `schemaVersion`, a missing or mistyped field, an unknown test outcome, named-exception category or approval, a runner check list other than exactly one `tenant-zero-unreachable` and one `tenant-isolation` with status `PASS` or `FAIL`, a suite, or a variant's differing test, of a suite that `test/conformance/conformance.json` does not configure (the runner refuses those; a partial run of some configured suites is accepted), a malformed variant, or totals that do not add up (`total` = `passed` + `failed` + `namedExceptions` + `skipped`, the top-level summary equal to the sum of the suite summaries, each suite summary equal to the count of its tests' outcomes) fails the build with an error naming the field. A malformed named-exception `reference` or `evidence` is reported by its field path (for example `namedExceptions[3] (NE-004).reference`) and a fixed reason only, never by any part of its value. Unknown extra keys are ignored, because the format is additive. A failed test or a failed runner check, in the primary run or a variant, does not fail the build; the page shows it in a caution aside.

The page shows the run configuration, the results per suite with totals, the runner checks, any variant runs (their configuration differences, summary, runner checks and differing tests), the named exceptions grouped by category, and the runner adaptations. A named exception's reference that is a repository path links to its GitHub blob (anchor kept); an `http(s)` reference is linked as is.

## Build checks

- `starlight-links-validator` fails `astro build` on any broken internal link.
- `scripts/check-build.mjs` (`postbuild`) fails if the synced ADR 2612 or feature matrix page is missing or lacks its title, if any synced doc or listed README has no page in `dist/`, if `dist/adr/index.html` or `dist/reference/index.html` is missing, if any sidebar entry has no page in `dist/`, or if the conformance page's totals row or runner checks do not match `docs/conformance-report.json`.
- `scripts/check-build.mjs` also checks every link in `dist/` (each `href` and `src`) to this repository's `main` branch on GitHub, wherever it comes from (hand-written pages, synced docs, the conformance report's references, Starlight's "Edit page" links): `https://github.com/brendankowitz/ignixa-openehr/blob/main/<path>`, `.../edit/main/<path>` and `https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/<path>` must name a git-tracked file, and `.../tree/main/<path>` a directory with tracked files, exactly as written (case included) once the `#anchor` and `?query` are stripped and percent-escapes decoded. It lists every bad link with its page, the line:column of the element that holds it, its kind (`blob`, `tree`, `edit` or `raw`) and a fixed reason (not a tracked file, not a directory with tracked files, or an invalid percent-escape), never the URL or the repository path it names, since any part of a URL could hold a token. Checking against `git ls-files` (the same list the sync uses) means a file deleted or renamed anywhere in the repository breaks the docs build, which is why `.github/workflows/docs.yml` runs on every pull request and push to `main`, not only on docs changes. The generated ADR and reference indexes set `editUrl: false`, since their files are gitignored.

## Dependencies

Versions are pinned exactly in `package.json`, and `package-lock.json` is committed and resolves from the public npm registry. Keep `npm audit` free of high and critical findings; use `overrides` in `package.json` for transitive fixes.
