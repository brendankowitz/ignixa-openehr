// Post-build assertion: the synced canonical docs, the project README pages and every sidebar page made it into dist/,
// the conformance page shows the committed report's totals and runner checks, and every link to a file of this
// repository on GitHub (blob, tree, edit and raw URLs) names a path git tracks, and no attribute (its CSS and decoded
// data: payloads included) or <style> CSS URL of any page, nor any URL or string of a stylesheet, has userinfo, and no
// page's shown text names an agent (F211).
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { fromHtml } from 'hast-util-from-html';
import { parse } from 'parse5';
import { sidebar } from '../sidebar.mjs';
import { parseConformanceReport } from '../src/lib/conformance.mjs';
import { primaryRunnerCheckTable } from './conformance-page.mjs';
import { preprocessCss } from './css-urls.mjs';
import { cssUserinfo, extractRepoLinks, findBadRepoLinks, findUserinfoUrls } from './github-links.mjs';
import { distPageFor, listSyncedSources, listTrackedPaths } from './sync-docs.mjs';

const SYNCED_PAGES = ['adr/adr-2612-ignixa-openehr-architecture', 'guides/fhir-connect-feature-matrix'];

const UNREADABLE = Symbol('unreadable');
const UNPARSABLE = 'the HTML parser failed on it (its message is not shown, as it can quote the page)';

/**
 * `read(html)`, or UNREADABLE when it throws. A library's message can quote its input and these messages go to the
 * public build log, so the caller reports UNPARSABLE instead, and the error is dropped rather than kept as a cause.
 */
const readPage = (read, html) => {
  try {
    return read(html);
  } catch {
    return UNREADABLE;
  }
};

/** The value of every text node in `html`, character references decoded as a browser does (an invalid one as U+FFFD). */
const pageTexts = (html) => {
  const texts = [];
  const visit = (node) => (node.type === 'text' ? texts.push(node.value) : node.children?.forEach(visit));
  visit(fromHtml(html));
  return texts;
};

const sidebarRoutes = (items) =>
  items.flatMap((item) => {
    if (item.slug !== undefined) return [item.slug];
    if (item.autogenerate) return [`${item.autogenerate.directory}`];
    return sidebarRoutes(item.items ?? []);
  });

const readIfPresent = async (file) => {
  try {
    return await readFile(file, 'utf8');
  } catch (error) {
    if (error.code === 'ENOENT') return undefined;
    throw error;
  }
};

/**
 * A path for a message, every control character (C0, DEL, C1) escaped as `\xNN`. Messages go to the build log and name
 * a page by the path from our own dist/ listing or a source by its tracked path, never by text read from a page.
 */
export const showPath = (file) => file.replace(/[\x00-\x1f\x7f-\x9f]/g, (c) => `\\x${c.charCodeAt(0).toString(16).padStart(2, '0')}`);

/** The 1-based line and column of `index` in `text`. */
const positionAt = (text, index) => {
  const lines = text.slice(0, index).split('\n');
  return `${lines.length}:${lines.at(-1).length + 1}`;
};

/**
 * The problems with a synced page whose build is present: it must contain, as text, the title its synced source's
 * frontmatter gives. The title is never printed: it is text from the page's source. Neither is a parser's message,
 * which can quote its input (JSON.parse quotes the text it fails on).
 * @param {string} page the page's path, for messages, e.g. `dist/adr/x/index.html`
 * @param {string} html the built page
 * @param {string} source the synced source (`src/content/docs/<route>.md`), with its generated frontmatter
 */
export function syncedPageTitleProblems(page, html, source) {
  const shown = showPath(page);
  const line = /^title: (.*)$/m.exec(source);
  let title;
  try {
    title = line === null ? undefined : JSON.parse(line[1]);
  } catch {
    title = undefined;
  }
  if (typeof title !== 'string') {
    return [`${shown}: its synced source has no title in its frontmatter, or one that is not a JSON string; run "npm run sync"`];
  }
  const texts = readPage(pageTexts, html);
  if (texts === UNREADABLE) {
    return [`${shown}: ${UNPARSABLE}`];
  }
  return texts.some((text) => text.includes(title)) ? [] : [`${shown}: does not contain the title its synced source gives in its frontmatter`];
}

/**
 * The problems with the built conformance page: it must show the report's totals and, in the primary run's table, its
 * runner checks once each and in order (the variant tables repeat the ids). A mismatch is reported by where the row or
 * table starts and a fixed reason, never by the numbers or text the page shows.
 * @param {string} page the page's path, for messages
 * @param {string} html the built page
 * @param {{ summary: Record<string, number>, runnerChecks: { id: string }[] }} report the summarized report
 */
export function conformancePageProblems(page, html, report) {
  const problems = [];
  const shown = showPath(page);
  const { total, passed, namedExceptions, skipped, failed } = report.summary;
  const expectedTotals = [total, passed, namedExceptions, skipped, failed].map(String);
  // The totals row is the one row headed "Total" whose cells are all numbers (the header rows hold labels).
  const totalsRow = /<tr><th>Total<\/th>((?:<th>\d+<\/th>)+)<\/tr>/.exec(html);
  if (totalsRow === null) {
    problems.push(`${shown}: has no totals row (a row headed "Total" whose cells are numbers)`);
  } else if ([...totalsRow[1].matchAll(/<th>(\d+)<\/th>/g)].map((cell) => cell[1]).join(',') !== expectedTotals.join(',')) {
    problems.push(`${shown}:${positionAt(html, totalsRow.index)}: the totals row does not match the summary of docs/conformance-report.json`);
  }
  const table = readPage(primaryRunnerCheckTable, html);
  if (table === UNREADABLE) {
    problems.push(`${shown}: ${UNPARSABLE}`);
  } else if (table === undefined) {
    problems.push(`${shown}: has no runner-check table directly after the "Runner checks" heading`);
  } else if (table.ids.join(',') !== report.runnerChecks.map((check) => check.id).join(',')) {
    const where = table.line === undefined ? '' : `:${table.line}:${table.column}`;
    problems.push(`${shown}${where}: the runner-check table does not list the runner checks of docs/conformance-report.json, once each and in order`);
  }
  return problems;
}

/**
 * The broken links to this repository's files on GitHub in one built page, and how many such links it has. The link
 * validator does not cover them, and the sync checks only the ones it writes, not hand-written pages, the edit links or
 * the conformance references; a file deleted or renamed elsewhere would 404.
 * @param {string} page the page's path, for messages
 * @param {string} html the built page
 * @param {{ files: Set<string>, directories: Set<string> }} tracked the tracked paths, from listTrackedPaths
 * @returns {{ problems: string[], count: number }}
 */
export function repoLinkProblems(page, html, tracked) {
  const links = readPage(extractRepoLinks, html);
  if (links === UNREADABLE) {
    return { problems: [`${showPath(page)}: ${UNPARSABLE}`], count: 0 };
  }
  const problems = findBadRepoLinks(links, tracked).map(({ kind, line, column, reason }) => {
    const where = line === undefined ? '' : `:${line}:${column}`;
    return `${showPath(page)}${where}: GitHub ${kind} link is broken: ${reason}`;
  });
  return { problems, count: links.length };
}

/**
 * The userinfo in one built page: in any attribute, failing closed (with the CSS and decoded data: payloads in it), and
 * in its `<style>` CSS url()s and strings (findUserinfoUrls). The sync checks Markdown destinations and raw HTML, but a
 * GFM literal autolink in prose is text to its parser and Astro renders it as a link, and a hand-written page is not
 * synced at all, so the final HTML is judged here. A problem is given by position, what holds the URL and a fixed
 * reason, never by the URL: it can hold credentials and the result goes to the public build log.
 * @param {string} page the page's path, for messages
 * @param {string} html the built page
 */
export function userinfoProblems(page, html) {
  const found = readPage(findUserinfoUrls, html);
  if (found === UNREADABLE) {
    return [`${showPath(page)}: ${UNPARSABLE}`];
  }
  return found.map(({ problem, line, column }) => `${showPath(page)}${line === undefined ? '' : `:${line}:${column}`}: ${problem}`);
}

// F211: the agents that worked on this repository, by name. Published pages describe the product, not who built it.
// Whole capitalised words only: `\b` keeps a name inside a word (`KiteProbe`, `Ternary`) and a plural (`Bisons`,
// `Kites`, ordinary words) out, and case keeps out the lowercase word (`kite`) and a legacy anchor id (`...-bison-...`).
const AGENT_NAME = /\b(?:Anvil|Auk|Bison|Cormorant|Falcon|Gannet|Heron|Ibis|Kite|Merlin|Petrel|Rook|Tern|Wren|Osprey|Plover|Shrike|Bunting|Curlew|Egret|Dunlin|Harrier|Godwit|Finch|Siskin|Linnet|Avocet)\b/g;
// A <script>'s or <style>'s text is code, not shown. A <template>'s content is in `content`, not `childNodes`.
const UNSHOWN_TEXT = new Set(['script', 'style']);

/**
 * Every text node of the parse5 tree `root` that the page shows, in document order: not a script's or style's, and not
 * in a template's content. Attributes and comments are not text nodes. Walked with a stack, so no depth fails it.
 */
function* shownTexts(root) {
  const pending = [root];
  while (pending.length > 0) {
    const node = pending.pop();
    if (node.nodeName === '#text') {
      yield node;
    } else if (!UNSHOWN_TEXT.has(node.tagName)) {
      const children = node.childNodes ?? [];
      for (let i = children.length - 1; i >= 0; i -= 1) {
        pending.push(children[i]);
      }
    }
  }
}

/**
 * Every agent name in the shown text of `html`, with where it starts: exactly when the text is written in the source as
 * it is shown, else where its text starts (a character reference or a CR LF before the name moves it), and nowhere for
 * text the parser placed without a source position. Parsed with scripting off, so `<noscript>` content, which a
 * browser without JavaScript shows, is read as elements: its text counts and its `<style>` does not.
 * @param {string} html
 * @returns {{ name: string, line: number | undefined, column: number | undefined }[]}
 */
function agentNames(html) {
  const found = [];
  for (const text of shownTexts(parse(html, { sourceCodeLocationInfo: true, scriptingEnabled: false }))) {
    const location = text.sourceCodeLocation ?? undefined;
    const exact = location !== undefined && html.slice(location.startOffset, location.endOffset) === text.value;
    // Matches rise in index, so the line and column advance from the one before: each line feed is found once.
    let lineStart = -1;
    let lineOffset = 0;
    let nextFeed = text.value.indexOf('\n');
    for (const { 0: name, index } of text.value.matchAll(AGENT_NAME)) {
      if (!exact) {
        found.push({ name, line: location?.startLine, column: location?.startCol });
        continue;
      }
      while (nextFeed !== -1 && nextFeed < index) {
        lineStart = nextFeed;
        lineOffset += 1;
        nextFeed = text.value.indexOf('\n', nextFeed + 1);
      }
      found.push({ name, line: location.startLine + lineOffset, column: lineStart === -1 ? location.startCol + index : index - lineStart });
    }
  }
  return found;
}

/**
 * The agent names (F211) in one built page's shown text (agentNames), one problem per name, by position and the name,
 * which is from the fixed list. Never the text around it: the result goes to the public build log.
 * @param {string} page the page's path, for messages
 * @param {string} html the built page
 */
export function agentNameProblems(page, html) {
  const found = readPage(agentNames, html);
  if (found === UNREADABLE) {
    return [`${showPath(page)}: ${UNPARSABLE}`];
  }
  return found.map(({ name, line, column }) => `${showPath(page)}${line === undefined ? '' : `:${line}:${column}`}: names agent ${name}`);
}

/**
 * The userinfo in one stylesheet of dist/: its url()s and strings are read as a `<style>` element's text is, and
 * judged the same way (cssUserinfo). One problem at most, where the first one with userinfo starts (its line:column in
 * the CSS as the tokenizer reads it, so CR LF and CR are one line break), with a fixed reason, never the URL.
 * @param {string} file the stylesheet's path, for messages, e.g. `dist/_astro/x.css`
 * @param {string} css the stylesheet's text, decoded (decodeStylesheet)
 */
export function stylesheetProblems(file, css) {
  const found = cssUserinfo(css);
  return found === undefined ? [] : [`${showPath(file)}:${positionAt(preprocessCss(css), found.offset)}: CSS URL or string has userinfo`];
}

/**
 * The text of a stylesheet's bytes, decoded as CSS Syntax decodes a stylesheet with no protocol encoding: a byte order
 * mark (UTF-8, UTF-16LE, UTF-16BE) wins; else an `@charset "<label>";` at byte 0, within its first 1024 bytes, names the
 * encoding, a label for UTF-16LE or UTF-16BE meaning UTF-8 (the rule is ASCII, so the bytes are not UTF-16); else UTF-8.
 * A label TextDecoder does not know falls back to UTF-8, as the spec has it: a browser reading the stylesheet from a
 * UTF-8 page does the same. What an encoding cannot decode becomes U+FFFD, as a browser replaces it.
 * @param {Uint8Array} bytes
 */
function decodeStylesheet(bytes) {
  return new TextDecoder(stylesheetEncoding(bytes)).decode(bytes);
}

function stylesheetEncoding(bytes) {
  if (bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf) return 'utf-8';
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return 'utf-16be';
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return 'utf-16le';
  const rule = /^@charset "([^";]*)";/.exec(Buffer.from(bytes.subarray(0, 1024)).toString('latin1'));
  if (rule === null) return 'utf-8';
  let encoding;
  try {
    ({ encoding } = new TextDecoder(rule[1]));
  } catch {
    return 'utf-8'; // an unknown label
  }
  return encoding === 'utf-16le' || encoding === 'utf-16be' ? 'utf-8' : encoding;
}

/**
 * The checks that run on every HTML page and stylesheet under `distDir`, in path order: a page's links to this
 * repository on GitHub (repoLinkProblems), its URLs with userinfo (userinfoProblems) and the agent names in its text
 * (agentNameProblems), and a stylesheet's userinfo
 * (stylesheetProblems), its bytes decoded by the CSS encoding rules (decodeStylesheet). A file is named `dist/<path>`,
 * `/`-separated, whatever `distDir` is called, as the build log shows it.
 * @param {string} distDir the build output folder
 * @param {{ tracked: { files: Set<string>, directories: Set<string> } }} options `tracked`, from listTrackedPaths
 * @returns {Promise<{ problems: string[], pageCount: number, stylesheetCount: number, repoLinkCount: number }>}
 */
// Appends each list's items one at a time: push(...list) passes each item as an argument, past the engine's limit for
// a large list (a RangeError).
function appendAll(target, ...lists) {
  for (const list of lists) {
    for (const item of list) {
      target.push(item);
    }
  }
}

export async function checkDist(distDir, { tracked }) {
  const files = (await readdir(distDir, { recursive: true }))
    .filter((file) => file.endsWith('.html') || file.endsWith('.css'))
    .map((file) => ({ file, shown: `dist/${file.split(path.sep).join('/')}` }))
    .sort((a, b) => (a.shown < b.shown ? -1 : a.shown > b.shown ? 1 : 0));
  const problems = [];
  let pageCount = 0;
  let stylesheetCount = 0;
  let repoLinkCount = 0;
  for (const { file, shown } of files) {
    const bytes = await readFile(path.join(distDir, file));
    if (file.endsWith('.css')) {
      stylesheetCount += 1;
      appendAll(problems, stylesheetProblems(shown, decodeStylesheet(bytes)));
      continue;
    }
    const text = bytes.toString('utf8');
    pageCount += 1;
    const { problems: broken, count } = repoLinkProblems(shown, text, tracked);
    repoLinkCount += count;
    appendAll(problems, broken, userinfoProblems(shown, text), agentNameProblems(shown, text));
  }
  return { problems, pageCount, stylesheetCount, repoLinkCount };
}

async function main() {
  const siteRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
  const repoRoot = path.resolve(siteRoot, '..', '..');
  const dist = path.join(siteRoot, 'dist');
  const syncedDocsRoot = path.join(siteRoot, 'src', 'content', 'docs');
  const problems = [];

  for (const route of new Set(sidebarRoutes(sidebar))) {
    if ((await readIfPresent(path.join(dist, route, 'index.html'))) === undefined) {
      problems.push(`missing page for sidebar entry ${showPath(route)}: dist/${showPath(route)}/index.html`);
    }
  }

  for (const { repoRelativePath, route } of await listSyncedSources(repoRoot)) {
    const page = distPageFor(route);
    if ((await readIfPresent(path.join(dist, page))) === undefined) {
      problems.push(`missing page for synced source ${showPath(repoRelativePath)}: dist/${showPath(page)}`);
    }
  }
  for (const index of ['adr/index.html', 'reference/index.html']) {
    if ((await readIfPresent(path.join(dist, index))) === undefined) {
      problems.push(`missing generated index: dist/${index}`);
    }
  }

  for (const route of SYNCED_PAGES) {
    const html = await readIfPresent(path.join(dist, route, 'index.html'));
    const source = await readIfPresent(path.join(syncedDocsRoot, `${route}.md`));
    if (html === undefined) {
      problems.push(`missing synced page dist/${route}/index.html`);
    } else if (source === undefined) {
      problems.push(`missing synced source src/content/docs/${route}.md; run "npm run sync"`);
    } else {
      appendAll(problems, syncedPageTitleProblems(`dist/${route}/index.html`, html, source));
    }
  }

  // The conformance page shows the totals and runner checks of docs/conformance-report.json, the page's single source.
  const report = parseConformanceReport(await readFile(path.join(repoRoot, 'docs', 'conformance-report.json'), 'utf8'), 'docs/conformance-report.json');
  const conformanceHtml = await readIfPresent(path.join(dist, 'conformance', 'index.html'));
  if (conformanceHtml === undefined) {
    problems.push('missing conformance page dist/conformance/index.html');
  } else {
    appendAll(problems, conformancePageProblems('dist/conformance/index.html', conformanceHtml, report));
  }

  const { problems: pageProblems, pageCount, stylesheetCount, repoLinkCount } = await checkDist(dist, { tracked: listTrackedPaths(repoRoot) });
  appendAll(problems, pageProblems);

  if (problems.length > 0) {
    console.error(`check-build: ${problems.length} problem(s):\n- ${problems.join('\n- ')}`);
    process.exit(1);
  }
  console.log(
    `check-build: ok (${SYNCED_PAGES.length} titled synced pages, a page for every synced doc and project README, the ADR and reference indexes, all sidebar entries present in dist/, the conformance page shows ${report.summary.passed} passed, ${report.summary.namedExceptions} named exceptions and runner checks ${report.runnerChecks.map((c) => c.id).join(', ')}, and ${repoLinkCount} GitHub repository links in ${pageCount} pages name tracked paths, and no attribute (its CSS and decoded data: payloads included) or <style> CSS URL or string in them, nor any CSS URL or string in the ${stylesheetCount} stylesheets, has userinfo, and no shown text in them names an agent)`,
  );
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  await main();
}
