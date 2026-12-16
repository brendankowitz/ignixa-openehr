// Finds the links in built pages that point at files in this repository on GitHub, and checks each against the paths
// git tracks. The site's link validator checks only internal links, so without this a renamed or deleted file would
// only surface as a 404 on GitHub.
import { fromHtml } from 'hast-util-from-html';
import { hasUserinfo } from '../src/lib/url-userinfo.mjs';
import { attributeUserinfo, parseRawDocument, rawElementsWithin } from './attribute-userinfo.mjs';
import { cssUrls } from './css-urls.mjs';
import { trimAsciiWhitespace } from './sync-docs.mjs';

const OWNER = 'brendankowitz';
const REPOSITORY = 'ignixa-openehr';
/** The branch, as GitHub accepts it in a URL: its short name, or its full ref name (its "Raw" button uses the latter). */
const BRANCH_SPELLINGS = [['main'], ['refs', 'heads', 'main']];
/** The github.com routes that show or serve a file or directory of a branch: /{owner}/{repo}/{route}/{branch}/{path}. */
const GITHUB_ROUTES = ['blob', 'tree', 'edit', 'raw'];
const URL_PROPERTIES = ['href', 'src'];
// Every Cc character: C0 controls, DEL and C1 controls, U+0085 (NEL) among them, which JS `\s` misses although Python
// counts it as whitespace. A browser's URL parser drops a tab or line feed in a URL and percent-encodes the others, so
// a link holding one is not the URL as written, whatever it resolves to.
const CONTROL_CHARACTER = /[\x00-\x1f\x7f-\x9f]/;

const HTML_PARSER_FAILED = 'the HTML parser failed on this page (its message is not shown, as it can quote the page)';

/** `parse()`; a parser failure becomes an error with a fixed message and no cause. */
function parsedPage(parse) {
  try {
    return parse();
  } catch {
    throw new Error(HTML_PARSER_FAILED);
  }
}

/** The repository path from the URL path segments after the branch, percent-escapes decoded; undefined if an escape is invalid. */
function repoPath(segments, kind) {
  const parts = kind === 'tree' && segments.at(-1) === '' ? segments.slice(0, -1) : segments;
  if (parts.length === 0 && kind === 'tree') {
    return '.';
  }
  try {
    return parts.map(decodeURIComponent).join('/');
  } catch {
    return undefined;
  }
}

/** The URL path segments after the branch in `segments`, which start with it; undefined if they name another ref. */
const afterBranch = (segments) => {
  const spelling = BRANCH_SPELLINGS.find((branch) => branch.every((segment, i) => segments[i] === segment));
  return spelling === undefined ? undefined : segments.slice(spelling.length);
};

/**
 * The link to this repository's main branch that an attribute value resolves to, as a browser reads it: entities are
 * already decoded by the HTML parser, surrounding ASCII whitespace is trimmed, a protocol-relative URL resolves against
 * https, and host, owner and repository compare case-insensitively (GitHub resolves them so). The branch, written `main`
 * or `refs/heads/main`, and the path are case-sensitive. Undefined for anything else, including relative links.
 */
function parseRepoLink(value) {
  const written = trimAsciiWhitespace(value);
  let url;
  try {
    url = new URL(written.startsWith('//') ? `https:${written}` : written);
  } catch {
    return undefined;
  }
  if ((url.protocol !== 'https:' && url.protocol !== 'http:') || url.port !== '') {
    return undefined;
  }
  const [, owner, repository, ...rest] = url.pathname.split('/');
  if (owner?.toLowerCase() !== OWNER || repository?.toLowerCase() !== REPOSITORY) {
    return undefined;
  }
  const host = url.hostname.toLowerCase();
  let kind;
  let segments;
  if (host === 'github.com' && GITHUB_ROUTES.includes(rest[0])) {
    kind = rest[0];
    segments = afterBranch(rest.slice(1));
  } else if (host === 'raw.githubusercontent.com') {
    kind = 'raw';
    segments = afterBranch(rest);
  }
  if (segments === undefined) {
    return undefined;
  }
  return { url: written, kind, path: repoPath(segments, kind) };
}

/** Calls `visit` on every node of `node`'s tree in document order; a <template>'s parsed children live in `content`, not `children`, and cloned into the page they are live. */
function walk(node, visit) {
  visit(node);
  for (const child of [...(node.children ?? []), ...(node.content ? [node.content] : [])]) {
    walk(child, visit);
  }
}

/**
 * Every distinct link to this repository's main branch in an `href` or `src` attribute of `html`, template content
 * included: GitHub blob, tree, edit and raw pages, and raw.githubusercontent.com files, with the branch written `main` or
 * `refs/heads/main`. URLs in text are not links and are ignored. Links are distinct by their attribute value exactly
 * as the parser gives it, not by the URL it normalizes to: the URL parser percent-encodes or drops a control character,
 * so a link holding one would otherwise be hidden by an earlier clean link to the same URL, and never checked.
 * @param {string} html a built page
 * @returns {{ url: string, kind: 'blob' | 'tree' | 'edit' | 'raw', path: string | undefined, line: number | undefined, column: number | undefined }[]}
 *   in document order; `url` is the attribute value as written (trimmed), `path` the repository path (`.` for the root),
 *   or undefined when the URL has an invalid percent-escape, and `line`:`column` where the element holding the first
 *   occurrence starts in `html` (both undefined when the parser supplied that element, so it has no source position)
 * @throws {Error} with a fixed message and no `cause` when the HTML parser fails: its own message can quote the page, and
 *   a caller that logs (check-build, via repoLinkProblems) must not print it, so the original error is dropped here
 */
export function extractRepoLinks(html) {
  const links = new Map();
  walk(parsedPage(() => fromHtml(html)), (node) => {
    for (const property of URL_PROPERTIES) {
      const value = node.properties?.[property];
      const link = typeof value === 'string' && !links.has(value) ? parseRepoLink(value) : undefined;
      if (link !== undefined) {
        // A parser-supplied element (an implied body) has no source position; the link is still checked.
        const start = node.position?.start;
        links.set(value, { ...link, line: start?.line, column: start?.column });
      }
    }
  });
  return [...links.values()];
}

/**
 * The first url or string of the CSS `css` (cssUrls) with userinfo (hasUserinfo), or undefined: how a `<style>`
 * element's text and a stylesheet in dist/ are judged. Every string counts, as image-set(), src() and @import load one.
 * @param {string} css
 */
export const cssUserinfo = (css) => cssUrls(css).find(({ value }) => hasUserinfo(value));

/** Whether the parse5 element `element`'s `class` attribute holds the token `token` (split on ASCII whitespace). */
const hasClass = (element, token) =>
  element.attrs?.some(({ name, value }) => name === 'class' && value.split(/[\t\n\f\r ]+/).includes(token)) ?? false;

/**
 * Where an element sits relative to Expressive Code's copy button, as Starlight's build writes it: a `<button>` in a
 * `<div class="copy">`, inside an element of class `expressive-code` (`<div class="expressive-code"><figure>...
 * <div class="copy"><button data-code="...">`). Only that button's `data-code` holds a code block's lines joined by DEL.
 * Carried down the tree walk (rawElementsWithin): `inExpressiveCode` is whether an ancestor has class `expressive-code`,
 * `inCopy` whether the parent is a `<div class="copy">` with such an ancestor of its own.
 * @typedef {{ inExpressiveCode: boolean, inCopy: boolean }} CodeContext
 */
const OUTSIDE_CODE = { inExpressiveCode: false, inCopy: false };

/** @type {(node: import('parse5').DefaultTreeAdapterMap['parentNode'], context: CodeContext) => CodeContext} */
const childCodeContext = (node, { inExpressiveCode }) => ({
  inExpressiveCode: inExpressiveCode || hasClass(node, 'expressive-code'),
  inCopy: inExpressiveCode && node.tagName === 'div' && hasClass(node, 'copy'),
});

/** Whether the parse5 element `element`, in `context`, is Expressive Code's copy button with a `data-code`. */
const isExpressiveCodeCopyButton = (element, { inCopy }) =>
  inCopy && element.tagName === 'button' && element.attrs.some(({ name }) => name === 'data-code');

/**
 * Every attribute of `html` that holds userinfo, and every `<style>` element whose CSS does, template content included.
 * The page is read as the HTML parser gives it (rawElementsWithin): every attribute as written, entities decoded, not as hast
 * coerces it into properties. Each attribute value is scanned as text by attributeUserinfo, failing closed: userinfo anywhere in it (`srcdoc`, an
 * SVG `fill="url(...)"`, `manifest`, a meta refresh `content` or a `title` all count), in a CSS url or string in it,
 * or in a data: payload in either, decoded. That holds every URL the sync checks in an attribute (HTML_URL_ATTRIBUTES,
 * a meta refresh URL, a `style` attribute's CSS), so they need no pass of their own here. A `<style>` element's text is
 * read as CSS (cssUrls), each url() and string judged by hasUserinfo, as the sync judges it (a string is judged too, as
 * image-set(), src() and @import load one; prose such as `"Segoe UI"` has no userinfo, so it passes). So a URL that
 * reached the page by another road (a GFM autolink in prose, a hand-written page) is judged too.
 * Reported by what holds it and element position only, never by the URL, which can hold credentials.
 * @param {string} html a built page
 * @returns {{ problem: string, line: number | undefined, column: number | undefined }[]}
 *   in document order, one per attribute, or per `<style>` element however many of its URLs have userinfo; `problem`
 *   is `<attribute> attribute <reason>` (attributeUserinfo) or `style URL has userinfo`; `line`:`column` where the
 *   element starts (both undefined when the parser supplied it, so it has no source position)
 * @throws {Error} with a fixed message and no `cause` when the HTML parser fails, as extractRepoLinks does
 */
export function findUserinfoUrls(html) {
  const found = [];
  for (const [element, context] of rawElementsWithin(parsedPage(() => parseRawDocument(html)), OUTSIDE_CODE, childCodeContext)) {
    const start = element.sourceCodeLocation ?? undefined;
    const report = (problem) => found.push({ problem, line: start?.startLine, column: start?.startCol });
    for (const { attribute, reason } of attributeUserinfo(element, { codeLines: isExpressiveCodeCopyButton(element, context) })) {
      report(`${attribute} attribute ${reason}`);
    }
    if (element.tagName === 'style') {
      const css = element.childNodes.map((child) => (child.nodeName === '#text' ? child.value : '')).join('');
      if (cssUserinfo(css) !== undefined) {
        report('style URL has userinfo');
      }
    }
  }
  return found;
}

/**
 * The links whose target is not on GitHub: a link holding a control character is refused whatever it resolves to;
 * otherwise a blob, raw or edit link must name a git-tracked file, and a tree link a directory with tracked files under
 * it. Matching is exact, case included, as on GitHub. A bad link is given only by its
 * position, its kind and a fixed reason, never by anything derived from its URL, not even its repository path: the
 * result is printed to the public build log, and any part of a URL (path, query or fragment) can hold a token.
 * @param {ReturnType<typeof extractRepoLinks>} links
 * @param {{ files: Set<string>, directories: Set<string> }} tracked the tracked paths, from listTrackedPaths
 * @returns {{ kind: 'blob' | 'tree' | 'edit' | 'raw', line: number | undefined, column: number | undefined, reason: string }[]}
 */
export function findBadRepoLinks(links, tracked) {
  return links.flatMap(({ url, kind, path, line, column }) => {
    const bad = (reason) => [{ kind, line, column, reason }];
    if (CONTROL_CHARACTER.test(url)) {
      return bad('its URL has a control character (such as U+0085 NEL), which a browser drops or percent-encodes');
    }
    if (path === undefined) {
      return bad('its path has an invalid percent-escape');
    }
    if (kind === 'tree') {
      return tracked.directories.has(path) ? [] : bad('not a directory with git-tracked files');
    }
    return tracked.files.has(path) ? [] : bad('not a git-tracked file');
  });
}
