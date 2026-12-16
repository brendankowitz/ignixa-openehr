// Whether a URL carries userinfo, as a browser reads it. Shared by the sync (Markdown destinations and raw HTML
// attributes) and the Conformance page (named-exception references), so all three refuse the same spellings; and, as
// containsUserinfoUrl, by the fail-closed scan of every attribute (scripts/attribute-userinfo.mjs) for such a URL anywhere in a text.

// What the URL parser drops before it parses: leading and trailing C0 controls and spaces, and every tab and line break.
// Trimmed by index: a trailing-run regex retries at each position of an interior run, which is quadratic in its length.
const stripAsUrlParser = (value) => {
  const dropped = (at) => value.charCodeAt(at) <= 0x20;
  let start = 0;
  let end = value.length;
  while (start < end && dropped(start)) start += 1;
  while (end > start && dropped(end - 1)) end -= 1;
  return value.slice(start, end).replace(/[\t\n\r]/g, '');
};
// A reference that starts with two `/` or `\`, in any mix, is scheme-relative: on GitHub and on the site it is https.
const SCHEME_RELATIVE = /^[/\\]{2}/;
// The authority of an http(s) URL as the parser reads it: after any run of `/` and `\` (none included: `https:host` is
// `https://host/`), up to the next `/`, `\`, `?` or `#`.
const HTTP_AUTHORITY = /^https?:[/\\]*([^/\\?#]*)/i;

/**
 * Whether `value`, read as a browser on an https page reads it, is an http(s) URL with userinfo: its parsed username or
 * password is not empty, or its raw authority holds an `@` (an empty userinfo, as in `https://@host/`, parses to
 * neither). The authority is found as the parser finds it, so `https:///user@host/`, `https:\\user@host/`,
 * `https:user@host/` and the scheme-relative `///user@host/` or `/\user@host/` all count. Other schemes are not judged.
 * @param {string} value a URL or reference, as written
 */
export function hasUserinfo(value) {
  const input = stripAsUrlParser(value);
  const absolute = SCHEME_RELATIVE.test(input) ? `https:${input}` : input;
  const authority = HTTP_AUTHORITY.exec(absolute)?.[1];
  if (authority === undefined) {
    return false;
  }
  const url = URL.parse(absolute);
  return authority.includes('@') || (url !== null && (url.username !== '' || url.password !== ''));
}

const isSlash = (code) => code === 0x2f || code === 0x5c; // `/` or `\`
// Where an authority ends in a text: `/`, `\`, `?` or `#`, as WHATWG ends it; and DEL or a C0 control, which it does
// not, since a browser percent-encodes one into the userinfo. Text holds more than one URL, though, and code joins its
// lines with DEL (Expressive Code's `data-code`) where a here-string closes with `"@`: reading across the line would flag
// that `@`. A control is no URL character, so it ends the authority of the URL before it, and a URL with a control in its
// userinfo is judged as a whole by the caller (hasUserinfo, which has no boundary). A space, `"`, `<` and `>` are not
// boundaries: WHATWG percent-encodes them into the userinfo too, and prose such as `https://a b@host/` must still fail.
const ends = (code) => isSlash(code) || code === 0x3f || code === 0x23 || code <= 0x1f || code === 0x7f;
const SCHEME_AT = /https?:/iy;

/**
 * Whether any substring of `text` is a URL hasUserinfo refuses: wherever `http:` or `https:` (any case), or two `/` or
 * `\` in any mix, starts, the authority after the run of slashes that follows (up to the next `/`, `\`, `?`, `#`, DEL or
 * C0 control) holds an `@`. Tabs and line breaks are dropped first, as the URL parser drops them. Text is not parsed, so prose that
 * reads as such a URL (`//user@host`) is refused too; an `@` after the host (`https://example.org/a@b`) or in another
 * scheme (`mailto:a@b`) is not. Linear in the length of `text`.
 * @param {string} text any text: an attribute value, a CSS value, a decoded data: payload
 */
export function containsUserinfoUrl(text) {
  const input = text.replace(/[\t\n\r]/g, '');
  const length = input.length;
  // atBeforeEnd[i]: an `@` comes at or after i, before the next authority end. Built backwards, so each candidate's
  // authority is judged in constant time, however many candidates share it (`/////...`, `https:https:...`).
  const atBeforeEnd = new Uint8Array(length + 1);
  for (let i = length - 1; i >= 0; i -= 1) {
    const code = input.charCodeAt(i);
    atBeforeEnd[i] = code === 0x40 ? 1 : ends(code) ? 0 : atBeforeEnd[i + 1];
  }
  // The first index at or after `from` past its run of slashes: where the authority starts.
  const pastSlashes = (from) => {
    let at = from;
    while (at < length && isSlash(input.charCodeAt(at))) at += 1;
    return at;
  };
  let i = 0;
  while (i < length) {
    if (isSlash(input.charCodeAt(i))) {
      const runEnd = pastSlashes(i);
      if (runEnd - i >= 2 && atBeforeEnd[runEnd] === 1) {
        return true;
      }
      i = runEnd; // every two-slash start in the run shares this authority
      continue;
    }
    SCHEME_AT.lastIndex = i;
    const scheme = SCHEME_AT.exec(input);
    if (scheme !== null) {
      if (atBeforeEnd[pastSlashes(i + scheme[0].length)] === 1) {
        return true;
      }
      i += scheme[0].length; // a slash run after it is walked once more, by the branch above: still linear
      continue;
    }
    i += 1;
  }
  return false;
}
