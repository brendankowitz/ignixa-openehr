import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { containsUserinfoUrl, hasUserinfo } from './url-userinfo.mjs';

describe('hasUserinfo', () => {
  it('finds userinfo in a canonical http(s) URL, empty userinfo included', () => {
    for (const url of ['https://user@example.org/', 'HTTP://user:pw@example.org/x', 'https://@example.org/', 'https://:@example.org/', 'http://a@b@example.org/']) {
      assert.equal(hasUserinfo(url), true, url);
    }
  });

  // The URL parser skips any run of `/` and `\` after an http(s) scheme, none included.
  it('finds userinfo after a non-canonical run of slashes and backslashes', () => {
    for (const url of ['https:///user@example.org/', 'https:\\\\user@example.org/', 'https:/user@example.org/', 'https:user@example.org/', 'HTTPS:\\/\\user:pw@example.org/x', 'http:////@example.org/', 'https:/\\@example.org/']) {
      assert.equal(hasUserinfo(url), true, url);
    }
  });

  it('reads a reference that starts with two slashes or backslashes as https', () => {
    for (const url of ['//user@example.org/', '///user@example.org/', '/\\user@example.org/', '\\\\@example.org/']) {
      assert.equal(hasUserinfo(url), true, url);
    }
  });

  it('reads the URL after what the parser drops: surrounding C0 and spaces, and tabs and line breaks inside', () => {
    for (const url of [' https:///user@example.org/', 'https://\tuser@example.org/', 'ht\ntps://user@example.org/', '\x01//user@example.org/ ']) {
      assert.equal(hasUserinfo(url), true, JSON.stringify(url));
    }
  });

  it('finds none for an @ after the authority, however the slashes are written', () => {
    for (const url of ['https://example.org/@user?by=a@b#c@d', 'https:///example.org/@x', 'https:\\\\example.org\\@x', '//example.org/@x', 'https://example.org?a@b', 'https://example.org#a@b']) {
      assert.equal(hasUserinfo(url), false, url);
    }
  });

  // A trailing-run regex retries at every position of an interior run, which is quadratic in its length.
  it('trims in linear time: a long interior run of spaces and C0 controls with nothing to trim is quick', () => {
    const run = ' \x01'.repeat(50_000);
    const started = performance.now();
    assert.equal(hasUserinfo(`https://example.org/a${run}b`), false);
    assert.equal(hasUserinfo(`https://user${run}x@example.org/`), true);
    assert.ok(performance.now() - started < 500, `took ${Math.round(performance.now() - started)} ms`);
  });

  it('does not judge other schemes or relative references', () => {
    for (const url of ['mailto:a@b.c', 'ftp://user@example.org/', 'docs/a@b.md', '/docs/a@b.md', '\\docs\\a@b.md', '#a@b', '?q=a@b', 'a@b.c']) {
      assert.equal(hasUserinfo(url), false, url);
    }
  });
});

describe('containsUserinfoUrl', () => {
  // Every spelling hasUserinfo refuses is refused anywhere in a text, not only at its start.
  it('finds every spelling hasUserinfo refuses, at the start of the text or inside it', () => {
    const urls = [
      'https://user@example.org/',
      'HTTP://user:pw@example.org/x',
      'https://@example.org/',
      'https:///user@example.org/',
      'https:\\\\user@example.org/',
      'https:user@example.org/',
      'https:/\\@example.org/',
      '//user@example.org/',
      '/\\user@example.org/',
      '\\\\@example.org/',
      'ht\ntps://user@example.org/',
      'https://\tuser@example.org/',
      'https://a b@example.org/',
    ];
    for (const url of urls) {
      assert.equal(hasUserinfo(url), true, JSON.stringify(url));
      for (const text of [url, `<img src='${url}'>`, `see ${url} and more`, `x:url(${url})`]) {
        assert.equal(containsUserinfoUrl(text), true, JSON.stringify(text));
      }
    }
  });

  it('finds none for an @ after the host, another scheme, or an @ with no URL before it', () => {
    const texts = [
      'Contact a@b',
      'mailto:a@b',
      'see https://example.org/a@b',
      'https://example.org?a@b https://example.org#c@d',
      'ftp:user@example.org',
      '<img src="/docs/a@b.png"> //example.org/@x',
      '',
    ];
    for (const text of texts) {
      assert.equal(containsUserinfoUrl(text), false, JSON.stringify(text));
    }
  });

  // Prose that reads as a URL with userinfo is refused too: the scan fails closed.
  it('refuses prose that reads as a URL with userinfo', () => {
    assert.equal(containsUserinfoUrl('write //user@host to log in'), true);
  });

  // Expressive Code's copy button stores a code block in `data-code`, its lines joined by U+007F (DEL), not a newline.
  // The PowerShell block of the getting-started guide holds `"system":"http://loinc.org"` on one line and a here-string
  // terminator `"@` on a later one: the `@` is on another line, not in the authority of the URL.
  describe('an authority ends at DEL and at every C0 control', () => {
    const DEL = '\u007F';
    const SNIPPET = ['$body = @"', '{"system":"http://loinc.org","code":"1234-5"}', '"@', 'Invoke-RestMethod -Body $body'].join(DEL);

    it('finds no userinfo in lines joined by DEL, one of them a URL and a later one a `"@`', () => {
      assert.equal(containsUserinfoUrl(SNIPPET), false);
    });

    it('ends the authority at each C0 control that is not dropped first, and at DEL', () => {
      for (let code = 0x00; code <= 0x1f; code += 1) {
        const control = String.fromCharCode(code);
        const dropped = code === 0x09 || code === 0x0a || code === 0x0d; // tab, LF, CR: removed before the scan, as a URL parser does
        assert.equal(containsUserinfoUrl(`https://example.org${control}x@y`), dropped, `U+${code.toString(16).padStart(4, '0')}`);
        assert.equal(containsUserinfoUrl(`//example.org${control}x@y`), dropped, `U+${code.toString(16).padStart(4, '0')}`);
      }
      assert.equal(containsUserinfoUrl(`https://example.org${DEL}x@y`), false);
    });

    // WHATWG ends an authority at `/`, `\`, `?` and `#` only: a space, `"`, `<` and `>` are percent-encoded into the
    // userinfo, so a URL that holds one before its `@` still has userinfo, and these are no boundary.
    it('does not end the authority at a space, a quote or an angle bracket', () => {
      for (const separator of [' ', '"', '<', '>']) {
        assert.equal(containsUserinfoUrl(`https://a${separator}b@example.org/`), true, JSON.stringify(separator));
      }
    });

    it('still finds real userinfo on a code line, alone or among DEL-joined lines', () => {
      assert.equal(containsUserinfoUrl('Invoke-RestMethod https://user:pw@host/'), true);
      assert.equal(containsUserinfoUrl(['$body = @"', 'curl https://user:pw@host/path', '"@'].join(DEL)), true);
      assert.equal(containsUserinfoUrl(['"@', 'curl https://user:pw@host/path'].join(DEL)), true);
    });
  });

  // A slash run or a scheme at every position must not rescan the rest of the text from each of them.
  it('scans in linear time: 200k slashes, schemes and authorities with nothing to find are quick', () => {
    const texts = ['/'.repeat(200_000), '/\\'.repeat(100_000), 'http:'.repeat(40_000), `//${'a'.repeat(200_000)}`, `${'//a'.repeat(66_000)}@`, 'https:'.repeat(33_000)];
    const started = performance.now();
    for (const text of texts) {
      assert.equal(containsUserinfoUrl(text), text.endsWith('@'));
    }
    assert.ok(performance.now() - started < 500, `took ${Math.round(performance.now() - started)} ms`);
  });
});
