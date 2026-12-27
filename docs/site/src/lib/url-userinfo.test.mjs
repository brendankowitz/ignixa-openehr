import assert from 'node:assert/strict';
import { assertLinear } from '../../scripts/assert-linear.mjs';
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
    // URL.parse percent-encodes both characters. Keep both timed arms below V8's large-object boundary.
    assertLinear((size) => {
      const spaces = ' \x01'.repeat(size);
      const path = `https://example.org/a${spaces}b`;
      const authority = `https://user${spaces}x@example.org/`;
      return () => {
        hasUserinfo(path);
        hasUserinfo(authority);
      };
    }, 20_000, 'interior URL whitespace');
    const run = ' \x01'.repeat(50_000);
    assert.equal(hasUserinfo(`https://example.org/a${run}b`), false);
    assert.equal(hasUserinfo(`https://user${run}x@example.org/`), true);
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

  // WHATWG ends an authority at `/`, `\`, `?` and `#` only. A DEL, a C0 control (tab, LF and CR are dropped first, as a
  // URL parser drops them), a space, `"`, `<` and `>` are percent-encoded into the userinfo, so a URL that holds one
  // before its `@` still has userinfo, and none is a boundary. The scanner has no exception for code that joins its lines
  // with DEL (Expressive Code's `data-code`): the attribute scan splits those (scripts/attribute-userinfo.test.mjs).
  describe('an authority ends at `/`, `\\`, `?` and `#` only', () => {
    const DEL = '\u007F';

    it('does not end the authority at DEL or at any C0 control, whether before the `@` or inside a larger text', () => {
      for (let code = 0x00; code <= 0x1f; code += 1) {
        const control = String.fromCharCode(code);
        assert.equal(containsUserinfoUrl(`x https://u${control}:p@host/`), true, `U+${code.toString(16).padStart(4, '0')}`);
        assert.equal(containsUserinfoUrl(`x //u${control}:p@host/`), true, `U+${code.toString(16).padStart(4, '0')}`);
      }
      assert.equal(containsUserinfoUrl(`x https://u${DEL}:p@host/`), true);
      assert.equal(containsUserinfoUrl(`https://example.org${DEL}x@y`), true);
    });

    it('does not end the authority at a space, a quote or an angle bracket', () => {
      for (const separator of [' ', '"', '<', '>']) {
        assert.equal(containsUserinfoUrl(`https://a${separator}b@example.org/`), true, JSON.stringify(separator));
      }
    });

    it('ends it at `/`, `\\`, `?` and `#`', () => {
      for (const end of ['/', '\\', '?', '#']) {
        assert.equal(containsUserinfoUrl(`https://example.org${end}x@y`), false, JSON.stringify(end));
      }
    });
  });

  // A slash run or a scheme at every position must not rescan the rest of the text from each of them.
  it('scans in linear time: 200k slashes, schemes and authorities with nothing to find are quick', () => {
    const textFor = [
      (size) => '/'.repeat(size),
      (size) => '/\\'.repeat(size / 2),
      (size) => 'http:'.repeat(size / 5),
      (size) => `//${'a'.repeat(size)}`,
      (size) => `${'//a'.repeat(size / 3)}@`,
      (size) => 'https:'.repeat(size / 6),
    ];
    for (const [index, makeText] of textFor.entries()) {
      // A rescan from every slash makes even one 200k scan costly; keep that size for correctness only.
      const timingSize = index < 2 ? 100_000 : 200_000;
      assertLinear((size) => {
        const input = makeText(size);
        return () => containsUserinfoUrl(input);
      }, timingSize, `URL scan case ${index + 1}`);
      const text = makeText(200_000);
      assert.equal(containsUserinfoUrl(text), text.endsWith('@'));
    }
  });
});
