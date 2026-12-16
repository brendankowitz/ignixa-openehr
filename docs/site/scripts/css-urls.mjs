// The values a CSS text may load as URLs, read as the CSS Syntax Level 3 tokenizer reads it
// (https://www.w3.org/TR/css-syntax-3/#tokenization). Only the tokens that can hold or hide one are built: comments,
// strings, url tokens and the ident-like tokens (with the hash, at-keyword, dimension and CDO/CDC tokens that decide
// where an ident starts). Any other code point starts a token that can hold no URL, so it is stepped over.

const isDigit = (c) => /^[0-9]$/.test(c);
const isHexDigit = (c) => /^[0-9a-f]$/i.test(c);
// A non-ASCII ident code point is one of these ranges (https://www.w3.org/TR/css-syntax-3/#non-ascii-ident-code-point),
// not every code point >= U+0080: U+00A0 and U+2028, for one, are delimiters. The input is read by UTF-16 unit and is
// well formed, so a surrogate unit belongs to a pair for a code point >= U+10000, which is in the set.
const isNonAsciiIdentCodePoint = (c) => {
  const code = c.charCodeAt(0);
  return (
    code === 0xb7 ||
    (code >= 0xc0 && code <= 0xd6) ||
    (code >= 0xd8 && code <= 0xf6) ||
    (code >= 0xf8 && code <= 0x37d) ||
    (code >= 0x37f && code <= 0x1fff) ||
    code === 0x200c ||
    code === 0x200d ||
    code === 0x203f ||
    code === 0x2040 ||
    (code >= 0x2070 && code <= 0x218f) ||
    (code >= 0x2c00 && code <= 0x2fef) ||
    (code >= 0x3001 && code <= 0xd7ff) ||
    (code >= 0xd800 && code <= 0xdfff) ||
    (code >= 0xf900 && code <= 0xfdcf) ||
    (code >= 0xfdf0 && code <= 0xfffd)
  );
};
const isIdentStart = (c) => /^[a-z_]$/i.test(c) || isNonAsciiIdentCodePoint(c);
const isIdentCodePoint = (c) => isIdentStart(c) || isDigit(c) || c === '-';
const isWhitespace = (c) => c === '\n' || c === '\t' || c === ' ';
const isNonPrintable = (c) => /^[\0-\x08\x0b\x0e-\x1f\x7f]$/.test(c);
// `''` stands for the end of the input. As in the spec, a `\` at the end is a valid escape, which decodes to U+FFFD.
const isValidEscape = (first, second) => first === '\\' && second !== '\n';
const startsIdentSequence = (first, second, third) =>
  first === '-' ? isIdentStart(second) || second === '-' || isValidEscape(second, third) : isIdentStart(first) || isValidEscape(first, second);
const startsNumber = (first, second, third) =>
  first === '+' || first === '-' ? isDigit(second) || (second === '.' && isDigit(third)) : first === '.' ? isDigit(second) : isDigit(first);

/**
 * `css` as the tokenizer reads it, after the spec's preprocessing: CR LF, CR and FF become LF; NUL and lone surrogates
 * become U+FFFD. The offsets cssUrls gives index this text.
 * @param {string} css
 */
export const preprocessCss = (css) => css.toWellFormed().replace(/\r\n?|\f/g, '\n').replace(/\0/g, '\uFFFD');

/** The functions that load a string argument as a URL (besides `url(`), as their names read lowercased. */
const LOADING_FUNCTIONS = new Set(['image-set', '-webkit-image-set', 'src']);

/**
 * Every value in `css` that a browser may load as a URL, in order, CSS escapes decoded, failing closed: anything a
 * string can carry is collected, since image-set(), -webkit-image-set(), src() and @import load a string argument.
 * - kind `url`: the value of every url token (`url(a.png)`), every string that is the first argument of a `url(`
 *   function (`url("a.png")`, `url( 'a.png' )`), every string that is a direct argument of an `image-set(`,
 *   `-webkit-image-set(` or `src(` function (`image-set("a.png" 1x)`, not the `"image/png"` of a `type()` inside it),
 *   and every string that is the first token after `@import` (whitespace and comments aside): each is a URL the browser
 *   loads. The function and at-keyword names are matched as CSS matches them, after their escapes are decoded and in
 *   any case, so `URL(`, `\75 rl(`, `IMAGE-SET(` and `@IMPORT` count.
 * - kind `string`: every other string token, prose that loads nothing (`content: "url(a.png)"`, `font-family: "Segoe
 *   UI"`), so a caller judges it only for what no string in the docs should hold (userinfo, say), never as a relative URL.
 * Which function a string sits directly in is read from a stack of the functions and `(` blocks open at it: a `)` closes
 * the innermost (one with none open is ignored), and one the end of the input leaves open stays open, as the CSS parser
 * reads them. Comments are skipped, and a bad url (`url(a b)`) or bad string, which a browser drops, is not collected.
 * A url or string cut short by the end of the input counts as it stands. Each code point is consumed once, and each
 * open function pushed and popped once, so the scan is linear.
 * `offset` is where the value's token starts in preprocessCss(css): a url token or `url(` function at its name, a
 * string at its opening quote.
 * @param {string} css a style attribute's value, a <style> element's text or a stylesheet
 * @returns {{ value: string, kind: 'url' | 'string', offset: number }[]}
 */
export function cssUrls(css) {
  const input = preprocessCss(css);
  const found = [];
  let at = 0;
  // Set by an `@import` at-keyword, cleared by the next token other than whitespace or a comment.
  let afterImport = false;
  // The functions (by lowercased name) and `(` blocks (as '') open here, innermost last.
  const open = [];
  const peek = (offset = 0) => input[at + offset] ?? '';

  // After a `\` that starts a valid escape: 1-6 hex digits (and one whitespace after them), or any code point.
  const consumeEscapedCodePoint = () => {
    if (at >= input.length) {
      return '\uFFFD';
    }
    const first = input[at];
    at += 1;
    if (!isHexDigit(first)) {
      return first;
    }
    let hex = first;
    while (hex.length < 6 && isHexDigit(peek())) {
      hex += input[at];
      at += 1;
    }
    if (isWhitespace(peek())) at += 1;
    const code = Number.parseInt(hex, 16);
    return code === 0 || code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff) ? '\uFFFD' : String.fromCodePoint(code);
  };

  const consumeIdentSequence = () => {
    let name = '';
    for (;;) {
      if (isIdentCodePoint(peek())) {
        name += input[at];
        at += 1;
      } else if (isValidEscape(peek(), peek(1))) {
        at += 1;
        name += consumeEscapedCodePoint();
      } else {
        return name;
      }
    }
  };

  // After the opening quote: the string's value, or undefined for a bad string (a raw newline, left to be read next).
  const consumeString = (ending) => {
    let value = '';
    while (at < input.length) {
      const c = input[at];
      if (c === '\n') {
        return undefined;
      }
      at += 1;
      if (c === ending) {
        return value;
      }
      if (c !== '\\') {
        value += c;
      } else if (peek() === '\n') {
        at += 1; // an escaped newline continues the string
      } else if (at < input.length) {
        value += consumeEscapedCodePoint();
      }
    }
    return value;
  };

  // The rest of a bad url, up to and including its `)`, an escaped `)` stepped over: nothing in it is read again.
  const consumeBadUrlRemnants = () => {
    while (at < input.length) {
      const c = input[at];
      at += 1;
      if (c === ')') {
        return;
      }
      if (isValidEscape(c, peek())) {
        consumeEscapedCodePoint();
      }
    }
  };

  // After `url(` with no quote next: the url token's value, or undefined for a bad url.
  const consumeUrl = () => {
    while (isWhitespace(peek())) at += 1;
    let value = '';
    while (at < input.length) {
      const c = input[at];
      at += 1;
      if (c === ')') {
        return value;
      }
      if (isWhitespace(c)) {
        while (isWhitespace(peek())) at += 1;
        if (peek() === '') {
          return value;
        }
        if (peek() === ')') {
          at += 1;
          return value;
        }
        consumeBadUrlRemnants();
        return undefined;
      }
      if (c === '"' || c === "'" || c === '(' || isNonPrintable(c) || (c === '\\' && !isValidEscape(c, peek()))) {
        consumeBadUrlRemnants();
        return undefined;
      }
      value += c === '\\' ? consumeEscapedCodePoint() : c;
    }
    return value;
  };

  // An ident, a function, a url token or, for `url(` and a quote, the url function and its string argument; `start` is
  // where the ident starts. A function stays open (on `open`) until its `)`, which a url token or bad url consumes itself.
  const consumeIdentLike = (start) => {
    const name = consumeIdentSequence();
    if (peek() !== '(') {
      return;
    }
    at += 1;
    if (!/^url$/i.test(name)) {
      open.push(name.toLowerCase());
      return;
    }
    while (isWhitespace(peek()) && isWhitespace(peek(1))) at += 1;
    const quote = isWhitespace(peek()) ? peek(1) : peek();
    let value;
    if (quote === '"' || quote === "'") {
      at += isWhitespace(peek()) ? 2 : 1; // the whitespace before the string, if any, and its opening quote
      value = consumeString(quote);
      open.push('url');
    } else {
      value = consumeUrl();
    }
    if (value !== undefined) {
      found.push({ value, kind: 'url', offset: start });
    }
  };

  const consumeNumeric = () => {
    if (peek() === '+' || peek() === '-') at += 1;
    while (isDigit(peek())) at += 1;
    if (peek() === '.' && isDigit(peek(1))) {
      at += 1;
      while (isDigit(peek())) at += 1;
    }
    if ((peek() === 'e' || peek() === 'E') && (isDigit(peek(1)) || ((peek(1) === '+' || peek(1) === '-') && isDigit(peek(2))))) {
      at += 2;
      while (isDigit(peek())) at += 1;
    }
    if (startsIdentSequence(peek(), peek(1), peek(2))) {
      consumeIdentSequence(); // a dimension's unit
    } else if (peek() === '%') {
      at += 1;
    }
  };

  while (at < input.length) {
    if (input.startsWith('/*', at)) {
      const end = input.indexOf('*/', at + 2);
      at = end === -1 ? input.length : end + 2;
      continue;
    }
    const c = input[at];
    if (isWhitespace(c)) {
      at += 1; // whitespace, like a comment, leaves an @import waiting for its URL
      continue;
    }
    const isImportUrl = afterImport;
    afterImport = false;
    const start = at;
    if (c === '"' || c === "'") {
      at += 1;
      const value = consumeString(c);
      if (value !== undefined) {
        const loads = isImportUrl || LOADING_FUNCTIONS.has(open.at(-1));
        found.push({ value, kind: loads ? 'url' : 'string', offset: start });
      }
    } else if (c === '(') {
      at += 1;
      open.push(''); // a block, which loads nothing
    } else if (c === ')') {
      at += 1;
      open.pop();
    } else if (c === '#' && (isIdentCodePoint(peek(1)) || isValidEscape(peek(1), peek(2)))) {
      at += 1;
      consumeIdentSequence(); // a hash token
    } else if (c === '@' && startsIdentSequence(peek(1), peek(2), peek(3))) {
      at += 1;
      afterImport = /^import$/i.test(consumeIdentSequence()); // an at-keyword token
    } else if (c === '<' && input.startsWith('<!--', at)) {
      at += 4; // CDO
    } else if (c === '-' && input.startsWith('-->', at)) {
      at += 3; // CDC
    } else if (startsNumber(c, peek(1), peek(2))) {
      consumeNumeric();
    } else if (startsIdentSequence(c, peek(1), peek(2))) {
      consumeIdentLike(start);
    } else {
      at += 1;
    }
  }
  return found;
}
