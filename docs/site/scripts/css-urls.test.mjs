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
