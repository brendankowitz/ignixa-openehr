import assert from 'node:assert/strict';
import { assertLinear } from './assert-linear.mjs';
import { describe, it } from 'node:test';
import { cssUrls, preprocessCss } from './css-urls.mjs';

// cssUrls reads CSS as the CSS Syntax Level 3 tokenizer does: it collects the value of each url token, of each string
// that is the first argument of a `url(` function and of each string directly after `@import` (kind `url`), and of
// every other string token (kind `string`), and nothing else.
const url = (value) => ({ value, kind: 'url' });
const string = (value) => ({ value, kind: 'string' });
// The values and kinds cssUrls finds, without where each starts (tested on its own).
const read = (css) => cssUrls(css).map(({ value, kind }) => ({ value, kind }));

describe('cssUrls', () => {
  it('finds every url(), quoted or not, in any case, with CSS escapes decoded', () => {
    const css = 'a{background:url(a.png)} b{mask:URL( "b c.svg" ) url(\'d\\\'e\')} c{x:url(https://u\\40 host/\\66) url(\\0)}';
    assert.deepEqual(read(css), ['a.png', 'b c.svg', "d'e", 'https://u@host/f', '\uFFFD'].map(url));
  });

  it('ignores a function whose name only ends in url, and text that is not a url() call', () => {
    assert.deepEqual(read('a{x:myurl(a.png); y:my-url(b); content:"url"} url (c)'), [string('url')]);
  });

  it('reads a function name spelled with escapes as url', () => {
    assert.deepEqual(read('a{x:\\75 rl(img.png); y:u\\72 l("b.png"); z:\\55\\52\\4c(c.png)}'), ['img.png', 'b.png', 'c.png'].map(url));
  });

  it('finds url( in any case', () => {
    assert.deepEqual(read('a{x:URL(a.png); y:Url("b.png"); z:uRl( c.png )}'), ['a.png', 'b.png', 'c.png'].map(url));
  });

  // Fail closed: image-set(), -webkit-image-set() and src() load a string argument, so every string is collected, as
  // kind `url` when it is a direct argument of one of them, a url() argument or follows @import, else kind `string`.
  it('collects every other string token as kind string, escapes decoded, in order with the urls', () => {
    const css = 'a::before{content:"url(img.png)"} b{content:\'\\2192\'} c{x:image-set("i.png" 1x, url(j.png) 2x)} d{y:-webkit-image-set(\'k\\40 h\' 1x)} e{z:src("l.png")}';
    assert.deepEqual(read(css), [string('url(img.png)'), string('\u2192'), url('i.png'), url('j.png'), url('k@h'), url('l.png')]);
  });

  it('reads a string directly inside image-set(), -webkit-image-set() or src() (any case, escapes decoded) as kind url', () => {
    const css = 'a{x:IMAGE-SET("a.png" 1x, \'b.png\' 2x); y:-WebKit-Image-Set("c.png" 1x); z:Src("d.woff"); w:\\69mage-set("e.png" 1x); v:\\-webkit-image-set("f.png" 1x); u:\\73 rc("g.woff")}';
    assert.deepEqual(read(css), ['a.png', 'b.png', 'c.png', 'd.woff', 'e.png', 'f.png', 'g.woff'].map(url));
  });

  it('reads a string as kind url only as a direct argument: not in a function or block inside, nor after the function closes', () => {
    const css = 'a{x:image-set("a.png" type("image/png") 1x, ("b") url("c.png") "d.png" url(e f) "g.png") "h"; y:src(format("woff2")) "i"; z:my-image-set("j"); w:image-setx("k")}';
    assert.deepEqual(read(css), [url('a.png'), string('image/png'), string('b'), url('c.png'), url('d.png'), url('g.png'), string('h'), string('woff2'), string('i'), string('j'), string('k')]);
  });

  it('ignores an unmatched ) and reads a function cut by the end of the input as open', () => {
    assert.deepEqual(read(') ) a{x:image-set("a.png" 1x'), [url('a.png')]);
    assert.deepEqual(read('a{x:image-set( url( "a.png" ) ) "b"}'), [url('a.png'), string('b')]);
  });

  it('reads a string directly after @import (any case, escapes decoded, whitespace or comments between) as kind url', () => {
    const css = '@import "a.css"; @IMPORT/* c */\n\'b.css\' screen; @\\69mport "c.css"; @import url(d.css); @import url("e.css");';
    assert.deepEqual(read(css), ['a.css', 'b.css', 'c.css', 'd.css', 'e.css'].map(url));
  });

  it('reads only the first token after @import as its URL, and a string after any other at-keyword as a string', () => {
    assert.deepEqual(read('@import x "a.css"; @namespace "b"; @imports "c"; @import;"d"'), [string('a.css'), string('b'), string('c'), string('d')]);
  });

  it('collects no bad string, and resumes after its newline', () => {
    assert.deepEqual(read('a{content:"https://u@host/\nb{content:"x"}'), [string('x')]);
    assert.deepEqual(read('@import "a\nb; c{}'), []);
  });

  it('reads a quoted url() argument as a string, whatever follows it in the function', () => {
    assert.deepEqual(read('a{x:url("https://example.org/i.png" /* note */)}'), ['https://example.org/i.png'].map(url));
  });

  it("skips whitespace around a quoted url() argument: url( 'x' )", () => {
    assert.deepEqual(read("a{x:url( 'x' ); y:url(\n\t \"y\"\n)}"), ['x', 'y'].map(url));
  });

  it('ignores a url() inside a comment, closed or not', () => {
    assert.deepEqual(read('/* url(a.png) */ b{x:url(b.png)} /* url("c.png") */ /* url(d.png)'), ['b.png'].map(url));
  });

  it('continues a quoted URL over a backslash and a newline, a form feed, CR or CR LF included', () => {
    for (const newline of ['\n', '\f', '\r', '\r\n']) {
      assert.deepEqual(read(`a{x:url("https://exa\\${newline}mple.org/i.png")}`), ['https://example.org/i.png'].map(url), JSON.stringify(newline));
    }
  });

  it('decodes an escaped @, with the whitespace after a hex escape dropped (CR LF as one)', () => {
    assert.deepEqual(read('a{x:url(https://u\\40 host/) y:url("https://v\\40\r\nhost/") z:url(https://w\\@host/)}'), ['https://u@host/', 'https://v@host/', 'https://w@host/'].map(url));
  });

  it('reads NUL as U+FFFD, and a quoted or unquoted URL cut by the end of the input as it stands', () => {
    assert.deepEqual(read('a{x:url(a\0b)}'), ['a\uFFFDb'].map(url));
    assert.deepEqual(read('a{x:url("https://u@host/'), ['https://u@host/'].map(url));
    assert.deepEqual(read('a{x:url(https://u@host/'), ['https://u@host/'].map(url));
  });

  it('collects nothing from a bad url or a bad string, and resumes after the bad url without restarting inside it', () => {
    assert.deepEqual(read('a{p:url(a b) q:url(c"d) r:url(e(f) s:url(g\\)h) t:url(ok)}'), ['g)h', 'ok'].map(url));
    assert.deepEqual(read('a{p:url(a b\\) url(c.png)) q:url(d.png)}'), ['d.png'].map(url));
    // The bad string ends at the newline; the `"` after `b` then opens a string that the end of the input cuts short.
    assert.deepEqual(read('a{p:url("a\nb")}'), [string(')}')]);
    assert.deepEqual(read('a{q:url(c\\\nd) r:url(e.png)}'), ['e.png'].map(url));
  });

  it('does not read url( that is part of a hash, an at-keyword, a dimension or a longer name', () => {
    assert.deepEqual(read('#url(a) @url(b) 5url(c) 1e3url(d) --url(e) -url(f) \\--url(g) <!--url(h.png)-->'), ['h.png'].map(url));
  });

  // Only the non-ASCII code points CSS Syntax Level 3 lists are ident code points
  // (https://www.w3.org/TR/css-syntax-3/#non-ascii-ident-code-point); any other is a delimiter that ends an ident.
  describe('non-ASCII ident code points', () => {
    it('treats U+00A0 before url( as a delimiter, so the URL is found', () => {
      assert.deepEqual(read('a{x:\u00A0url(img.png)}'), ['img.png'].map(url));
    });

    it('treats U+00E9 before url( as part of the ident, so no URL is found', () => {
      assert.deepEqual(read('a{x:\u00E9url(img.png)}'), []);
    });

    it('treats a supplementary-plane character (U+1F600) before url( as part of the ident', () => {
      assert.deepEqual(read('a{x:\u{1F600}url(img.png)}'), []);
    });

    it('treats U+2028 before url( as a delimiter', () => {
      assert.deepEqual(read('a{x:\u2028url(img.png)}'), ['img.png'].map(url));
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
        const urls = read(`a{x:${String.fromCodePoint(code)}url(img.png)}`);
        assert.deepEqual(urls, isIncluded(code) ? [] : [url('img.png')], `U+${code.toString(16).toUpperCase().padStart(4, '0')}`);
      }
    });

    it('lets an included character continue an ident after a start, and an excluded one end it', () => {
      assert.deepEqual(read('a{x:b\u00E9url(img.png)}'), []);
      assert.deepEqual(read('a{x:b\u00A0url(img.png)}'), ['img.png'].map(url));
    });
  });

  // Every token is consumed once, so a scan is linear: no input makes it restart inside a token it has begun.
  it('gives where each value starts in the preprocessed CSS: a url token or url( at its name, a string at its quote', () => {
    const css = 'a{x:url(a.png)}\r\nb{y:URL( "b.png" )} @import "c.css"; d{content:"e"}';
    const input = preprocessCss(css);
    assert.equal(input, 'a{x:url(a.png)}\nb{y:URL( "b.png" )} @import "c.css"; d{content:"e"}');
    assert.deepEqual(
      cssUrls(css).map(({ value, offset }) => [value, input.slice(offset, offset + 4)]),
      [['a.png', 'url('], ['b.png', 'URL('], ['c.css', '"c.c'], ['e', '"e"}']],
    );
  });

  // Every token is consumed once, so a scan is linear: no input makes it restart inside a token it has begun.
  it('reads 200k characters of adversarial CSS in linear time', () => {
    const inputs = {
      'unmatched url(': (size) => 'url('.repeat(size / 4),
      'url( then spaces': (size) => 'url( '.repeat(size / 5),
      'unclosed quoted url(': (size) => 'url("'.repeat(size / 5),
      'one long whitespace run': (size) => `url(${' '.repeat(size)}x`,
      'escaped parens in a bad url': (size) => `url(a ${'\\)'.repeat(size / 2)}`,
      'deep hex escapes': (size) => `\\75 rl(${'\\75 '.repeat(size / 4)}`,
      'backslashes': (size) => '\\'.repeat(size),
      'unclosed comments': (size) => '/*url('.repeat(size / 6),
      'nested open functions and strings': (size) => 'image-set("a" src(('.repeat(size / 20),
    };
    for (const [name, makeCss] of Object.entries(inputs)) {
      assertLinear((size) => {
        const css = makeCss(size);
        return () => cssUrls(css);
      }, 200_000, name);
    }
  });
});
