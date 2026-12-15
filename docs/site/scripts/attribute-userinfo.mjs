// The fail-closed userinfo scan of every attribute, shared by the sync (raw HTML) and check-build (built pages). The URL
// checks judge the attributes and CSS that are known to hold a URL; a URL can also reach a page through an attribute
// they do not know (`srcdoc`, SVG `fill="url(...)"`, `manifest`) or inside a data: URL (`data:text/css,@import ...`),
// so this scans every attribute value as text, and every data: payload in it, decoded. It is defense in depth.
import { containsUserinfoUrl } from '../src/lib/url-userinfo.mjs';
import { cssUrls } from './css-urls.mjs';

const USERINFO = 'has userinfo';
const DATA_USERINFO = 'has a data: URL with userinfo';
const DATA_BOUND = 'has a data: URL that decodes past the scan bounds (1 MiB decoded, 4 levels of nesting), so it is refused unscanned';
/** Decoded data: payload, in UTF-16 code units (bytes, for base64), summed over one attribute value. */
const MAX_DECODED = 1024 * 1024;
/** data: URLs within data: URLs. */
const MAX_DEPTH = 4;
const DATA_SCHEME = /data:/gi;
const PERCENT_ESCAPE = /%[0-9a-f]{2}/i;
const PERCENT_ESCAPES = /%([0-9a-f]{2})/gi;
const BASE64_HEADER = /;[\t\n\f\r ]*base64/i;
const BASE64_RUN = /^[A-Za-z0-9+/=\t\n\f\r ]*/;
// A printable attribute name; any other (a tokenizer accepts control characters in one) is not shown in a log.
const PRINTABLE_NAME = /^[A-Za-z_:][A-Za-z0-9_:.-]*$/;

/** `text` with each `%XX` decoded to the byte it names, as one Latin-1 code unit: the ASCII a scan looks for is exact. */
const percentDecode = (text) => text.replace(PERCENT_ESCAPES, (_, hex) => String.fromCharCode(Number.parseInt(hex, 16)));

/**
 * The texts the data: URLs of `text` decode to, which hold what a browser reads from them. `text` has the tabs and line
 * breaks the URL parser drops removed, and `starts` are the indices of its `data:` schemes.
 * - If anything from the first `data:` on has a percent-escape, that whole rest, decoded once, is the one text: the
 *   browser decodes a data: URL's body before anything else, and a data: URL nested in it is decoded at the next level.
 *   The rest may run past the URL (into prose, or a sibling URL, decoded twice): judging too much fails closed.
 * - Otherwise, each data: URL whose header holds `;base64` gives the base64 run after its comma, decoded as Latin-1.
 * A data: URL with neither decodes to itself, which is already scanned.
 */
function* dataPayloads(text, starts) {
  const rest = text.slice(starts[0]);
  if (PERCENT_ESCAPE.test(rest)) {
    yield percentDecode(rest);
    return;
  }
  for (const [i, start] of starts.entries()) {
    const url = text.slice(start + 'data:'.length, starts[i + 1] ?? text.length);
    const comma = url.indexOf(',');
    if (comma !== -1 && BASE64_HEADER.test(url.slice(0, comma))) {
      yield Buffer.from(BASE64_RUN.exec(url.slice(comma + 1))[0], 'base64').toString('latin1');
    }
  }
}

/** The reason `text`, at `depth` data: URLs deep, is refused, or undefined: userinfo in it, or in what its data: URLs decode to. */
function scanText(text, depth, budget) {
  if (containsUserinfoUrl(text)) {
    return depth === 0 ? USERINFO : DATA_USERINFO;
  }
  const plain = text.replace(/[\t\n\r]/g, '');
  const starts = Array.from(plain.matchAll(DATA_SCHEME), (match) => match.index);
  if (starts.length === 0) {
    return undefined;
  }
  for (const payload of dataPayloads(plain, starts)) {
    budget.left -= payload.length;
    if (depth === MAX_DEPTH || budget.left < 0) {
      return DATA_BOUND;
    }
    const reason = scan(payload, depth + 1, budget);
    if (reason !== undefined) {
      return reason;
    }
  }
  return undefined;
}

/**
 * The reason `text` is refused, or undefined: the text itself, then each CSS url and CSS string in it read as CSS
 * (cssUrls, which decodes CSS escapes such as `\40 ` for `@`), each with its data: URLs decoded (scanText).
 */
function scan(text, depth, budget) {
  const reason = scanText(text, depth, budget);
  if (reason !== undefined) {
    return reason;
  }
  for (const { value } of cssUrls(text)) {
    const cssReason = scanText(value, depth, budget);
    if (cssReason !== undefined) {
      return cssReason;
    }
  }
  return undefined;
}

/**
 * Why `text` would be refused as an attribute value, as the rest of a sentence (`<attribute> attribute <reason>`), or
 * undefined: it, or a CSS url or string in it, holds a URL with userinfo (containsUserinfoUrl); or a data: URL in
 * either decodes to text that does, at any depth; or decoding its data: URLs goes past 1 MiB in all, or past 4 levels
 * of data: URLs within data: URLs, which fails closed. The decoded text is scanned as text, never parsed as HTML.
 * The reason is fixed: it never quotes the text.
 * @param {string} text
 */
export function textUserinfo(text) {
  return scan(text, 0, { left: MAX_DECODED });
}

/** The name of `node`'s attribute `property` as its source spells it, or the hast property name when it has no source position. */
function attributeName(node, property, html) {
  const place = node.data?.position?.properties?.[property]; // none for an attribute the parser added or merged
  const name = place === undefined ? property : /^[^\t\n\f\r />=]*/.exec(html.slice(place.start.offset, place.end.offset))[0];
  return PRINTABLE_NAME.test(name) ? name : '(unprintable name)';
}

/**
 * Every attribute of the hast element `node` whose value textUserinfo refuses, in order. A value hast split into tokens
 * (`class`, `ping`, `accept`) is joined with `,`, which keeps both a comma list and a data: URL's comma.
 * @param {import('hast').Element} node parsed with `verbose`, so an attribute is named as `html` spells it
 * @param {string} html the source `node` was parsed from
 * @returns {{ attribute: string, reason: string }[]}
 */
export function attributeUserinfo(node, html) {
  const found = [];
  for (const [property, value] of Object.entries(node.properties)) {
    const text = typeof value === 'string' ? value : Array.isArray(value) ? value.join(',') : undefined;
    const reason = text === undefined ? undefined : textUserinfo(text);
    if (reason !== undefined) {
      found.push({ attribute: attributeName(node, property, html), reason });
    }
  }
  return found;
}
