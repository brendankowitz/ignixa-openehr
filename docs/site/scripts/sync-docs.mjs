// Mirrors docs/adr/** and docs/guides/**, the roadmap page in ROADMAP_PAGES and the project READMEs in REFERENCE_READMES
// (the single sources of truth), into the Starlight content collection as generated, gitignored pages. See ../README.md.
import { execFileSync } from 'node:child_process';
import { lstat, mkdir, readFile, realpath, rm, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { fromHtml } from 'hast-util-from-html';
import { fromMarkdown } from 'mdast-util-from-markdown';
import { gfmStrikethroughFromMarkdown } from 'mdast-util-gfm-strikethrough';
import { gfmStrikethrough } from 'micromark-extension-gfm-strikethrough';
import { hasUserinfo } from '../src/lib/url-userinfo.mjs';
import { attributeUserinfo, parseRawDocument, parseRawFragment, rawElements } from './attribute-userinfo.mjs';
import { cssUrls } from './css-urls.mjs';

const REPO_URL = 'https://github.com/brendankowitz/ignixa-openehr';
const RAW_URL = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';
const SITE_BASE = '/ignixa-openehr/';
const SOURCE_DIRS = ['adr', 'guides'];
const REFERENCE_DIR = 'reference';
const ROADMAP_DIR = 'roadmap';
// Every folder under the content root that the sync owns: it clears and rewrites them on each run.
const GENERATED_DIRS = [...SOURCE_DIRS, REFERENCE_DIR, ROADMAP_DIR];
const CONTENT_SUBPATH = ['src', 'content', 'docs'];

/**
 * The roadmap pages published under `roadmap/`. They are listed, not found by walking docs/roadmap: a source name
 * such as `v0.1-follow-ups.md` has a dot, which Astro's slugger drops from the route, so its route is named here.
 * Each source is the single source of its page; `route` must be `roadmap/<name>`.
 */
export const ROADMAP_PAGES = Object.freeze([Object.freeze({ source: 'docs/roadmap/v0.1-follow-ups.md', route: `${ROADMAP_DIR}/v0-1-follow-ups` })]);

/**
 * The project READMEs published as reference pages, in the order the reference index lists them. Each README is the
 * single source of its page; `route` is the page's fixed path under the site base and must be `reference/<name>`.
 */
export const REFERENCE_READMES = Object.freeze(
  [
    { source: 'src/Core/Ignixa.OpenEhr.Rm/README.md', route: 'reference/rm' },
    { source: 'src/Core/Ignixa.OpenEhr.Serialization/README.md', route: 'reference/serialization' },
    { source: 'src/Core/Ignixa.OpenEhr.Templates/README.md', route: 'reference/templates' },
    { source: 'src/Core/Ignixa.OpenEhr.Paths/README.md', route: 'reference/paths' },
    { source: 'src/Core/Ignixa.OpenEhr.Aql/README.md', route: 'reference/aql' },
    { source: 'src/Core/Ignixa.OpenEhr.Client/README.md', route: 'reference/client' },
    { source: 'src/Core/Ignixa.OpenEhr.Fhir.DataTypes/README.md', route: 'reference/fhir-data-types' },
    { source: 'src/Application/Ignixa.OpenEhr.Api/README.md', route: 'reference/api' },
    { source: 'src/Application/Ignixa.OpenEhr.Application/README.md', route: 'reference/application' },
    { source: 'src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/README.md', route: 'reference/sqlserver' },
    { source: 'deploy/README.md', route: 'reference/deploy' },
  ].map((reference) => Object.freeze(reference)),
);

/** Site route of a generated page, from its path under the content root, e.g. `adr/Foo.md` -> `/ignixa-openehr/adr/foo/`. */
function routeForOutput(output) {
  const slug = output.replace(/\.md$/i, '').toLowerCase().replace(/(^|\/)index$/, '');
  return slug === '' ? SITE_BASE : `${SITE_BASE}${slug}/`;
}

/** Site route for a synced docs source, e.g. `docs/adr/Foo.md` -> `/ignixa-openehr/adr/foo/`. */
export function routeFor(repoRelativePath) {
  return routeForOutput(repoRelativePath.replace(/^docs\//, ''));
}

const decodePath = (rawPath, fail) => {
  try {
    return rawPath.split('/').map(decodeURIComponent).join('/');
  } catch {
    throw fail('has an invalid percent-escape in its path');
  }
};

/**
 * `parse()`, any exception it throws replaced by one saying `${where}: ${reason}`. A library's message can quote its
 * input (JSON.parse does; a URL error carries it as `input`) and goes to the public build log, so the original error is
 * dropped, not kept as a `cause`, which Node prints with an uncaught error.
 */
const parsedOrFail = (where, reason, parse) => {
  try {
    return parse();
  } catch {
    throw new Error(`${where}: ${reason}`);
  }
};
const MARKDOWN_PARSER_FAILED = 'the Markdown parser failed on it (its message is not shown, as it can quote the source)';
const HTML_PARSER_FAILED = 'the HTML parser failed on this raw HTML (its message is not shown, as it can quote the source)';
const parseHtmlFragment = (html, where, options = {}) => parsedOrFail(where, HTML_PARSER_FAILED, () => fromHtml(html, { ...options, fragment: true }));

// Each segment is encoded exactly once (the path was decoded first); parentheses are encoded too so the
// emitted destination never needs balancing.
const encodePath = (resolved) =>
  resolved
    .split('/')
    .map((segment) => encodeURIComponent(segment).replace(/[()]/g, (c) => `%${c.charCodeAt(0).toString(16).toUpperCase()}`))
    .join('/');

/**
 * The destination of a link, image or definition `node`, rewritten for the site.
 * A failure names only the file, the node's line:column and kind (`link`, `image` or `definition`) and a fixed reason.
 * Nothing derived from the destination is printed, not even the repository path it resolves to: any part of it (path,
 * query or fragment) can hold a token and would be written to the public build log. The position finds the link.
 */
function resolveTarget(node, { repoRelativePath, routes, exists, isDirectory }, isImage = false) {
  const target = node.url;
  const { line, column } = node.position.start;
  const fail = (reason) => new Error(`${repoRelativePath}:${line}:${column}: ${node.type} target ${reason}`);
  // Empty (`[a]()`, the current page), absolute, protocol-relative, `#anchor` and `?query` targets are left alone, once
  // an external http(s) URL passes externalUrlProblem. So is any destination a browser reads as a URL with userinfo,
  // whatever it looks like: `\\user@host/x` is scheme-relative, not a repository path.
  if (/^(?:$|[a-z][a-z0-9+.-]*:|[#?/])/i.test(target) || hasUserinfo(target)) {
    const problem = externalUrlProblem(target);
    if (problem !== undefined) {
      throw fail(`is ${problem}`);
    }
    return target;
  }
  const suffixAt = target.search(/[#?]/);
  const rawPath = suffixAt === -1 ? target : target.slice(0, suffixAt);
  const suffix = suffixAt === -1 ? '' : target.slice(suffixAt);
  // A trailing slash (`dir/`) says the target is a directory: it is dropped so the path matches the tracked directory
  // `dir`, but a file or synced page written as `file/` is rejected, because GitHub and the site 404 on it.
  const normalised = path.posix.normalize(path.posix.join(path.posix.dirname(repoRelativePath), decodePath(rawPath, fail)));
  const directoryIntent = normalised.endsWith('/');
  const resolved = directoryIntent ? normalised.slice(0, -1) : normalised;
  if (resolved === '..' || resolved.startsWith('../')) {
    throw fail('points outside the repository');
  }
  const route = isImage ? undefined : routes.get(resolved);
  if (directoryIntent && (route !== undefined || (exists(resolved) && !isDirectory(resolved)))) {
    throw fail('ends with a trailing slash, but it is a file, not a directory; remove the trailing slash');
  }
  if (route !== undefined) {
    return `${route}${suffix}`;
  }
  // GitHub URLs are not checked by the site's link validator, so a typo here would only surface as a 404.
  if (!exists(resolved)) {
    throw fail('does not exist in the repository (git does not track it); fix the path');
  }
  let encodedPath;
  try {
    encodedPath = encodePath(resolved);
  } catch {
    // encodeURIComponent throws on a lone surrogate; git cannot track one, but a caller may still ask.
    throw fail('has a lone surrogate in its path, which cannot be percent-encoded; fix the path');
  }
  if (isDirectory(resolved)) {
    if (isImage) {
      throw fail('is a directory, not an image file; fix the path');
    }
    // GitHub shows a directory on its /tree/ page; the repository root is the tree of the default branch itself.
    return `${REPO_URL}/tree/main${resolved === '.' ? '' : `/${encodedPath}`}${suffix}`;
  }
  // Images must load inline, so they point at the raw file rather than GitHub's HTML blob page.
  return isImage ? `${RAW_URL}/${encodedPath}${suffix}` : `${REPO_URL}/blob/main/${encodedPath}${suffix}`;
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

/** Every node the sync rewrites or checks in `node`'s subtree, in document order, leaving out the `skip` subtree if given. */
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

// Whether an inline HTML node is a `<br>` tag in any case, slash or attributes (`<br>`, `<BR/>`, `<br title=">">`), not
// `<bra>`: an HTML parser reads the tag, so a `>` inside a quoted attribute value does not end it.
const isLineBreak = (html, where) => parseHtmlFragment(html, where).children.some((n) => n.type === 'element' && n.tagName === 'br');

/** `repoRelativePath:line:column` of `node`, for messages. */
const locate = (repoRelativePath, node) => `${repoRelativePath}:${node.position.start.line}:${node.position.start.column}`;

/**
 * The plain text of a heading: its text and inline-code values in order (as mdast-util-to-string does, but with no
 * raw HTML and no image alt text), each `<br>` read as a space since it renders as a break, with each run of ASCII
 * whitespace collapsed to one space and the ends trimmed.
 */
function plainText(node, repoRelativePath) {
  const parts = [];
  const visit = (n) => {
    if (n.type === 'text' || n.type === 'inlineCode') {
      parts.push(n.value);
    } else if (n.type === 'html' && isLineBreak(n.value, locate(repoRelativePath, n))) {
      parts.push(' ');
    }
    n.children?.forEach(visit);
  };
  visit(node);
  return parts.join('').replace(/[\t\n\f\r ]+/g, ' ').trim();
}

const hasDelete = (node) => node.type === 'delete' || (node.children ?? []).some(hasDelete);

/**
 * Whether GFM strikes through any of the top-level heading that starts at `offset` in `text`. The whole document is
 * parsed with the GFM strikethrough extension, as the heading's reference links depend on definitions elsewhere; it
 * is used for this check only, since strikethrough changes no block structure. `singleTilde` is on (the extension's
 * default, written out) because the site renderer strikes through `~text~` too, as GitHub does.
 */
function strikesThrough(text, offset, repoRelativePath) {
  const gfm = parsedOrFail(repoRelativePath, MARKDOWN_PARSER_FAILED, () =>
    fromMarkdown(text, {
      extensions: [gfmStrikethrough({ singleTilde: true })],
      mdastExtensions: [gfmStrikethroughFromMarkdown()],
    }),
  );
  return hasDelete(gfm.children.find((node) => node.position.start.offset === offset));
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
  ['ping', 'ping'],
  ['xLinkHref', 'xlink:href'],
]);
const SRCSET_ATTRIBUTES = new Set(['srcset', 'imagesrcset']);
// `ping` is a list of URLs separated by ASCII whitespace.
const SPACE_SEPARATED_ATTRIBUTES = new Set(['ping']);
// `data` is a URL only on <object>; elsewhere it is an unknown attribute with no URL meaning.
const appliesTo = (attribute, tagName) => attribute !== 'data' || tagName === 'object';
// A URL with a scheme, a protocol-relative URL or a `#fragment` means the same on the site as on GitHub; HTTP(S)
// schemes need a non-empty authority because `https:manual.md` resolves against the page URL in a browser, and
// `https:///x` or `https://\x` (a browser reads `\` as `/` there) names no host as written. The prefix test catches those
// cheaply; `new URL` then rejects what still names no host (`https://@/x`, `https://:443/x`). A protocol-relative URL is
// checked as the https URL it becomes on both sites, so `///x` and `//user@host/` fail too. A `ping` URL that is only a fragment is
// not portable: it pings the page's own path, which differs between GitHub and the site (urlProblem applies all of
// this). It keeps links from breaking on the site; it is not a security filter, so any other scheme (`javascript:`, `file:`, `C:`) passes.
const PORTABLE_URL = /^(?:[a-z][a-z0-9+.-]*:|\/\/|#)/i;
const hasHost = (url) => {
  try {
    return new URL(url).hostname !== '';
  } catch {
    return false;
  }
};
// An http(s) URL with userinfo, even empty (hasUserinfo, shared with the Conformance page, reads the authority as a
// browser does, after any run of `/` and `\`). Repository docs have no reason to embed credentials, and such a URL is
// phishing-shaped (`https://a&nbsp;b@example.org/x` parses, the space percent-encoded), so it is refused although it is portable.
// Every Cc character: C0 controls, DEL and C1 controls, U+0085 (NEL) among them, which JS `\s` and trim() miss although
// Python counts it as whitespace. A browser's URL parser drops a tab or line feed inside a URL and percent-encodes the
// others, so an http(s) URL holding one is not the URL as written, and the checks here would judge another string.
const CONTROL_CHARACTER = /[\x00-\x1f\x7f-\x9f]/;
const CONTROL_IN_URL =
  'an `http:`, `https:` or protocol-relative (`//`) URL with a control character (such as U+0085 NEL), which a browser drops or percent-encodes, so the link is not the URL as written; remove it';
const USERINFO_IN_URL = 'a URL with userinfo (`@` before the host); docs must not embed credentials, so remove the userinfo';
// A protocol-relative URL takes the page's scheme, https on GitHub and on the site, so it is checked as one.
const asAbsolute = (url) => (url.startsWith('//') ? `https:${url}` : url);

/**
 * Why an external Markdown destination (one with a scheme, or one starting with `/`) is refused, as the rest of a
 * sentence (`... target is <reason>`), or undefined if it passes: an http(s) or protocol-relative URL with a control
 * character, or a URL a browser reads as http(s) with userinfo (hasUserinfo: `https:///user@host/` and the
 * scheme-relative `/\user@host/` included), as in raw HTML (urlProblem). Other schemes are not judged; the reason never
 * quotes the URL.
 */
function externalUrlProblem(url) {
  if (/^https?:/i.test(asAbsolute(url)) && CONTROL_CHARACTER.test(url)) {
    return CONTROL_IN_URL;
  }
  if (hasUserinfo(url)) {
    return USERINFO_IN_URL;
  }
  return undefined;
}

/**
 * Why a URL from a raw HTML `attribute` is refused, as the rest of a sentence (`... attribute has <reason>`), or
 * undefined if it passes. `url` is already trimmed of, or split on, ASCII whitespace, so a leading `\s` is a Unicode
 * space a browser keeps. The reason never quotes the URL: it can hold credentials or tokens, and goes to the build log.
 */
function urlProblem(url, attribute) {
  if (/^\s/.test(url)) {
    return 'a URL that starts with a Unicode space (such as `&nbsp;`), which a browser keeps, so the URL resolves against the page and would break on the site; remove the space';
  }
  if (!PORTABLE_URL.test(url)) {
    return 'a relative URL, which the sync does not rewrite, so it would break on the site; use a Markdown link or image instead';
  }
  // A protocol-relative URL takes the page's scheme, https on GitHub and on the site, so its authority is checked as one.
  const absolute = asAbsolute(url);
  if (/^https?:/i.test(absolute) && CONTROL_CHARACTER.test(absolute)) {
    return CONTROL_IN_URL;
  }
  if (/^https?:/i.test(absolute) && !(/^https?:\/\/[^/?#\\\s]/i.test(absolute) && hasHost(absolute))) {
    return 'an `http:`, `https:` or protocol-relative (`//`) URL with no host after the `//`, which does not name the same place on the site as on GitHub; write the full URL';
  }
  if (attribute === 'ping' && url.startsWith('#')) {
    return "a fragment-only URL, which pings the page's own path, which differs between GitHub and the site; write the full URL";
  }
  if (hasUserinfo(url)) {
    return USERINFO_IN_URL;
  }
  return undefined;
}

/**
 * Why a CSS string that is not known to be a URL (cssUrls kind `string`: not a url(), image-set(), -webkit-image-set()
 * or src() argument, nor an @import's) is refused, as urlProblem's reason, or undefined. It is likely prose
 * (`content: "→"`, `font-family: "Segoe UI"`), so it never fails as a relative URL: only one that reads as an `http:`,
 * `https:` or protocol-relative URL gets the control-character, no-host and userinfo rules, and any other only the
 * userinfo rule (hasUserinfo, `/\user@host/`).
 */
function cssStringProblem(value) {
  const url = trimAsciiWhitespace(value);
  if (/^https?:/i.test(asAbsolute(url))) {
    return urlProblem(url, 'style URL');
  }
  return hasUserinfo(url) ? USERINFO_IN_URL : undefined;
}

// HTML's "ASCII whitespace": a browser trims and splits URL attributes on these only. JavaScript's `\s` and `trim()`
// also take Unicode spaces such as U+00A0, which a browser keeps, turning `&nbsp;https://...` into a relative URL.
const ASCII_WHITESPACE = /[\t\n\f\r ]/;
// Trimmed by index: a trailing-run regex retries at each position of an interior run, which is quadratic in its length.
/** `value` without the HTML "ASCII whitespace" a browser strips from both ends of a URL attribute. */
export const trimAsciiWhitespace = (value) => {
  let start = 0;
  let end = value.length;
  while (start < end && ASCII_WHITESPACE.test(value[start])) start += 1;
  while (end > start && ASCII_WHITESPACE.test(value[end - 1])) end -= 1;
  return value.slice(start, end);
};

/** The URLs of an HTML `srcset`: each is a run of non-ASCII-whitespace (trailing commas end it), then descriptors up to a comma. */
export function srcsetUrls(srcset) {
  const urls = [];
  let rest = srcset.replace(/^[\t\n\f\r ,]+/, '');
  while (rest !== '') {
    const candidate = rest.match(/^[^\t\n\f\r ]+/)[0];
    let urlEnd = candidate.length; // by index: a trailing-run regex retries at each position of an interior comma run
    while (urlEnd > 0 && candidate[urlEnd - 1] === ',') urlEnd -= 1;
    const url = candidate.slice(0, urlEnd);
    urls.push(url);
    rest = rest.slice(candidate.length);
    if (url === candidate) {
      rest = rest.replace(/^[^,]*/, '');
    }
    rest = rest.replace(/^[\t\n\f\r ,]+/, '');
  }
  return urls;
}

const ASCII_DIGIT = /[0-9]/;

/**
 * The URL of a `<meta http-equiv="refresh">` `content`, read by the HTML standard's "shared declarative refresh
 * steps": a time (digits and dots), then `;`, `,` or ASCII whitespace, then the URL with or without `url=` (any case,
 * whitespace around `=`), cut at the matching quote if it opens with one. Undefined when the content has no URL (a
 * refresh of the page itself) or is not a refresh a browser runs (`x; url=a`, `5x; url=a`); `''` for an empty `url=`.
 * The URL is as written: the caller trims or judges it.
 * @param {string} content
 */
export function refreshUrl(content) {
  let at = 0;
  const skipWhitespace = () => {
    while (at < content.length && ASCII_WHITESPACE.test(content[at])) at += 1;
  };
  skipWhitespace();
  const timeStart = at;
  while (at < content.length && ASCII_DIGIT.test(content[at])) at += 1;
  if (at === timeStart && content[at] !== '.') {
    return undefined;
  }
  while (at < content.length && /[0-9.]/.test(content[at])) at += 1;
  if (at < content.length) {
    if (!/[;,\t\n\f\r ]/.test(content[at])) {
      return undefined;
    }
    skipWhitespace();
    if (content[at] === ';' || content[at] === ',') at += 1;
    skipWhitespace();
  }
  if (at >= content.length) {
    return undefined;
  }
  // A whole `url =` keyword is skipped; without one, the value is the rest as written. After letters of `url` that are
  // not a whole keyword (`u'x'`) the spec jumps to "Parse", keeping any quote; the quote check below agrees without a
  // branch of its own, as such a value starts with a letter, not a quote.
  const rest = content.slice(at);
  const keyword = /^url[\t\n\f\r ]*=[\t\n\f\r ]*/i.exec(rest);
  const value = keyword === null ? rest : rest.slice(keyword[0].length);
  const quote = /^["']/.exec(value)?.[0];
  if (quote === undefined) {
    return value;
  }
  const end = value.indexOf(quote, 1);
  return end === -1 ? value.slice(1) : value.slice(1, end);
}

/**
 * The URLs `node` holds outside its URL attributes, by what holds them: the URL of a `<meta http-equiv="refresh">`
 * (refreshUrl), and the CSS url()s and strings of its `style` attribute and, for a `<style>`, its text (cssUrls, whose
 * `kind` each CSS value keeps: a `string` may be prose rather than a URL). `http-equiv` is
 * compared case-insensitively, its tokens rejoined (hast splits it), so ` refresh ` counts although a browser would
 * not run it: a check that judges too much fails closed.
 * @param {import('hast').Element} node
 * @param {string} [styleContinuation] CSS that follows `node` in the source when it is an unclosed `<style>` (see assertNoRelativeHtmlUrls)
 * @returns {{ subject: 'meta refresh URL' | 'style URL', values: { value: string, kind: 'url' | 'string' }[] }[]}
 */
function embeddedUrls(node, styleContinuation = '') {
  const found = [];
  const { httpEquiv, content, style } = node.properties;
  if (node.tagName === 'meta' && [httpEquiv ?? []].flat().join(' ').toLowerCase() === 'refresh' && typeof content === 'string') {
    const url = refreshUrl(content);
    if (url !== undefined) {
      found.push({ subject: 'meta refresh URL', values: [{ value: url, kind: 'url' }] });
    }
  }
  const styleText = node.tagName === 'style' ? node.children.map((child) => (child.type === 'text' ? child.value : '')).join('') + styleContinuation : '';
  const css = [typeof style === 'string' ? style : '', styleText];
  const values = css.flatMap(cssUrls);
  if (values.length > 0) {
    found.push({ subject: 'style URL', values });
  }
  return found;
}

/**
 * The value of `node`'s attribute as written, entities decoded. hast splits a space-separated attribute such as `ping`
 * into tokens after trimming it with String#trim, which also drops the Unicode spaces a browser keeps, so such a value
 * is read again from its source (the `verbose` parse records where each attribute is) as a `title`, which hast leaves whole.
 */
function attributeValue(node, property, html, where) {
  const value = node.properties[property];
  if (!Array.isArray(value)) {
    return value;
  }
  const { start, end } = node.data.position.properties[property];
  const source = html.slice(start.offset, end.offset);
  const afterName = source.slice(source.search(/[\t\n\f\r =]|$/));
  return parseHtmlFragment(`<a title${afterName}>`, where).children[0].properties.title;
}

/** The URLs in an attribute value already trimmed of ASCII whitespace. */
function attributeUrls(attribute, value) {
  if (SRCSET_ATTRIBUTES.has(attribute)) {
    return srcsetUrls(value);
  }
  if (SPACE_SEPARATED_ATTRIBUTES.has(attribute)) {
    return value === '' ? [] : value.split(/[\t\n\f\r ]+/);
  }
  return [value];
}

/**
 * The CSS that an unclosed `<style>` ending at an offset of the Markdown source `text` reads on in it: up to the next
 * `</style` end tag (any case), or to the end of the document when there is none. A browser reads a `<style>` tag that
 * comes before that end tag as CSS of the first, not as an element, so only the first unclosed `<style>` reads the CSS
 * and a later one reads nothing more. Asked in document order; every `</style` is found once, by one search of `text`,
 * so the reads together are linear in its length however many unclosed `<style>` nodes there are.
 * @param {string} text
 * @returns {(offset: number) => string}
 */
function styleContinuations(text) {
  const ends = Array.from(text.matchAll(/<\/style[\t\n\f\r />]/gi), (match) => match.index);
  let next = 0; // the first end tag at or after the last offset asked
  let readUntil = -1; // where the CSS read last ends: an offset before it is CSS already read
  return (offset) => {
    if (offset < readUntil) {
      return '';
    }
    while (next < ends.length && ends[next] < offset) next += 1;
    readUntil = ends[next] ?? text.length;
    return text.slice(offset, readUntil);
  };
}

/**
 * Raw HTML is copied verbatim and its URLs are not rewritten, so a relative URL attribute (`href`, `src`, `srcset`,
 * `poster` and the rest of HTML_URL_ATTRIBUTES) would 404 on the site. Fails closed on any URL urlProblem refuses:
 * one with no scheme that is neither protocol-relative nor a `#fragment`, one that starts with a Unicode space, an
 * `http:`/`https:` or protocol-relative URL with a control character, without a non-empty authority or with userinfo (hasUserinfo), or a fragment-only `ping`.
 * A `<meta http-equiv="refresh">` URL and a CSS url() or `@import` string in a `style` attribute or `<style>` text (embeddedUrls) resolve
 * against the page too, so they get the same checks, reported as `meta refresh URL` and `style URL`; any other CSS
 * string, which may be prose, gets only the control-character, no-host and userinfo checks (cssStringProblem).
 * The error names the file, the attribute and the reason, never the value, which can hold credentials or tokens.
 * The HTML is parsed (as a fragment, since mdast may split an element's opening and closing tags into separate
 * nodes), so only real element attributes and <style> text are checked, with entities decoded in attributes; comments and other text are ignored.
 * mdast can also split a `<style>` from its CSS (inline in a paragraph, or `<style/>` followed by a blank line), so a
 * `<style>` this fragment leaves unclosed reads on in the Markdown source after the node, up to the first `</style>`
 * (or the end of the document), as `styleContinuation` gives it (styleContinuations): the CSS the browser reads however
 * mdast split the nodes. The caller gives the H1 and the body separate sources (see transformWithTitle).
 * After the URL rules have judged every element, every attribute of every element is scanned for userinfo anywhere in
 * its value, as the parser gives it rather than as hast coerces it, with the CSS urls and strings in it and its data:
 * payloads decoded (attributeUserinfo): a URL loads from attributes these rules do not know (`srcdoc`, SVG `fill`,
 * `manifest`) and from inside a data: URL. That scan adds userinfo refusal only.
 */
function assertNoRelativeHtmlUrls(html, repoRelativePath, where, styleContinuation = () => '') {
  const visit = (node) => {
    if (node.type === 'element') {
      for (const [property, attribute] of HTML_URL_ATTRIBUTES) {
        const raw = attributeValue(node, property, html, where);
        if (typeof raw !== 'string' || !appliesTo(attribute, node.tagName)) {
          continue;
        }
        for (const url of attributeUrls(attribute, trimAsciiWhitespace(raw))) {
          const problem = urlProblem(url, attribute);
          if (problem !== undefined) {
            throw new Error(`${repoRelativePath}: raw HTML ${attribute} attribute has ${problem}`);
          }
        }
      }
      const unclosedStyle = node.tagName === 'style' && node.data.position.closing === undefined;
      for (const { subject, values } of embeddedUrls(node, unclosedStyle ? styleContinuation() : '')) {
        for (const { value, kind } of values) {
          const problem = kind === 'url' ? urlProblem(trimAsciiWhitespace(value), subject) : cssStringProblem(value);
          if (problem !== undefined) {
            throw new Error(`${repoRelativePath}: raw HTML ${subject} has ${problem}`);
          }
        }
      }
    }
    // A <template>'s parsed children live in `content`, not `children`.
    for (const child of [...(node.children ?? []), ...(node.content ? [node.content] : [])]) {
      visit(child);
    }
  };
  visit(parseHtmlFragment(html, where, { verbose: true }));
  // The userinfo scan reads the parser's raw attributes (rawElements), not hast's properties. A fragment parse (its
  // context is a <template>) drops the attributes of an <html>, <head> or <body> tag, which a browser adds to the
  // page's own elements, so a document parse reads those.
  const fragment = parsedOrFail(where, HTML_PARSER_FAILED, () => parseRawFragment(html));
  const page = parsedOrFail(where, HTML_PARSER_FAILED, () => parseRawDocument(html)).childNodes.find((node) => node.nodeName === 'html');
  for (const element of [...rawElements(fragment), page, ...page.childNodes.filter((node) => node.attrs !== undefined)]) {
    const [found] = attributeUserinfo(element);
    if (found !== undefined) {
      throw new Error(`${repoRelativePath}: raw HTML ${found.attribute} attribute ${found.reason}`);
    }
  }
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
    const url = resolveTarget(node, context, isImage);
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
      const raw = resolveTarget(definition, context, true);
      if (raw !== resolveTarget(definition, context, false)) {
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
 * @param {{ repoRelativePath: string, routes: ReadonlyMap<string, string>, exists: (repoRelativePath: string) => boolean, isDirectory: (repoRelativePath: string) => boolean }} options
 *   `repoRelativePath` is the posix path from the repo root; `routes` maps the repo-relative path of every file the
 *   sync publishes to its site route, so links between them become site routes; `exists` reports whether a
 *   decoded posix repo-relative path (file or directory, no trailing slash) is tracked by git, and is asked about
 *   every other relative target; `isDirectory` reports whether such an existing path is a directory (`.` for the root).
 * @returns {string} the generated page
 * @throws {Error} naming the file if it already has frontmatter, has no top-level `# Title` heading or one with no text
 *   or with GFM strikethrough in its text, has raw HTML with a relative URL (the H1 included), or links
 *   outside the repository or to a path that does not exist, or has an image of a directory, or a target with a
 *   trailing slash that is not a directory, or an external http(s) or protocol-relative destination that externalUrlProblem refuses
 */
export function transformMarkdown(source, options) {
  return transformWithTitle(source, options).page;
}

function transformWithTitle(source, { repoRelativePath, routes, exists, isDirectory }) {
  const text = source.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n');
  if (/^---[ \t]*\n/.test(text)) {
    throw new Error(`${repoRelativePath}: canonical docs must not have frontmatter (the sync generates it); remove it from the source file`);
  }

  const tree = parsedOrFail(repoRelativePath, MARKDOWN_PARSER_FAILED, () => fromMarkdown(text, { mdastExtensions: [recordSpans] }));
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

  // Raw HTML is checked everywhere in the source, the H1 included although the page drops it, so the rule does not
  // depend on where the sync happens to copy the HTML. Links in the H1 are not rewritten: nothing publishes them.
  // It runs before the title checks so an H1 of only HTML reports its relative URL too, not just its missing text.
  // The H1 and the body read an unclosed <style>'s CSS from separate sources, so neither changes what the other reads:
  // the H1 reads on only to its own end, and the body reads on in the source without the H1, as the published page has it.
  const h1ContinuationAt = styleContinuations(text.slice(0, h1End));
  const bodyContinuationAt = styleContinuations(text.slice(0, h1Start) + text.slice(h1End));
  const bodyOffset = (offset) => (offset >= h1End ? offset - (h1End - h1Start) : offset);
  for (const node of collectNodes(tree).filter((n) => n.type === 'html')) {
    const end = node.position.end.offset;
    const continuation = node.position.start.offset >= h1Start && end <= h1End ? () => h1ContinuationAt(end) : () => bodyContinuationAt(bodyOffset(end));
    assertNoRelativeHtmlUrls(node.value, repoRelativePath, locate(repoRelativePath, node), continuation);
  }

  // The title is plain text: it is written to the frontmatter and to the indexes, where Markdown or HTML copied from
  // the heading would render differently.
  const title = plainText(h1, repoRelativePath);
  if (title === '') {
    throw new Error(`${repoRelativePath}: the H1 has no text (only HTML or images); the sync takes the page title from it, so give it text`);
  }
  // GFM strikethrough renders on the site and on GitHub, but the CommonMark parse leaves tildes in the text, so the
  // title and the index labels would show them literally. Only tildes the GFM parser strikes through are refused.
  if (strikesThrough(text, h1Start, repoRelativePath)) {
    throw new Error(`${repoRelativePath}: the H1 must not use GFM strikethrough (\`~text~\` or \`~~text~~\`), which the page title and the indexes would show as literal tildes; remove it from the heading`);
  }

  const rewritable = collectNodes(tree, h1).filter((n) => REWRITTEN_TYPES.has(n.type));
  const edits = [{ span: [h1Start, h1End], replacement: '' }, ...linkEdits(text, rewritable, { repoRelativePath, routes, exists, isDirectory })];
  let body = text;
  for (const { span: [start, end], replacement } of edits.sort((a, b) => b.span[0] - a.span[0])) {
    body = body.slice(0, start) + replacement + body.slice(end);
  }

  const frontmatter = ['---', `title: ${JSON.stringify(title)}`, `editUrl: ${JSON.stringify(`${REPO_URL}/edit/main/${repoRelativePath}`)}`, '---'];
  return { title, page: `${frontmatter.join('\n')}\n\n${body.replace(/^\n+/, '')}` };
}

// The plain-text title is escaped so link text shows it literally: brackets, emphasis, code, HTML and GFM
// strikethrough delimiters (a title can still hold tildes that do not strike through, or from inline code), `&` (so no
// character reference re-forms) and the backslash itself.
const linkText = (title) => title.replace(/[\\[\]*_<>`&~]/g, '\\$&');

/**
 * Generates `adr/index.md`.
 * @param {{ repoRelativePath: string, title: string }[]} adrs every synced ADR
 */
export function buildAdrIndex(adrs) {
  const items = [...adrs]
    .sort((a, b) => a.repoRelativePath.localeCompare(b.repoRelativePath))
    .map(({ repoRelativePath, title }) => `- [${linkText(title)}](${routeFor(repoRelativePath)})`);
  return [
    '---',
    'title: "Architecture Decision Records"',
    'description: "Architecture decisions for Ignixa openEHR."',
    // Generated into a gitignored folder, so there is no file on GitHub to edit.
    'editUrl: false',
    '---',
    '',
    'Architecture decisions are recorded as ADRs in the repository under `docs/adr`. This site renders them from there, so the repository is the single source of truth.',
    '',
    ...items,
    '',
  ].join('\n');
}

/**
 * Generates `reference/index.md`.
 * @param {{ title: string, route: string }[]} pages every reference page, in the order to list them
 */
export function buildReferenceIndex(pages) {
  return [
    '---',
    'title: "Project reference"',
    'description: "Reference for each Ignixa openEHR project, rendered from its README."',
    // Generated into a gitignored folder, so there is no file on GitHub to edit.
    'editUrl: false',
    '---',
    '',
    "These pages are rendered from each project's README in the repository, so the README is the single source of truth.",
    '',
    ...pages.map(({ title, route }) => `- [${linkText(title)}](${route})`),
    '',
  ].join('\n');
}

/** A missing or misplaced source root would otherwise publish a site with that whole section silently gone. */
async function assertSourceRoot(repoRoot, dir, tracked) {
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
  if (!tracked.directories.has(root)) {
    throw new Error(`source root ${root} has no git-tracked files under ${repoRoot}; the sync publishes only tracked files, so git add them`);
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

/** Path (relative to `dist/`) of the page the build writes for a site route, e.g. `/ignixa-openehr/adr/foo/` -> `adr/foo/index.html`. */
export function distPageFor(route) {
  return `${route.slice(SITE_BASE.length)}index.html`;
}

const CANONICAL_SEGMENT = /^[a-z0-9][a-z0-9_-]*$/;
const REFERENCE_ROUTE = /^reference\/[a-z0-9][a-z0-9_-]*$/; // REFERENCE_DIR plus one CANONICAL_SEGMENT
const ROADMAP_ROUTE = /^roadmap\/[a-z0-9][a-z0-9_-]*$/; // ROADMAP_DIR plus one CANONICAL_SEGMENT
// A direct child of docs/roadmap. Its name may hold dots (v0.1-follow-ups.md), which is why it is listed, not discovered.
const ROADMAP_SOURCE = /^docs\/roadmap\/[^/\\]+\.md$/;
// A README under src/, or exactly deploy/README.md (the reference deployment's README).
const README_SOURCE = /^(?:src\/[^/\\]+(?:\/[^/\\]+)*|deploy)\/README\.md$/;

/**
 * A README list entry must be a canonical repo-relative POSIX path to a README under src/, or deploy/README.md (it is
 * used verbatim as the route map key and in the edit URL), name a fixed, slug-safe route under reference/, and appear once.
 */
function assertReferenceList(references) {
  const seen = new Set();
  for (const { source, route } of references) {
    if (!README_SOURCE.test(source) || source.split('/').some((segment) => segment === '.' || segment === '..')) {
      throw new Error(`${source}: README path is not a canonical repository path; it must be repo-relative, use "/" separators, have no "." or ".." segments and match ${README_SOURCE}`);
    }
    if (!REFERENCE_ROUTE.test(route)) {
      throw new Error(`${source}: README route "${route}" is not allowed; it must be "${REFERENCE_DIR}/<name>" with <name> matching ${CANONICAL_SEGMENT}`);
    }
    if (seen.has(source)) {
      throw new Error(`${source} is listed more than once in the README list; list each README once`);
    }
    seen.add(source);
  }
}

/**
 * A roadmap page entry must be a canonical repo-relative POSIX path to a direct child `docs/roadmap/<name>.md` (it is
 * used verbatim as the route map key and in the edit URL), name a fixed, slug-safe route under roadmap/, and appear once.
 */
function assertRoadmapList(roadmapPages) {
  const seen = new Set();
  for (const { source, route } of roadmapPages) {
    if (!ROADMAP_SOURCE.test(source) || source.split('/').some((segment) => segment === '.' || segment === '..')) {
      throw new Error(`${source}: roadmap page path is not a canonical repository path; it must be repo-relative, use "/" separators, have no "." or ".." segments and match ${ROADMAP_SOURCE}`);
    }
    if (!ROADMAP_ROUTE.test(route)) {
      throw new Error(`${source}: roadmap page route "${route}" is not allowed; it must be "${ROADMAP_DIR}/<name>" with <name> matching ${CANONICAL_SEGMENT}`);
    }
    if (seen.has(source)) {
      throw new Error(`${source} is listed more than once in the roadmap page list; list each roadmap page once`);
    }
    seen.add(source);
  }
}

/**
 * The absolute path of the tracked source `repoRelativePath`, once it is known to be a regular file reached from the
 * repository root without following any link. Git looks the source up by its path, so a symlink or junction at any
 * component (the file or a directory above it) could publish content git does not track, inside or outside the
 * checkout. The repository root itself may be a link; only the components below it are walked. The resolved path must
 * also lie inside the resolved repository root, which catches reparse points the walk cannot see.
 * @param {string} role what the source is, for messages, e.g. `listed in the README list for reference/rm`
 */
async function workingTreeFile(repoRoot, repoRelativePath, role) {
  const components = repoRelativePath.split('/');
  let file = repoRoot;
  let stats;
  for (const [index, component] of components.entries()) {
    file = path.join(file, component);
    try {
      stats = await lstat(file);
    } catch (error) {
      if (error.code === 'ENOENT') {
        throw new Error(`${repoRelativePath}: ${role}, but it does not exist in the working tree, although git tracks it; restore it, or remove it with git rm`);
      }
      throw error;
    }
    if (stats.isSymbolicLink()) {
      const linked = components.slice(0, index + 1).join('/');
      throw new Error(`${repoRelativePath}: ${role}, but its path component "${linked}" is a symbolic link or junction; a link could publish files git does not track, so replace "${linked}" with the real ${index === components.length - 1 ? 'file' : 'directory'}`);
    }
  }
  if (!stats.isFile()) {
    throw new Error(`${repoRelativePath}: ${role}, but it is not a file`);
  }
  // Defence in depth: isSymbolicLink() does not report every kind of reparse point (a Windows volume mount point, for
  // one), so fail closed if the fully resolved path still leaves the checkout.
  const [real, realRepoRoot] = await Promise.all([realpath(file), realpath(repoRoot)]);
  const fromRoot = path.relative(realRepoRoot, real);
  if (fromRoot.split(path.sep)[0] === '..' || path.isAbsolute(fromRoot)) {
    throw new Error(`${repoRelativePath}: ${role}, but it resolves to "${real}", outside the repository "${realRepoRoot}"; the sync publishes only files inside the checkout`);
  }
  return file;
}

/**
 * Every markdown file the sync publishes: the git-tracked `*.md` files under docs/adr and docs/guides (kind `doc`),
 * plus each listed README (kind `reference`) and roadmap page (kind `roadmap`), sorted by repo-relative path.
 * Untracked and gitignored files are not published, because they have no GitHub URL and are absent from a clean checkout.
 * @param {readonly { source: string, route: string }[]} [references] the README list; REFERENCE_READMES unless a test overrides it
 * @param {readonly { source: string, route: string }[]} [roadmapPages] the roadmap page list; ROADMAP_PAGES unless a test overrides it
 * @returns {Promise<{ repoRelativePath: string, file: string, kind: 'doc' | 'reference' | 'roadmap', output: string, route: string }[]>}
 *   posix repo-relative path, absolute file path, kind, generated path under the content root and site route
 * @throws {Error} naming the source root if docs/adr or docs/guides is missing, not a directory or has no tracked
 *   file; naming a README or roadmap page if its list entry is malformed or its file is not tracked (exact case);
 *   naming the source if it is missing from the working tree or is not a file; naming the source and the
 *   linked component if any component of its path below the repository root is a symbolic link or junction; naming
 *   the source if it still resolves outside the repository; or if git cannot list the tracked files
 */
export async function listSyncedSources(repoRoot, references = REFERENCE_READMES, roadmapPages = ROADMAP_PAGES) {
  return collectSources(repoRoot, references, roadmapPages, listTrackedPaths(repoRoot));
}

/** listSyncedSources, given the tracked paths, so syncDocs can share one `git ls-files` with its link checks. */
async function collectSources(repoRoot, references, roadmapPages, tracked) {
  assertReferenceList(references);
  assertRoadmapList(roadmapPages);
  for (const dir of SOURCE_DIRS) {
    await assertSourceRoot(repoRoot, dir, tracked);
  }
  const sources = [];
  const docs = [...tracked.files].filter((file) => /\.md$/i.test(file) && SOURCE_DIRS.some((dir) => file.startsWith(`docs/${dir}/`)));
  for (const repoRelativePath of docs) {
    const file = await workingTreeFile(repoRoot, repoRelativePath, 'a synced doc');
    sources.push({ repoRelativePath, file, kind: 'doc', output: repoRelativePath.replace(/^docs\//, ''), route: routeFor(repoRelativePath) });
  }
  const listed = [
    ...references.map((page) => ({ ...page, kind: 'reference', listName: 'README list', constant: 'REFERENCE_READMES' })),
    ...roadmapPages.map((page) => ({ ...page, kind: 'roadmap', listName: 'roadmap page list', constant: 'ROADMAP_PAGES' })),
  ];
  for (const { source, route, kind, listName, constant } of listed) {
    const role = `listed in the ${listName} for ${route}`;
    if (!tracked.files.has(source)) {
      throw new Error(`${source}: ${role}, but it is not tracked by git (paths match exactly, case included); fix the path, git add the file or remove it from ${constant} in scripts/sync-docs.mjs`);
    }
    const file = await workingTreeFile(repoRoot, source, role);
    const output = `${route}.md`;
    sources.push({ repoRelativePath: source, file, kind, output, route: routeForOutput(output) });
  }
  return sources.sort((a, b) => a.repoRelativePath.localeCompare(b.repoRelativePath));
}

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
 * tracked file under it (the root `.` included). Sources are enumerated from, and link targets checked against, these,
 * not the file system, because a path that exists only locally (build output, node_modules, an untracked settings
 * file or draft) has no GitHub URL. Lookups are exact, case included, as on GitHub.
 * @throws {Error} if git cannot run or `repoRoot` is not in a git work tree; there is deliberately no file-system fallback
 */
export function listTrackedPaths(repoRoot) {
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
 * Regenerates `<siteRoot>/src/content/docs/{adr,guides,reference,roadmap}` from `<repoRoot>/docs/{adr,guides}`, the
 * listed project READMEs and the listed roadmap pages. Every source is transformed before anything is deleted, so a
 * failing file leaves the previous output intact.
 * @param {{ repoRoot: string, siteRoot: string, references?: readonly { source: string, route: string }[], roadmapPages?: readonly { source: string, route: string }[] }} options
 *   `references` is the README list and `roadmapPages` the roadmap page list; REFERENCE_READMES and ROADMAP_PAGES unless a test overrides them
 * @returns the synced files with their title and site route, sorted by repo-relative path
 * @throws {Error} if a source root, listed README or listed roadmap page is missing, a source root has no tracked file,
 *   a listed README or roadmap page is not tracked by git, a README path is not canonical, a tracked source is
 *   reached through a link, a source name
 *   or README route is not canonical, two pages share a route, git cannot list the tracked files, or a generated
 *   directory, or any directory above it inside the site, is a link
 */
export async function syncDocs({ repoRoot, siteRoot, references = REFERENCE_READMES, roadmapPages = ROADMAP_PAGES }) {
  const tracked = listTrackedPaths(repoRoot);
  const sources = await collectSources(repoRoot, references, roadmapPages, tracked);
  assertCanonicalSourceNames(sources.filter((s) => s.kind === 'doc'));

  const owners = new Map([
    [routeForOutput('adr/index.md'), 'the generated ADR index page (adr/index.md)'],
    [routeForOutput(`${REFERENCE_DIR}/index.md`), `the generated reference index page (${REFERENCE_DIR}/index.md)`],
  ]);
  for (const { repoRelativePath, route } of sources) {
    const other = owners.get(route);
    if (other !== undefined) {
      throw new Error(`${repoRelativePath} and ${other} map to the same route ${route}; rename or remove one of them`);
    }
    owners.set(route, repoRelativePath);
  }

  const routes = new Map(sources.map((s) => [s.repoRelativePath, s.route]));
  const exists = (repoRelativePath) => tracked.files.has(repoRelativePath) || tracked.directories.has(repoRelativePath);
  const isDirectory = (repoRelativePath) => tracked.directories.has(repoRelativePath);
  const outputs = [];
  const synced = [];
  for (const { repoRelativePath, file, output, route } of sources) {
    const { page, title } = transformWithTitle(await readFile(file, 'utf8'), { repoRelativePath, routes, exists, isDirectory });
    outputs.push({ relativeOutput: output, page });
    synced.push({ repoRelativePath, title, route });
  }
  const adrs = synced.filter((s) => s.repoRelativePath.startsWith('docs/adr/'));
  outputs.push({ relativeOutput: 'adr/index.md', page: buildAdrIndex(adrs) });
  const referencePages = references.map(({ source }) => synced.find((s) => s.repoRelativePath === source));
  outputs.push({ relativeOutput: `${REFERENCE_DIR}/index.md`, page: buildReferenceIndex(referencePages) });

  const contentRoot = path.join(siteRoot, ...CONTENT_SUBPATH);
  for (const dir of GENERATED_DIRS) {
    await assertGeneratedDirIsNotLinked(siteRoot, dir);
  }
  for (const dir of GENERATED_DIRS) {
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
    console.log(`sync-docs: wrote ${synced.length} page(s) plus the ADR and reference indexes from docs/adr, docs/guides, ${ROADMAP_PAGES.length} roadmap page(s) and ${REFERENCE_READMES.length} project READMEs`);
  } catch (error) {
    console.error(`sync-docs: ${error.message}`);
    process.exit(1);
  }
}
