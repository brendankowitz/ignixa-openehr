// The fail-closed userinfo scan of every attribute, shared by the sync (raw HTML) and check-build (built pages). The URL
// checks judge the attributes and CSS that are known to hold a URL; a URL can also reach a page through an attribute
// they do not know (`srcdoc`, SVG `fill="url(...)"`, `manifest`) or inside a data: URL (`data:text/css,@import ...`),
// so this scans every attribute value as text, and every data: payload in it, decoded; a srcdoc document and a data:
// payload that hold a character reference are also read as HTML, their attributes decoded as a browser decodes them.
// It is defense in depth.
import { parse, parseFragment } from 'parse5';
import { containsUserinfoUrl } from '../src/lib/url-userinfo.mjs';
import { cssUrls } from './css-urls.mjs';

const USERINFO = 'has userinfo';
const DATA_USERINFO = 'has a data: URL with userinfo';
const DATA_BOUND = 'has a data: URL that decodes past the scan bounds (1 MiB decoded, 4 levels of nesting), so it is refused unscanned';
const HTML_BOUND = 'has HTML nested past the scan bounds (4 levels of srcdoc documents and data: URLs), so it is refused unscanned';
const CHARSET_UNKNOWN = 'has a data: URL with a charset the scan cannot decode, so it is refused unscanned';
const DATA_AMBIGUOUS = 'has a data: URL whose header holds another data: marker, so it is refused unscanned';
/** data: payloads, in UTF-16 code units (Latin-1 bytes, once percent- or base64-decoded), summed over one attribute value. */
const MAX_DECODED = 1024 * 1024;
/**
 * Payloads within payloads: a data: URL's payload is scanned at level 1, a data: URL's in that at level 2. A srcdoc
 * document is read a level deeper than its attribute, too, so the two kinds of nesting share the bound.
 */
const MAX_DEPTH = 4;
const DATA_SCHEME = /data:/gi;
const PERCENT_ESCAPES = /%([0-9a-f]{2})/gi;
// The Fetch spec's data: URL processor: base64 only when the media type, outer ASCII whitespace stripped, ends with `;`,
// zero or more U+0020 SPACE and `base64` (the tabs and line breaks the URL parser drops are already gone; a form feed
// after the `;` is not allowed). Anchored at the end, so `;base64` inside a quoted parameter value or before another
// parameter (see declaredCharset) is not the marker.
const BASE64_HEADER = /; *base64[\t\n\f\r ]*$/i;
// HTTP whitespace (MIME Sniffing) and ASCII whitespace (the Encoding spec's label trim; it adds form feed).
const HTTP_WHITESPACE = /[\t\n\r ]/;
const ASCII_WHITESPACE = /[\t\n\f\r ]/;
// A valid parameter value, quoted or not: HTTP quoted-string token code points. A non-ASCII character is allowed too:
// the URL parser percent-encodes it, and `%XX` is valid.
const PARAMETER_VALUE = /^[\t\u0020-\u007E\u0080-\u{10FFFF}]*$/u;
// A base64 body as written in a URL: base64 characters, whitespace and percent-escapes (`%2B`, `%2F`, `%3D`). One
// character class, not an alternation, so a long run costs no regexp backtracking stack; a `%` that starts no escape
// stays a `%` when decoded, which ends the data.
const BASE64_RUN = /^[A-Za-z0-9+/=%\t\n\f\r ]*/;
const BASE64_SPACE = /[\t\n\f\r ]/g;
const BASE64_DATA = /^[A-Za-z0-9+/]*/;
// A printable attribute name; any other (a tokenizer accepts control characters in one) is not shown in a log.
const PRINTABLE_NAME = /^[A-Za-z_:][A-Za-z0-9_:.-]*$/;

/** What is left of MAX_DECODED for one attribute value. A payload is charged before it is decoded, never after. */
class Budget {
  #left = MAX_DECODED;

  /** Whether `size` more code units fit, counting them if they do. */
  take(size) {
    if (size > this.#left) {
      return false;
    }
    this.#left -= size;
    return true;
  }
}

// The payload decoders. Each knows the size of its output before it decodes, and decodes only if `budget` takes it:
// undefined means the payload does not fit, so nothing past the budget is ever built.

/** `raw` with each `%XX` decoded to the byte it names, as one Latin-1 code unit. */
const percentDecode = (raw) => raw.replace(PERCENT_ESCAPES, (_, hex) => String.fromCharCode(Number.parseInt(hex, 16)));

/** `raw`, percent-decoded: each escape turns three units into one. */
function percentPayload(raw, budget) {
  let escapes = 0;
  for (const _ of raw.matchAll(PERCENT_ESCAPES)) {
    escapes += 1;
  }
  return budget.take(raw.length - 2 * escapes) ? percentDecode(raw) : undefined;
}

const isBase64Space = (code) => code === 0x09 || code === 0x0a || code === 0x0c || code === 0x0d || code === 0x20;
const isBase64Char = (code) =>
  (code >= 0x30 && code <= 0x39) || (code >= 0x41 && code <= 0x5a) || (code >= 0x61 && code <= 0x7a) || code === 0x2b || code === 0x2f;
const hexDigit = (code) => {
  if (code >= 0x30 && code <= 0x39) return code - 0x30;
  if (code >= 0x41 && code <= 0x46) return code - 0x41 + 10;
  if (code >= 0x61 && code <= 0x66) return code - 0x61 + 10;
  return -1; // also NaN, past the end of the run
};

/**
 * How many base64 characters `run` holds once percent-decoded and stripped of whitespace, up to the first character that
 * is not base64 (the data ends there). Counted in one pass, building no string: a valid `%XX` is one character, and
 * whitespace, written or escaped, is none.
 */
function base64Length(run) {
  let count = 0;
  for (let i = 0; i < run.length; ) {
    let code = run.charCodeAt(i);
    const high = code === 0x25 ? hexDigit(run.charCodeAt(i + 1)) : -1;
    const low = high === -1 ? -1 : hexDigit(run.charCodeAt(i + 2));
    if (low === -1) {
      i += 1;
    } else {
      code = high * 16 + low;
      i += 3;
    }
    if (isBase64Space(code)) {
      continue;
    }
    if (!isBase64Char(code)) {
      break;
    }
    count += 1;
  }
  return count;
}

/**
 * The base64 run `run` as a browser decodes a data: URL's body, percent-decoded and then base64-decoded, as Latin-1:
 * one payload, one level. Whitespace is dropped and the data ends at the first character that is not base64 (its `=`
 * padding, say), so the output is floor(3/4) of the characters left. That size is counted (base64Length) and charged
 * before the percent-decoded, whitespace-stripped string is built, so a run the budget cannot take builds nothing.
 */
function base64Payload(run, budget) {
  if (!budget.take(Math.floor((base64Length(run) * 3) / 4))) {
    return undefined;
  }
  const data = BASE64_DATA.exec(percentDecode(run).replace(BASE64_SPACE, ''))[0];
  return Buffer.from(data, 'base64').toString('latin1');
}

/** `raw` as it stands: a payload neither percent-escaped nor base64 is still a payload, charged and scanned a level deeper. */
const plainPayload = (raw, budget) => (budget.take(raw.length) ? raw : undefined);

/**
 * The reason `text`, at `depth` levels deep, is refused, or undefined: userinfo in it (USERINFO, or DATA_USERINFO when
 * `data`, as the text is or is inside a data: payload), or in the payload of a data: URL in it, scanned at the next
 * level (scanPayload). With `decode` false, only the text itself is judged.
 * `text` is read with the tabs and line breaks the URL parser drops removed. A data: URL's payload starts after the
 * first comma that follows its scheme, before the next `data:`; a `data:` before that comma is refused (DATA_AMBIGUOUS),
 * since it may sit in the URL's header and hide the charset declared before it. The payload is read as one of:
 * - if its header ends with `;base64` (BASE64_HEADER): the base64 run there, escapes and all, percent- and base64-decoded as one payload.
 * - else percent-decoded, to the end of the text, if a percent-escape follows that comma: a browser decodes a data:
 *   URL's body before it reads anything in it, so a data: URL in it, escaped or not, is decoded once more at the next
 *   level, which reads every later data: URL; none is read at this level. It may run past the URL (into a sibling,
 *   decoded twice): judging too much fails closed.
 * - else as it stands, up to the next `data:` or the end of the text. So a data: URL in a list (`srcset`, several
 *   `url()`s) is read beside the one before it, not in it.
 * Each payload is charged to `budget` before it is decoded, and one that would be scanned past MAX_DEPTH is refused,
 * undecoded, as is one the budget cannot take.
 */
function scanText(text, depth, data, budget, decode = true) {
  if (containsUserinfoUrl(text)) {
    return data ? DATA_USERINFO : USERINFO;
  }
  if (!decode) {
    return undefined;
  }
  const plain = text.replace(/[\t\n\r]/g, '');
  const starts = Array.from(plain.matchAll(DATA_SCHEME), (match) => match.index);
  let lastEscape = -1;
  for (const match of plain.matchAll(PERCENT_ESCAPES)) {
    lastEscape = match.index;
  }
  // The first comma at or after each marker's scheme, found in one forward pass: starts rise, so the last comma found
  // is still the answer until a marker passes it, and a search that finds none (Infinity) is never repeated.
  let comma = -1;
  for (const [i, start] of starts.entries()) {
    const end = starts[i + 1] ?? plain.length;
    const from = start + 'data:'.length;
    if (comma < from) {
      const found = plain.indexOf(',', from);
      comma = found === -1 ? Number.POSITIVE_INFINITY : found;
    }
    if (comma >= end) {
      if (comma !== Number.POSITIVE_INFINITY) {
        // The next marker comes before this one's first comma, so it may sit in this URL's header (a MIME parameter):
        // which marker starts the header, and so which charset applies, is ambiguous. Fail closed.
        return DATA_AMBIGUOUS;
      }
      continue; // no comma, so no payload
    }
    if (depth === MAX_DEPTH) {
      return DATA_BOUND;
    }
    const header = plain.slice(start, comma);
    const base64 = BASE64_HEADER.test(header);
    const toEnd = !base64 && lastEscape > comma;
    const body = base64 ? BASE64_RUN.exec(plain.slice(comma + 1, end))[0] : plain.slice(comma + 1, toEnd ? plain.length : end);
    let payload;
    if (base64) {
      payload = base64Payload(body, budget);
    } else if (toEnd) {
      payload = percentPayload(body, budget);
    } else {
      payload = plainPayload(body, budget);
    }
    if (payload === undefined) {
      return DATA_BOUND;
    }
    const bytes = () => (base64 ? Buffer.from(payload, 'latin1') : bodyBytes(body));
    // Fetch drops the terminal `;base64` marker before it parses the MIME type, so the charset is read without it.
    const mimeHeader = base64 ? header.replace(BASE64_HEADER, '') : header;
    const reason = scanPayload(payload, depth + 1, budget) ?? charsetUserinfo(mimeHeader, payload, bytes, depth + 1, budget);
    if (reason !== undefined || toEnd) {
      return reason;
    }
  }
  return undefined;
}

/**
 * The bytes a browser reads from the data: URL body `body` (not base64): its UTF-8 encoding, as the URL parser
 * percent-encodes a non-ASCII character as UTF-8, with each `%XX` then decoded to the byte it names.
 * @param {string} body
 */
function bodyBytes(body) {
  const utf8 = Buffer.from(body, 'utf8');
  const bytes = Buffer.alloc(utf8.length);
  let length = 0;
  for (let i = 0; i < utf8.length; i += 1) {
    const high = utf8[i] === 0x25 ? hexDigit(utf8[i + 1]) : -1;
    const low = high === -1 ? -1 : hexDigit(utf8[i + 2]);
    if (low === -1) {
      bytes[length] = utf8[i];
    } else {
      bytes[length] = high * 16 + low;
      i += 2;
    }
    length += 1;
  }
  return bytes.subarray(0, length);
}

/**
 * The value of the data: header `header`'s first `charset` parameter, or undefined. The parameters after the type are
 * read as MIME Sniffing's "parse a MIME type" reads them: `;`-separated, each a name (leading HTTP whitespace skipped,
 * compared case-insensitively) and, after `=`, a value that is either a quoted string, backslash escapes decoded and
 * anything after its closing quote up to the next `;` ignored, or the text up to the next `;`, trailing HTTP whitespace
 * stripped and skipped if empty. A parameter whose value has a character outside PARAMETER_VALUE is no parameter, so a
 * later charset counts. A `charset=` inside another parameter's quoted value is part of that value. The type itself is
 * not judged: a browser that refuses it reads the payload as US-ASCII, which the Latin-1 reading covers.
 * @param {string} header the data: URL up to its first comma
 * @returns {string | undefined}
 */
function declaredCharset(header) {
  const nextSemicolon = (from) => {
    const found = header.indexOf(';', from);
    return found === -1 ? header.length : found;
  };
  let i = header.indexOf(';');
  if (i === -1) {
    return undefined;
  }
  while (i < header.length) {
    i += 1; // past the `;`
    while (i < header.length && HTTP_WHITESPACE.test(header[i])) i += 1;
    const nameStart = i;
    while (i < header.length && header[i] !== ';' && header[i] !== '=') i += 1;
    const name = header.slice(nameStart, i);
    if (header[i] !== '=') {
      continue; // a name with no value, at a `;` or the end
    }
    i += 1; // past the `=`
    let value;
    if (header[i] === '"') {
      value = '';
      for (i += 1; i < header.length; i += 1) {
        if (header[i] === '"') {
          break;
        }
        if (header[i] === '\\' && i + 1 < header.length) {
          i += 1;
        }
        value += header[i];
      }
      i = nextSemicolon(i);
    } else {
      const end = nextSemicolon(i);
      value = trimEnd(header.slice(i, end), HTTP_WHITESPACE);
      i = end;
      if (value === '') {
        continue;
      }
    }
    if (/^charset$/i.test(name) && PARAMETER_VALUE.test(value)) {
      return value;
    }
  }
  return undefined;
}

// Index-based trims: a `[...]+$` regex retries from every position of an interior whitespace run (quadratic time).
function trimStart(text, whitespace) {
  let start = 0;
  while (start < text.length && whitespace.test(text[start])) start += 1;
  return text.slice(start);
}

function trimEnd(text, whitespace) {
  let end = text.length;
  while (end > 0 && whitespace.test(text[end - 1])) end -= 1;
  return text.slice(0, end);
}

/**
 * The encodings a browser may decode the bytes of the data: payload `payload` with, besides the Latin-1 reading the
 * scan makes: the charset its header `header` declares (declaredCharset), its label trimmed of leading and trailing ASCII
 * whitespace only, as the Encoding spec's "get an encoding" trims it, unless us-ascii or utf-8, which read every ASCII
 * byte as Latin-1 does and so spell no URL it misses; and the UTF-16 a byte order mark at its start selects, which an
 * HTML, CSS or XML decoder sniffs before any declared charset.
 * @returns {Set<string>} the labels, as TextDecoder takes them
 */
function payloadEncodings(header, payload) {
  const labels = new Set();
  const label = trimEnd(trimStart(declaredCharset(header) ?? '', ASCII_WHITESPACE), ASCII_WHITESPACE);
  const name = label.toLowerCase();
  if (name !== '' && name !== 'us-ascii' && name !== 'utf-8') {
    labels.add(label);
  }
  if (payload.startsWith('\xFE\xFF')) {
    labels.add('utf-16be');
  } else if (payload.startsWith('\xFF\xFE')) {
    labels.add('utf-16le');
  }
  return labels;
}

/**
 * The reason the data: payload `payload`, at `depth`, is refused when read in another encoding (payloadEncodings), or
 * undefined. Its bytes (from `bytes`, built only if an encoding applies) are decoded with TextDecoder, replacing what an
 * encoding cannot decode as a browser does, and the text is scanned as the payload is (scanPayload) unless it is the
 * Latin-1 reading itself. Each reading is charged its bytes, an upper bound on the text TextDecoder makes from them,
 * before it is decoded. A label TextDecoder does not know (`utf-7`, a misspelling) refuses a payload that is not empty,
 * unscanned: it cannot be read as the browser reads it.
 */
function charsetUserinfo(header, payload, bytes, depth, budget) {
  if (payload === '') {
    return undefined;
  }
  let data;
  for (const label of payloadEncodings(header, payload)) {
    let decoder;
    try {
      decoder = new TextDecoder(label);
    } catch {
      return CHARSET_UNKNOWN;
    }
    data ??= bytes();
    if (!budget.take(data.length)) {
      return DATA_BOUND;
    }
    const text = decoder.decode(data);
    const reason = text === payload ? undefined : scanPayload(text, depth, budget);
    if (reason !== undefined) {
      return reason;
    }
  }
  return undefined;
}

/**
 * The reason a decoded data: payload, at `depth`, is refused, or undefined: as text (scan), then as an HTML document
 * (htmlUserinfo), whatever its media type: a browser decodes the character references of an HTML or SVG payload's
 * attributes (`<img src="https://u&#64;host/">`), which the text does not spell. Its attributes are read at the same
 * level, as they are the payload, read another way; a srcdoc or data: URL in them is a level deeper.
 */
const scanPayload = (payload, depth, budget) => scan(payload, depth, true, budget) ?? htmlUserinfo(payload, depth, true, budget);

/**
 * The reason `text` is refused, or undefined: the text itself, its data: URLs decoded (scanText), then each CSS url and
 * CSS string in it read as CSS (cssUrls, which decodes CSS escapes such as `\40 ` for `@`). The first pass has read
 * every data: URL of the text as written, a url()'s among them, and a CSS value differs from what it read only by a
 * CSS escape, so the data: URLs of a CSS value are decoded (and charged) again only when the text holds a `\`: a
 * url() data: payload counts once against the budget, and `url(d\61ta:...)` is still decoded.
 */
function scan(text, depth, data, budget) {
  const reason = scanText(text, depth, data, budget);
  if (reason !== undefined) {
    return reason;
  }
  const escaped = text.includes('\\');
  for (const { value } of cssUrls(text)) {
    const cssReason = scanText(value, depth, data, budget, escaped);
    if (cssReason !== undefined) {
      return cssReason;
    }
  }
  return undefined;
}

/**
 * Whether `html` is parsed as the HTML document it is: it holds a tag or a character reference. Without either, it has
 * no attribute and nothing to decode, so its text, which the caller has scanned, is all there is.
 */
const hasMarkup = (html) => html.includes('<') || html.includes('&');

/**
 * The reason the HTML document `html`, at `depth`, is refused, or undefined: the first of its attributes, read as the
 * parser gives them (character references decoded), that valueReason refuses. Each attribute is scanned alone, since
 * the text and CSS scans of the whole document can read across attribute boundaries (a `/*` in its text opens a CSS
 * comment that hides a later `style`'s URL). Only a document that holds markup (hasMarkup) is parsed.
 */
function htmlUserinfo(html, depth, data, budget) {
  if (!hasMarkup(html)) {
    return undefined;
  }
  for (const element of rawElements(parse(html))) {
    for (const { name, prefix, value } of element.attrs) {
      const reason = valueReason(prefix === undefined ? name : `${prefix}:${name}`, value, depth, data, budget);
      if (reason !== undefined) {
        return reason;
      }
    }
  }
  return undefined;
}

/**
 * The reason the value of the attribute `written`, at `depth`, is refused, or undefined: as text (scan), and, for a
 * `srcdoc` (any case), as the HTML document a browser loads from it, a level deeper, its own character references
 * decoded once more (htmlUserinfo); one that would be read past MAX_DEPTH is refused unscanned.
 */
function valueReason(written, value, depth, data, budget) {
  const reason = scan(value, depth, data, budget);
  if (reason !== undefined || written.toLowerCase() !== SRCDOC_ATTRIBUTE || !hasMarkup(value)) {
    return reason;
  }
  return depth === MAX_DEPTH ? HTML_BOUND : htmlUserinfo(value, depth + 1, data, budget);
}

/**
 * Why `text` would be refused as an attribute value, as the rest of a sentence (`<attribute> attribute <reason>`), or
 * undefined: it, or a CSS url or string in it, holds a URL with userinfo (containsUserinfoUrl); or a data: payload in
 * either does, at any depth, read as text and, when it holds a tag or a character reference, as HTML; or its data: payloads come
 * to more than 1 MiB in all, or nest more than 4 deep, which fails closed. The reason is fixed: it never quotes the text.
 * @param {string} text
 */
export function textUserinfo(text) {
  return scan(text, 0, false, new Budget());
}

/** Expressive Code's generated attribute (case-insensitive): a code block, its lines joined by DEL. */
const CODE_ATTRIBUTE = 'data-code';
const CODE_LINE_SEPARATOR = '\u007F';
/** An attribute whose value is an HTML document a browser loads (on an <iframe>; judged on any element). */
const SRCDOC_ATTRIBUTE = 'srcdoc';

/**
 * The reason the value of the attribute `written` is refused (valueReason), or undefined. With `codeLines`, the value
 * of `data-code`, and of no other attribute, is read line by line: Expressive Code's copy button stores a code block
 * there with its lines joined by DEL, and a URL on one line (`"system":"http://loinc.org"`) must not read as one
 * authority with a later line's `"@`, which ends a PowerShell here-string. Each line goes through the same scan as any
 * value (the URL search, the CSS pass, data: decoding), and the lines share one decoding budget, as one attribute.
 * The caller sets `codeLines` only for an element Expressive Code generated, so a hand-written `data-code` is read
 * whole, like any other value.
 *
 * The limit: a line is judged alone, so a URL deliberately split across DEL-joined lines (`x https://u` | `:p@host/`) is
 * not read as one URL; and a line's own control characters other than DEL are read by the normal scan, as in any value.
 * Everywhere else a DEL or C0 control is no boundary: `title="x https://u<DEL>:p@host/"` is refused, as a browser percent-encodes the control
 * into the userinfo.
 */
function valueUserinfo(written, value, codeLines) {
  const budget = new Budget();
  if (!codeLines || written.toLowerCase() !== CODE_ATTRIBUTE) {
    return valueReason(written, value, 0, false, budget);
  }
  for (const line of value.split(CODE_LINE_SEPARATOR)) {
    const reason = scan(line, 0, false, budget);
    if (reason !== undefined) {
      return reason;
    }
  }
  return undefined;
}

// The scan reads the HTML parser's own tree (parse5, which hast is built from), not hast: hast coerces attributes into
// properties, splitting a list attribute (`class`, `ping`) into tokens and mapping names it knows alike (`arialabel`,
// `aria-label`) to one property, keeping one value. parse5 keeps every attribute as written: its name lowercased by
// the tokenizer (or adjusted in SVG and MathML) and its value entity-decoded. With source positions, so a check can
// say where an element starts; a parser-supplied element (an implied <html> or <body>, which a stray tag's
// attributes are merged onto) has none.
const PARSE_OPTIONS = { sourceCodeLocationInfo: true };

/** The parse5 tree of `html` as a page: a stray <html>, <head> or <body> tag's attributes land on the page's own element. */
export const parseRawDocument = (html) => parse(html, PARSE_OPTIONS);

/** The parse5 tree of `html` as a fragment, in a <template> context, which keeps elements a page would move or drop. */
export const parseRawFragment = (html) => parseFragment(html, PARSE_OPTIONS);

/**
 * Every element of the parse5 tree `root`, in document order, <template> content included (it lives in `content`, not
 * `childNodes`, and cloned into the page it is live). Walked with a stack, not recursion, so no nesting depth fails it.
 * @param {import('parse5').DefaultTreeAdapterMap['parentNode']} root
 * @returns {Generator<import('parse5').DefaultTreeAdapterMap['element']>}
 */
export function* rawElements(root) {
  for (const [element] of rawElementsWithin(root, undefined, () => undefined)) {
    yield element;
  }
}

/**
 * Every element of the parse5 tree `root`, walked as rawElements walks it, with the state its ancestors give it, so a
 * question about an element's ancestors costs nothing per element. `root` has `initial`; each node's children have
 * `inherit(node, state)` of its own. A <template>'s content has `initial` again: it has no parent element.
 * @template State
 * @param {import('parse5').DefaultTreeAdapterMap['parentNode']} root
 * @param {State} initial
 * @param {(node: import('parse5').DefaultTreeAdapterMap['parentNode'], state: State) => State} inherit
 * @returns {Generator<[import('parse5').DefaultTreeAdapterMap['element'], State]>}
 */
export function* rawElementsWithin(root, initial, inherit) {
  const pending = [[root, initial]];
  while (pending.length > 0) {
    const [node, state] = pending.pop();
    if (node.attrs !== undefined) {
      yield [node, state];
    }
    if (node.content) {
      pending.push([node.content, initial]);
    }
    const children = node.childNodes ?? [];
    if (children.length > 0) {
      const childState = inherit(node, state);
      for (let i = children.length - 1; i >= 0; i -= 1) {
        pending.push([children[i], childState]);
      }
    }
  }
}

/**
 * Every attribute of the parse5 element `element` whose value is refused (valueUserinfo), in order, named as the
 * parser names it (`xlink:href` for a prefixed SVG attribute); a name that is not printable is given by a fixed phrase.
 * @param {import('parse5').DefaultTreeAdapterMap['element']} element
 * @param {{ codeLines?: boolean }} [options] `codeLines`: the element is Expressive Code's copy button, so its
 *   `data-code` holds a code block's lines joined by DEL and is judged line by line; false by default
 * @returns {{ attribute: string, reason: string }[]}
 */
export function attributeUserinfo(element, { codeLines = false } = {}) {
  return element.attrs.flatMap(({ name, prefix, value }) => {
    const written = prefix === undefined ? name : `${prefix}:${name}`;
    const reason = valueUserinfo(written, value, codeLines);
    if (reason === undefined) {
      return [];
    }
    return [{ attribute: PRINTABLE_NAME.test(written) ? written : '(unprintable name)', reason }];
  });
}
