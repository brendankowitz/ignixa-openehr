// Whether a URL carries userinfo, as a browser reads it. Shared by the sync (Markdown destinations and raw HTML
// attributes) and the Conformance page (named-exception references), so all three refuse the same spellings.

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
