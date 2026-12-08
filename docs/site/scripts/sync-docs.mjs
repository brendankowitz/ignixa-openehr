// Mirrors docs/adr/** and docs/guides/** (the single source of truth) into the Starlight content
// collection as generated, gitignored pages. See ../README.md.
import { lstat, mkdir, readdir, readFile, realpath, rm, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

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

/** Offsets of inline code spans in a line, as [start, end) pairs. */
function codeSpanRanges(line) {
  return [...line.matchAll(/(`+)(.+?)(?<!`)\1(?!`)/g)].map((m) => [m.index, m.index + m[0].length]);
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

function resolveTarget(target, { repoRelativePath, syncedPaths }, isImage = false) {
  if (/^(?:[a-z][a-z0-9+.-]*:|#|\/)/i.test(target)) {
    return target;
  }
  const suffixAt = target.search(/[#?]/);
  const rawPath = suffixAt === -1 ? target : target.slice(0, suffixAt);
  const suffix = suffixAt === -1 ? '' : target.slice(suffixAt);
  const resolved = path.posix.normalize(path.posix.join(path.posix.dirname(repoRelativePath), decodePath(rawPath, repoRelativePath)));
  if (resolved === '..' || resolved.startsWith('../')) {
    throw new Error(`${repoRelativePath}: link "${target}" points outside the repository`);
  }
  if (isImage) {
    // Images must load inline, so they point at the raw file rather than GitHub's HTML blob page.
    return `${RAW_URL}/${encodePath(resolved)}${suffix}`;
  }
  return syncedPaths.has(resolved)
    ? `${routeFor(resolved)}${suffix}`
    : `${REPO_URL}/blob/main/${encodePath(resolved)}${suffix}`;
}

// A destination is `<...>` (may contain spaces) or a run without whitespace whose parentheses balance (two levels deep).
const DESTINATION = String.raw`<[^<>\n]*>|(?:[^()\s]|\((?:[^()\s]|\([^()\s]*\))*\))*`;
const INLINE_LINK = new RegExp(
  String.raw`(!?)\[((?:[^[\]]|\[[^\]]*\])*)\]\(\s*(${DESTINATION})((?:\s+(?:"[^"]*"|'[^']*'))?)\s*\)`,
  'g',
);
const REFERENCE_DEFINITION = /^(\s{0,3}\[([^\]]+)\]:\s*)(<[^>]*>|\S+)/;
// `![alt][ref]`, `![ref][]`, `![ref]` and the link equivalents; a bracket pair followed by `(` is an inline link.
const REFERENCE_USE = /(!?)\[((?:[^[\]]|\\.)*)\](?:\[([^[\]]*)\])?(?!\()/g;

const normalizeLabel = (label) => label.trim().replace(/\s+/g, ' ').toLowerCase();
const unwrapDestination = (destination) => destination.replace(/^<|>$/g, '');

/** Calls `visit(key, match, offset)` for every reference use on a line that is not in a code span or escaped. */
function forEachReferenceUse(line, references, visit) {
  const code = codeSpanRanges(line);
  for (const match of line.matchAll(REFERENCE_USE)) {
    const [, , text, label] = match;
    const key = normalizeLabel(label ? label : text);
    const escaped = match.index > 0 && line[match.index - 1] === '\\';
    if (!escaped && references.has(key) && !code.some(([start, end]) => match.index >= start && match.index < end)) {
      visit(key, match);
    }
  }
}

/**
 * Indexes the reference definitions of a document and how each is used. A definition used only by images
 * resolves to the raw URL; one shared by an image and a link cannot serve both, so it keeps the link
 * destination and its image uses are rewritten inline (`split`).
 */
function collectReferences(lines, context) {
  const references = new Map();
  for (const line of lines) {
    const definition = REFERENCE_DEFINITION.exec(line);
    if (definition && !references.has(normalizeLabel(definition[2]))) {
      const target = unwrapDestination(definition[3]);
      const title = /^\s+("[^"]*"|'[^']*')\s*$/.exec(line.slice(definition[0].length))?.[1] ?? '';
      references.set(normalizeLabel(definition[2]), {
        target,
        title,
        imageDestination: resolveTarget(target, context, true),
        linkDestination: resolveTarget(target, context, false),
        usedAsImage: false,
        usedAsLink: false,
      });
    }
  }
  for (const line of lines) {
    if (!REFERENCE_DEFINITION.test(line)) {
      forEachReferenceUse(line, references, (key, match) => {
        references.get(key)[match[1] ? 'usedAsImage' : 'usedAsLink'] = true;
      });
    }
  }
  for (const reference of references.values()) {
    reference.split = reference.usedAsImage && reference.usedAsLink && reference.imageDestination !== reference.linkDestination;
  }
  return references;
}

function rewriteLinks(line, context, references) {
  const code = codeSpanRanges(line);
  const inCode = (offset) => code.some(([start, end]) => offset >= start && offset < end);
  // An untouched destination keeps its original spelling, including angle brackets.
  const rewrite = (destination, isImage = false) => {
    const target = unwrapDestination(destination);
    const resolved = resolveTarget(target, context, isImage);
    return resolved === target ? destination : resolved;
  };

  const inline = line.replace(INLINE_LINK, (match, bang, text, destination, title, offset) =>
    inCode(offset) ? match : `${bang}[${text}](${rewrite(destination, bang === '!')}${title})`,
  );
  const definition = REFERENCE_DEFINITION.exec(inline);
  if (definition) {
    // Inline rewriting never moves a reference definition, which starts at column 0 outside any code span.
    const reference = references.get(normalizeLabel(definition[2]));
    const imageOnly = reference.usedAsImage && !reference.usedAsLink;
    return inline.replace(REFERENCE_DEFINITION, (_, head, __, destination) => `${head}${rewrite(destination, imageOnly)}`);
  }

  const uses = [];
  forEachReferenceUse(inline, references, (key, match) => {
    if (match[1] && references.get(key).split) {
      uses.push({ match, reference: references.get(key) });
    }
  });
  let rewritten = inline;
  for (const { match, reference } of uses.reverse()) {
    const title = reference.title === '' ? '' : ` ${reference.title}`;
    const image = `![${match[2]}](${reference.imageDestination}${title})`;
    rewritten = rewritten.slice(0, match.index) + image + rewritten.slice(match.index + match[0].length);
  }
  return rewritten;
}

/**
 * Turns one canonical markdown file into a Starlight page: the first H1 becomes the frontmatter title
 * (and is removed from the body), an editUrl points back at the source, and relative links are rewritten.
 *
 * @param {string} source markdown text of the canonical file
 * @param {{ repoRelativePath: string, syncedPaths: ReadonlySet<string> }} options
 *   `repoRelativePath` is the posix path from the repo root; `syncedPaths` holds the repo-relative paths of
 *   every file the sync publishes, so links between them can become site routes.
 * @returns {string} the generated page
 * @throws {Error} naming the file if it already has frontmatter or has no H1 outside a code fence
 */
export function transformMarkdown(source, options) {
  return transformWithTitle(source, options).page;
}

function transformWithTitle(source, { repoRelativePath, syncedPaths }) {
  const text = source.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n');
  if (/^---[ \t]*\n/.test(text)) {
    throw new Error(`${repoRelativePath}: canonical docs must not have frontmatter (the sync generates it); remove it from the source file`);
  }

  const context = { repoRelativePath, syncedPaths };
  const body = [];
  const rewritable = new Set(); // indexes into `body` of lines outside code fences
  let title;
  let fence = null;
  for (const line of text.split('\n')) {
    const fenceMatch = /^ {0,3}(`{3,}|~{3,})/.exec(line);
    if (fence) {
      if (fenceMatch && fenceMatch[1][0] === fence[0] && fenceMatch[1].length >= fence.length) {
        fence = null;
      }
      body.push(line);
    } else if (fenceMatch) {
      fence = fenceMatch[1];
      body.push(line);
    } else if (title === undefined && /^# \S/.test(line)) {
      title = line.slice(2).trim();
    } else {
      rewritable.add(body.length);
      body.push(line);
    }
  }
  if (title === undefined) {
    throw new Error(`${repoRelativePath}: no H1 ("# Title") found; the sync takes the page title from it`);
  }
  const references = collectReferences(body.filter((_, index) => rewritable.has(index)), context);
  const rewrittenBody = body.map((line, index) => (rewritable.has(index) ? rewriteLinks(line, context, references) : line));

  const frontmatter = ['---', `title: ${JSON.stringify(title)}`, `editUrl: ${JSON.stringify(`${REPO_URL}/edit/main/${repoRelativePath}`)}`, '---'];
  return { title, page: `${frontmatter.join('\n')}\n\n${rewrittenBody.join('\n').replace(/^\n+/, '')}` };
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
  let entries;
  try {
    entries = await readdir(directory, { recursive: true, withFileTypes: true });
  } catch (error) {
    if (error.code === 'ENOENT') {
      return [];
    }
    throw error;
  }
  return entries
    .filter((entry) => entry.isFile() && /\.md$/i.test(entry.name))
    .map((entry) => path.join(entry.parentPath, entry.name));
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
 */
export async function listSyncedSources(repoRoot) {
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
 * Regenerates `<siteRoot>/src/content/docs/{adr,guides}` from `<repoRoot>/docs/{adr,guides}`.
 * Every source is transformed before anything is deleted, so a failing file leaves the previous output intact.
 * @returns the synced files with their title and site route, sorted by repo-relative path
 * @throws {Error} if a source name is not canonical, or a generated directory, or any directory above it inside the site, is a link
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
  const outputs = [];
  const synced = [];
  for (const { repoRelativePath, file } of sources) {
    const { page, title } = transformWithTitle(await readFile(file, 'utf8'), { repoRelativePath, syncedPaths });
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
