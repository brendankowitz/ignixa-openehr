import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { cssUrls } from './css-urls.mjs';

// cssUrls reads CSS as the CSS Syntax Level 3 tokenizer does: it collects the value of each url token and of each string
// that is the first argument of a `url(` function, and nothing else.
describe('cssUrls', () => {
  it('finds every url(), quoted or not, in any case, with CSS escapes decoded', () => {
    const css = 'a{background:url(a.png)} b{mask:URL( "b c.svg" ) url(\'d\\\'e\')} c{x:url(https://u\\40 host/\\66) url(\\0)}';
    assert.deepEqual(cssUrls(css), ['a.png', 'b c.svg', "d'e", 'https://u@host/f', '\uFFFD']);
  });

  it('ignores a function whose name only ends in url, and text that is not a url() call', () => {
    assert.deepEqual(cssUrls('a{x:myurl(a.png); y:my-url(b); content:"url"} url (c)'), []);
  });

  it('reads a function name spelled with escapes as url', () => {
    assert.deepEqual(cssUrls('a{x:\\75 rl(img.png); y:u\\72 l("b.png"); z:\\55\\52\\4c(c.png)}'), ['img.png', 'b.png', 'c.png']);
  });

  it('finds url( in any case', () => {
    assert.deepEqual(cssUrls('a{x:URL(a.png); y:Url("b.png"); z:uRl( c.png )}'), ['a.png', 'b.png', 'c.png']);
  });

  it('never collects a string that is not the argument of url(), as it loads nothing', () => {
    assert.deepEqual(cssUrls('a::before{content:"url(img.png)"} b{content:\'url(x.png)\'} c{x:image-set("i.png" 1x)} @import "s.css";'), []);
  });

  it('reads a quoted url() argument as a string, whatever follows it in the function', () => {
    assert.deepEqual(cssUrls('a{x:url("https://example.org/i.png" /* note */)}'), ['https://example.org/i.png']);
  });

  it("skips whitespace around a quoted url() argument: url( 'x' )", () => {
    assert.deepEqual(cssUrls("a{x:url( 'x' ); y:url(\n\t \"y\"\n)}"), ['x', 'y']);
  });

  it('ignores a url() inside a comment, closed or not', () => {
    assert.deepEqual(cssUrls('/* url(a.png) */ b{x:url(b.png)} /* url("c.png") */ /* url(d.png)'), ['b.png']);
  });

  it('continues a quoted URL over a backslash and a newline, a form feed, CR or CR LF included', () => {
    for (const newline of ['\n', '\f', '\r', '\r\n']) {
      assert.deepEqual(cssUrls(`a{x:url("https://exa\\${newline}mple.org/i.png")}`), ['https://example.org/i.png'], JSON.stringify(newline));
    }
  });

  it('decodes an escaped @, with the whitespace after a hex escape dropped (CR LF as one)', () => {
    assert.deepEqual(cssUrls('a{x:url(https://u\\40 host/) y:url("https://v\\40\r\nhost/") z:url(https://w\\@host/)}'), ['https://u@host/', 'https://v@host/', 'https://w@host/']);
  });

  it('reads NUL as U+FFFD, and a quoted or unquoted URL cut by the end of the input as it stands', () => {
    assert.deepEqual(cssUrls('a{x:url(a\0b)}'), ['a\uFFFDb']);
    assert.deepEqual(cssUrls('a{x:url("https://u@host/'), ['https://u@host/']);
    assert.deepEqual(cssUrls('a{x:url(https://u@host/'), ['https://u@host/']);
  });

  it('collects nothing from a bad url or a bad string, and resumes after the bad url without restarting inside it', () => {
    assert.deepEqual(cssUrls('a{p:url(a b) q:url(c"d) r:url(e(f) s:url(g\\)h) t:url(ok)}'), ['g)h', 'ok']);
    assert.deepEqual(cssUrls('a{p:url(a b\\) url(c.png)) q:url(d.png)}'), ['d.png']);
    assert.deepEqual(cssUrls('a{p:url("a\nb")}'), []);
    assert.deepEqual(cssUrls('a{q:url(c\\\nd) r:url(e.png)}'), ['e.png']);
  });

  it('does not read url( that is part of a hash, an at-keyword, a dimension or a longer name', () => {
    assert.deepEqual(cssUrls('#url(a) @url(b) 5url(c) 1e3url(d) --url(e) -url(f) \\--url(g) <!--url(h.png)-->'), ['h.png']);
  });

  // Only the non-ASCII code points CSS Syntax Level 3 lists are ident code points
  // (https://www.w3.org/TR/css-syntax-3/#non-ascii-ident-code-point); any other is a delimiter that ends an ident.
  describe('non-ASCII ident code points', () => {
    it('treats U+00A0 before url( as a delimiter, so the URL is found', () => {
      assert.deepEqual(cssUrls('a{x:\u00A0url(img.png)}'), ['img.png']);
    });

    it('treats U+00E9 before url( as part of the ident, so no URL is found', () => {
      assert.deepEqual(cssUrls('a{x:\u00E9url(img.png)}'), []);
    });

    it('treats a supplementary-plane character (U+1F600) before url( as part of the ident', () => {
      assert.deepEqual(cssUrls('a{x:\u{1F600}url(img.png)}'), []);
    });

    it('treats U+2028 before url( as a delimiter', () => {
      assert.deepEqual(cssUrls('a{x:\u2028url(img.png)}'), ['img.png']);
    });

    // Each pair is [first, last] of an included range, and the code points just outside it are excluded.
    const included = [
      [0xb7, 0xb7], [0xc0, 0xd6], [0xd8, 0xf6], [0xf8, 0x37d], [0x37f, 0x1fff], [0x200c, 0x200d], [0x203f, 0x2040],
      [0x2070, 0x218f], [0x2c00, 0x2fef], [0x3001, 0xd7ff], [0xf900, 0xfdcf], [0xfdf0, 0xfffd], [0x10000, 0x10ffff],
    ];
    const isIncluded = (code) => included.some(([first, last]) => code >= first && code <= last);

    it('includes exactly the listed ranges, at both ends of each', () => {
      const edges = new Set(included.flatMap(([first, last]) => [first - 1, first, last, last + 1]));
      for (const code of edges) {
        if (code < 0x80 || (code >= 0xd800 && code <= 0xdfff) || code > 0x10ffff) continue;
        const urls = cssUrls(`a{x:${String.fromCodePoint(code)}url(img.png)}`);
        assert.deepEqual(urls, isIncluded(code) ? [] : ['img.png'], `U+${code.toString(16).toUpperCase().padStart(4, '0')}`);
      }
    });

    it('lets an included character continue an ident after a start, and an excluded one end it', () => {
      assert.deepEqual(cssUrls('a{x:b\u00E9url(img.png)}'), []);
      assert.deepEqual(cssUrls('a{x:b\u00A0url(img.png)}'), ['img.png']);
    });
  });

  // Every token is consumed once, so a scan is linear: no input makes it restart inside a token it has begun.
  it('reads 200k characters of adversarial CSS in linear time', () => {
    const size = 200_000;
    const inputs = {
      'unmatched url(': 'url('.repeat(size / 4),
      'url( then spaces': 'url( '.repeat(size / 5),
      'unclosed quoted url(': 'url("'.repeat(size / 5),
      'one long whitespace run': `url(${' '.repeat(size)}x`,
      'escaped parens in a bad url': `url(a ${'\\)'.repeat(size / 2)}`,
      'deep hex escapes': `\\75 rl(${'\\75 '.repeat(size / 4)}`,
      'backslashes': '\\'.repeat(size),
      'unclosed comments': '/*url('.repeat(size / 6),
    };
    for (const [name, css] of Object.entries(inputs)) {
      const started = performance.now();
      cssUrls(css);
      const took = performance.now() - started;
      assert.ok(took < 1000, `${name}: took ${Math.round(took)} ms`);
    }
  });
});
