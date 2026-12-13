// Mirrors docs/adr/** and docs/guides/** (the single source of truth) into the Starlight content
// collection as generated, gitignored pages. See ../README.md.
import { execFileSync } from 'node:child_process';
import { lstat, mkdir, readdir, readFile, realpath, rm, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { fromHtml } from 'hast-util-from-html';
import { fromMarkdown } from 'mdast-util-from-markdown';

const REPO_URL = 'https://github.com/brendankowitz/ignixa-openehr';
const RAW_URL = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';
const SITE_BASE = '/ignixa-openehr/';
const SOURCE_DIRS = ['adr', 'guides'];
const CONTENT_SUBPATH = ['src', 'content', 'docs'];

const posixRelative = (from, to) => path.relative(from, to).split(path.sep).join('/');

/** Site route for a synced source file, e.g. `docs/adr/Foo.md` -> `/ignixa-openehr/adr/foo/`. */
export function routeFor(repoRelativePath) {
  const withoutDocs = repoRelativePath.replace(/^docs\//, '').replace(/\.md$/i, '').toLowerCase();
  const slug = withoutDocs.replace(/(^|\/)index$/, '');
  return slug === '' ? SITE_BASE : `${SITE_BASE}${slug}/`;
}

const decodePath = (rawPath, repoRelativePath) => {
  try {
    return rawPath.split('/').map(decodeURIComponent).join('/');
  } catch {
    throw new Error(`${repoRelativePath}: link path "${rawPath}" contains an invalid percent-escape`);
  }
};

// Each segment is encoded exactly once (the path was decoded first); parentheses are encoded too so the
// emitted destination never needs balancing.
const encodePath = (resolved) =>
  resolved
    .split('/')
    .map((segment) => encodeURIComponent(segment).replace(/[()]/g, (c) => `%${c.charCodeAt(0).toString(16).toUpperCase()}`))
    .join('/');

function resolveTarget(target, { repoRelativePath, syncedPaths, exists, isDirectory }, isImage = false) {
  // Empty (`[a]()`, the current page), absolute, protocol-relative, `#anchor` and `?query` targets are left alone.
  if (/^(?:$|[a-z][a-z0-9+.-]*:|[#?/])/i.test(target)) {
    return target;
  }
  const suffixAt = target.search(/[#?]/);
  const rawPath = suffixAt === -1 ? target : target.slice(0, suffixAt);
  const suffix = suffixAt === -1 ? '' : target.slice(suffixAt);
  // A trailing slash (a directory written as `dir/`) is dropped, so the path matches the tracked directory `dir`.
  const resolved = path.posix
    .normalize(path.posix.join(path.posix.dirname(repoRelativePath), decodePath(rawPath, repoRelativePath)))
    .replace(/(.)\/$/, '$1');
  if (resolved === '..' || resolved.startsWith('../')) {
    throw new Error(`${repoRelativePath}: link "${target}" points outside the repository`);
  }
  if (!isImage && syncedPaths.has(resolved)) {
    return `${routeFor(resolved)}${suffix}`;
  }
  // GitHub URLs are not checked by the site's link validator, so a typo here would only surface as a 404.
  if (!exists(resolved)) {
    throw new Error(`${repoRelativePath}: link "${target}" resolves to "${resolved}", which does not exist in the repository; fix the path`);
  }
  if (isDirectory(resolved)) {
    if (isImage) {
      throw new Error(`${repoRelativePath}: image "${target}" resolves to "${resolved}", which is a directory, not an image file; fix the path`);
    }
    // GitHub shows a directory on its /tree/ page; the repository root is the tree of the default branch itself.
    return `${REPO_URL}/tree/main${resolved === '.' ? '' : `/${encodePath(resolved)}`}${suffix}`;
  }
  // Images must load inline, so they point at the raw file rather than GitHub's HTML blob page.
  return isImage ? `${RAW_URL}/${encodePath(resolved)}${suffix}` : `${REPO_URL}/blob/main/${encodePath(resolved)}${suffix}`;
}

// Raw destinations cannot hold whitespace or unbalanced parentheses, so such a URL is written as `<...>`.
// The URL is already decoded, so `&` is written as `&amp;`; otherwise a decoded `&copy;` would be decoded again.
const formatDestination = (url) => {
  const escaped = url.replace(/&/g, '&amp;');
  return /[\s()<>\\]/.test(url) ? `<${escaped.replace(/[\\<>]/g, '\\$&')}>` : escaped;
};
// The decoded title is re-escaped (`&` too, so no entity re-forms) because it is written away from its definition.
// Line endings become character references: a raw one could start a new block (a heading, say) mid-image.
const formatTitle = (title) =>
  title ? ` "${title.replace(/["\\&]/g, '\\$&').replace(/\n/g, '&#10;').replace(/\r/g, '&#13;')}"` : '';

// Records on each link, image and definition node the source span of its destination (`<` `>` included) and
// where its label ends. `afterExit` runs after the parser's own handlers, so it only adds data.
const recordSpans = {
  afterExit(token) {
    const node = this.stack.at(-1);
    if (token.type === 'resourceDestination' || token.type === 'definitionDestination') {
      node.data = { ...node.data, destination: [token.start.offset, token.end.offset] };
    } else if (token.type === 'label') {
      node.data = { ...node.data, labelEnd: token.end.offset };
    }
  },
};

const REWRITTEN_TYPES = new Set(['link', 'image', 'definition', 'linkReference', 'imageReference']);
const COLLECTED_TYPES = new Set([...REWRITTEN_TYPES, 'html']);

/** Every node the sync rewrites or checks in `node`'s subtree, in document order, leaving out the `skip` subtree. */
function collectNodes(node, skip, found = []) {
  if (node !== skip) {
    if (COLLECTED_TYPES.has(node.type)) {
      found.push(node);
    }
    for (const child of node.children ?? []) {
      collectNodes(child, skip, found);
    }
  }
  return found;
}

// hast property name -> HTML attribute name, for the URL-bearing attributes the check inspects. `href` covers
// inline SVG too, which parses `href` and `xlink:href` (as `xLinkHref`) in the SVG and HTML namespaces alike.
const HTML_URL_ATTRIBUTES = new Map([
  ['href', 'href'],
  ['src', 'src'],
  ['srcSet', 'srcset'],
  ['imageSrcSet', 'imagesrcset'],
  ['poster', 'poster'],
  ['data', 'data'],
  ['action', 'action'],
  ['formAction', 'formaction'],
  ['cite', 'cite'],
  ['background', 'background'],
  ['longDesc', 'longdesc'],
  ['xLinkHref', 'xlink:href'],
]);
const SRCSET_ATTRIBUTES = new Set(['srcset', 'imagesrcset']);
// `data` is a URL only on <object>; elsewhere it is an unknown attribute with no URL meaning.
const appliesTo = (attribute, tagName) => attribute !== 'data' || tagName === 'object';
// A URL with a scheme, a protocol-relative URL or a `#fragment` means the same on the site as on GitHub; HTTP(S)
// schemes need an explicit authority because `https:manual.md` resolves against the page URL in a browser.
const PORTABLE_URL = /^(?:[a-z][a-z0-9+.-]*:|\/\/|#)/i;
const isPortableUrl = (url) =>
  PORTABLE_URL.test(url) && (!/^https?:/i.test(url) || /^https?:\/\//i.test(url));

/** The URLs of an HTML `srcset`: each is a run of non-whitespace (trailing commas end it), then descriptors up to a comma. */
function srcsetUrls(srcset) {
  const urls = [];
  let rest = srcset.replace(/^[\s,]+/, '');
  while (rest !== '') {
    const candidate = rest.match(/^\S+/)[0];
    const url = candidate.replace(/,+$/, '');
    urls.push(url);
    rest = rest.slice(candidate.length);
    if (url === candidate) {
      rest = rest.replace(/^[^,]*/, '');
    }
    rest = rest.replace(/^[\s,]+/, '');
  }
  return urls;
}

/**
 * Raw HTML is copied verbatim and its URLs are not rewritten, so a relative URL attribute (`href`, `src`, `srcset`,
 * `poster` and the rest of HTML_URL_ATTRIBUTES) would 404 on the site. Fails closed on any URL that has no scheme
 * and is neither protocol-relative nor a `#fragment`.
 * The HTML is parsed (as a fragment, since mdast may split an element's opening and closing tags into separate
 * nodes), so only real element attributes are checked, with entities decoded; comments and text are ignored.
 */
function assertNoRelativeHtmlUrls(html, repoRelativePath) {
  const visit = (node) => {
    if (node.type === 'element') {
      for (const [property, attribute] of HTML_URL_ATTRIBUTES) {
        const raw = node.properties[property];
        if (typeof raw !== 'string' || !appliesTo(attribute, node.tagName)) {
          continue;
        }
        const value = raw.trim();
        const relative = (SRCSET_ATTRIBUTES.has(attribute) ? srcsetUrls(value) : [value]).find((url) => !isPortableUrl(url));
        if (relative !== undefined) {
          throw new Error(`${repoRelativePath}: raw HTML ${attribute}="${value}" uses the relative URL "${relative}", which the sync does not rewrite, so it would break on the site; use a Markdown link or image instead`);
        }
      }
    }
    // A <template>'s parsed children live in `content`, not `children`.
    for (const child of [...(node.children ?? []), ...(node.content ? [node.content] : [])]) {
      visit(child);
    }
  };
  visit(fromHtml(html, { fragment: true }));
}

/**
 * Edits that rewrite every relative destination, as `{ span: [start, end), replacement }` source offsets.
 * A definition used only by images resolves to the raw URL; one shared by an image and a link cannot serve
 * both, so it keeps the link destination and each of its image uses is rewritten inline with the raw URL.
 */
function linkEdits(text, nodes, context) {
  const definitions = new Map(); // identifier -> the definition that applies (CommonMark: the first one)
  const uses = new Map(); // identifier -> { image, link }
  for (const node of nodes) {
    if (node.type === 'definition' && !definitions.has(node.identifier)) {
      definitions.set(node.identifier, node);
    } else if (node.type === 'linkReference' || node.type === 'imageReference') {
      const use = uses.get(node.identifier) ?? { image: false, link: false };
      use[node.type === 'imageReference' ? 'image' : 'link'] = true;
      uses.set(node.identifier, use);
    }
  }

  const edits = [];
  // An untouched destination keeps its original spelling, including angle brackets.
  const replaceDestination = (node, isImage) => {
    const url = resolveTarget(node.url, context, isImage);
    if (url !== node.url) {
      edits.push({ span: node.data.destination, replacement: formatDestination(url) });
    }
  };
  for (const node of nodes) {
    const use = uses.get(node.identifier);
    if (node.type === 'link' || node.type === 'image') {
      replaceDestination(node, node.type === 'image');
    } else if (node.type === 'definition') {
      replaceDestination(node, use?.image === true && !use.link);
    } else if (node.type === 'imageReference' && use.link) {
      const definition = definitions.get(node.identifier);
      const raw = resolveTarget(definition.url, context, true);
      if (raw !== resolveTarget(definition.url, context, false)) {
        const { start, end } = node.position;
        const alt = text.slice(start.offset + 2, node.data.labelEnd - 1);
        edits.push({ span: [start.offset, end.offset], replacement: `![${alt}](${formatDestination(raw)}${formatTitle(definition.title)})` });
      }
    }
  }
  return edits;
}

/**
 * Turns one canonical markdown file into a Starlight page: the first H1 becomes the frontmatter title
 * (and is removed from the body), an editUrl points back at the source, and relative links are rewritten.
 * Only destinations are replaced, so the rest of the markdown is byte-identical.
 *
 * @param {string} source markdown text of the canonical file
 * @param {{ repoRelativePath: string, syncedPaths: ReadonlySet<string>, exists: (repoRelativePath: string) => boolean, isDirectory: (repoRelativePath: string) => boolean }} options
 *   `repoRelativePath` is the posix path from the repo root; `syncedPaths` holds the repo-relative paths of
 *   every file the sync publishes, so links between them can become site routes; `exists` reports whether a
 *   decoded posix repo-relative path (file or directory, no trailing slash) is tracked by git, and is asked about
 *   every other relative target; `isDirectory` reports whether such an existing path is a directory (`.` for the root).
 * @returns {string} the generated page
 * @throws {Error} naming the file if it already has frontmatter, has no top-level `# Title` heading, or links
 *   outside the repository or to a path that does not exist, or has an image of a directory
 */
export function transformMarkdown(source, options) {
  return transformWithTitle(source, options).page;
}

function transformWithTitle(source, { repoRelativePath, syncedPaths, exists, isDirectory }) {
  const text = source.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n');
  if (/^---[ \t]*\n/.test(text)) {
    throw new Error(`${repoRelativePath}: canonical docs must not have frontmatter (the sync generates it); remove it from the source file`);
  }

  const tree = fromMarkdown(text, { mdastExtensions: [recordSpans] });
  // The parser decides what is a heading, so a `# ` line inside code, HTML or a container never counts; an
  // indented heading (its `#` past column 1) does not count either.
  const h1 = tree.children.find(
    (node) => node.type === 'heading' && node.depth === 1 && node.position.start.column === 1 && /^# \S/.test(text.slice(node.position.start.offset)),
  );
  if (h1 === undefined) {
    throw new Error(`${repoRelativePath}: no H1 ("# Title") found; the sync takes the page title from it`);
  }
  const h1Start = h1.position.start.offset;
  const h1LineEnd = text.indexOf('\n', h1.position.end.offset);
  const h1End = h1LineEnd === -1 ? text.length : h1LineEnd + 1;
  const title = text.slice(h1Start, h1End).slice(2).trim();

  const nodes = collectNodes(tree, h1);
  for (const node of nodes.filter((n) => n.type === 'html')) {
    assertNoRelativeHtmlUrls(node.value, repoRelativePath);
  }
  const rewritable = nodes.filter((n) => REWRITTEN_TYPES.has(n.type));
  const edits = [{ span: [h1Start, h1End], replacement: '' }, ...linkEdits(text, rewritable, { repoRelativePath, syncedPaths, exists, isDirectory })];
  let body = text;
  for (const { span: [start, end], replacement } of edits.sort((a, b) => b.span[0] - a.span[0])) {
    body = body.slice(0, start) + replacement + body.slice(end);
  }

  const frontmatter = ['---', `title: ${JSON.stringify(title)}`, `editUrl: ${JSON.stringify(`${REPO_URL}/edit/main/${repoRelativePath}`)}`, '---'];
  return { title, page: `${frontmatter.join('\n')}\n\n${body.replace(/^\n+/, '')}` };
}

/**
 * Generates `adr/index.md`.
 * @param {{ repoRelativePath: string, title: string }[]} adrs every synced ADR
 */
export function buildAdrIndex(adrs) {
  const items = [...adrs]
    .sort((a, b) => a.repoRelativePath.localeCompare(b.repoRelativePath))
    .map(({ repoRelativePath, title }) => `- [${title.replace(/[[\]]/g, '\\$&')}](${routeFor(repoRelativePath)})`);
  return [
    '---',
    'title: "Architecture Decision Records"',
    'description: "Architecture decisions for Ignixa openEHR."',
    '---',
    '',
    'Architecture decisions are recorded as ADRs in the repository under `docs/adr`. This site renders them from there, so the repository is the single source of truth.',
    '',
    ...items,
    '',
  ].join('\n');
}

async function listMarkdown(directory) {
  const entries = await readdir(directory, { recursive: true, withFileTypes: true });
  return entries
    .filter((entry) => entry.isFile() && /\.md$/i.test(entry.name))
    .map((entry) => path.join(entry.parentPath, entry.name));
}

/** A missing or misplaced source root would otherwise publish a site with that whole section silently gone. */
async function assertSourceRoot(repoRoot, dir) {
  const root = `docs/${dir}`;
  let stats;
  try {
    stats = await stat(path.join(repoRoot, root));
  } catch (error) {
    if (error.code === 'ENOENT') {
      throw new Error(`source root ${root} is missing under ${repoRoot}; the sync publishes docs/adr and docs/guides and needs both`);
    }
    throw error;
  }
  if (!stats.isDirectory()) {
    throw new Error(`source root ${root} is not a directory under ${repoRoot}; the sync publishes docs/adr and docs/guides and needs both`);
  }
}

/**
 * Refuses to delete or write through a link. Walks `src/content/docs/<dir>` component by component under
 * the site root and throws if any existing component is a symlink, junction or other reparse point, then
 * confirms the generated directory really resolves inside the real content root.
 */
async function assertGeneratedDirIsNotLinked(siteRoot, dir) {
  const components = [...CONTENT_SUBPATH, dir];
  let current = siteRoot;
  for (const component of components) {
    current = path.join(current, component);
    let stats;
    try {
      stats = await lstat(current);
    } catch (error) {
      if (error.code === 'ENOENT') {
        return; // nothing exists from here down, so there is nothing to delete through
      }
      throw error;
    }
    if (stats.isSymbolicLink()) {
      throw new Error(`refusing to clear "${current}": it is a symbolic link, junction or reparse point, so deleting it could remove files outside the generated folder; remove the link and re-run`);
    }
  }
  const realContentRoot = await realpath(path.join(siteRoot, ...CONTENT_SUBPATH));
  const realGenerated = await realpath(current);
  if (path.relative(realContentRoot, realGenerated).split(path.sep)[0] !== dir) {
    throw new Error(`refusing to clear "${current}": it resolves to "${realGenerated}", outside "${realContentRoot}"`);
  }
}

/** Path (relative to `dist/`) of the page the build writes for a synced source, e.g. `adr/foo/index.html`. */
export function distPageFor(repoRelativePath) {
  return `${routeFor(repoRelativePath).slice(SITE_BASE.length)}index.html`;
}

/**
 * Every markdown file the sync publishes (docs/adr/** and docs/guides/**), sorted by repo-relative path.
 * @returns {Promise<{ repoRelativePath: string, file: string }[]>} posix repo-relative path plus absolute file path
 * @throws {Error} naming the source root if docs/adr or docs/guides is missing or not a directory
 */
export async function listSyncedSources(repoRoot) {
  for (const dir of SOURCE_DIRS) {
    await assertSourceRoot(repoRoot, dir);
  }
  const sources = [];
  for (const dir of SOURCE_DIRS) {
    for (const file of await listMarkdown(path.join(repoRoot, 'docs', dir))) {
      sources.push({ repoRelativePath: posixRelative(repoRoot, file), file });
    }
  }
  return sources.sort((a, b) => a.repoRelativePath.localeCompare(b.repoRelativePath));
}

const CANONICAL_SEGMENT = /^[a-z0-9][a-z0-9_-]*$/;

/**
 * Fails closed on source names the site cannot route predictably. Astro slugifies each path segment
 * (`my file.md` becomes `my-file`), and `routeFor` deliberately does not re-implement that, so only names
 * the slugger leaves alone are accepted. The `.md` extension is excluded from the filename check.
 */
function assertCanonicalSourceNames(sources) {
  for (const { repoRelativePath } of sources) {
    const segments = repoRelativePath.split('/').slice(2);
    const segment = segments.find((s, index) =>
      !CANONICAL_SEGMENT.test(index === segments.length - 1 ? s.replace(/\.md$/, '') : s),
    );
    if (segment !== undefined) {
      throw new Error(`${repoRelativePath}: path segment "${segment}" is not allowed; canonical names must use lower-case [a-z0-9_-] path segments and a .md extension (each name matching ${CANONICAL_SEGMENT}); rename it`);
    }
  }
}

/**
 * The repository paths git tracks, posix and relative to `repoRoot`: every tracked file, and every directory with a
 * tracked file under it (the root `.` included). Link targets are checked against these, not the file system, because
 * a path that exists only locally (build output, node_modules, an untracked settings file) has no GitHub URL.
 * @throws {Error} if git cannot run or `repoRoot` is not in a git work tree; there is deliberately no file-system fallback
 */
function listTrackedPaths(repoRoot) {
  let output;
  try {
    output = execFileSync('git', ['-C', repoRoot, 'ls-files', '-z'], {
      encoding: 'utf8',
      maxBuffer: 256 * 1024 * 1024,
      stdio: ['ignore', 'pipe', 'pipe'],
    });
  } catch (error) {
    const detail = error.code === 'ENOENT' ? 'git was not found on PATH' : error.stderr?.trim() || error.message;
    throw new Error(`cannot list the git-tracked files with "git -C ${repoRoot} ls-files" (${detail}); the sync checks link targets against tracked files, so it needs git and a git work tree`);
  }
  const files = new Set(output.split('\0').filter((file) => file !== ''));
  const directories = new Set();
  for (const file of files) {
    // Once a directory is known, so are all of its ancestors.
    for (let dir = path.posix.dirname(file); !directories.has(dir); dir = path.posix.dirname(dir)) {
      directories.add(dir);
      if (dir === '.') {
        break;
      }
    }
  }
  return { files, directories };
}

/**
 * Regenerates `<siteRoot>/src/content/docs/{adr,guides}` from `<repoRoot>/docs/{adr,guides}`.
 * Every source is transformed before anything is deleted, so a failing file leaves the previous output intact.
 * @returns the synced files with their title and site route, sorted by repo-relative path
 * @throws {Error} if a source root is missing, a source name is not canonical, git cannot list the tracked files, or a
 *   generated directory, or any directory above it inside the site, is a link
 */
export async function syncDocs({ repoRoot, siteRoot }) {
  const sources = await listSyncedSources(repoRoot);
  assertCanonicalSourceNames(sources);

  const GENERATED_ADR_INDEX = 'the generated ADR index page (adr/index.md)';
  const owners = new Map([[routeFor('docs/adr/index.md'), GENERATED_ADR_INDEX]]);
  for (const { repoRelativePath } of sources) {
    const route = routeFor(repoRelativePath);
    const other = owners.get(route);
    if (other !== undefined) {
      throw new Error(`${repoRelativePath} and ${other} map to the same route ${route}; rename or remove one of them`);
    }
    owners.set(route, repoRelativePath);
  }

  const syncedPaths = new Set(sources.map((s) => s.repoRelativePath));
  const tracked = listTrackedPaths(repoRoot);
  const exists = (repoRelativePath) => tracked.files.has(repoRelativePath) || tracked.directories.has(repoRelativePath);
  const isDirectory = (repoRelativePath) => tracked.directories.has(repoRelativePath);
  const outputs = [];
  const synced = [];
  for (const { repoRelativePath, file } of sources) {
    const { page, title } = transformWithTitle(await readFile(file, 'utf8'), { repoRelativePath, syncedPaths, exists, isDirectory });
    outputs.push({ relativeOutput: repoRelativePath.replace(/^docs\//, ''), page });
    synced.push({ repoRelativePath, title, route: routeFor(repoRelativePath) });
  }
  const adrs = synced.filter((s) => s.repoRelativePath.startsWith('docs/adr/'));
  outputs.push({ relativeOutput: 'adr/index.md', page: buildAdrIndex(adrs) });

  const contentRoot = path.join(siteRoot, ...CONTENT_SUBPATH);
  for (const dir of SOURCE_DIRS) {
    await assertGeneratedDirIsNotLinked(siteRoot, dir);
  }
  for (const dir of SOURCE_DIRS) {
    await rm(path.join(contentRoot, dir), { recursive: true, force: true });
  }
  for (const { relativeOutput, page } of outputs) {
    const target = path.join(contentRoot, relativeOutput);
    await mkdir(path.dirname(target), { recursive: true });
    await writeFile(target, page);
  }
  return synced;
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const siteRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
  const repoRoot = path.resolve(siteRoot, '..', '..');
  try {
    const synced = await syncDocs({ repoRoot, siteRoot });
    console.log(`sync-docs: wrote ${synced.length} page(s) plus the ADR index from docs/adr and docs/guides`);
  } catch (error) {
    console.error(`sync-docs: ${error.message}`);
    process.exit(1);
  }
}
