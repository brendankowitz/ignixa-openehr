import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { attributeUserinfo, textUserinfo } from './attribute-userinfo.mjs';

const HAS = 'has userinfo';
const DATA = 'has a data: URL with userinfo';
const BOUND = 'has a data: URL that decodes past the scan bounds (1 MiB decoded, 4 levels of nesting), so it is refused unscanned';
const b64 = (text) => Buffer.from(text, 'latin1').toString('base64');
const URL = 'https://user:pw@example.org/a.png';

// The channel cases run through both checks (sync-docs.test.mjs, check-build.test.mjs); these pin the decoding edges.
describe('textUserinfo', () => {
  it('finds userinfo in the text, or in a CSS url or string in it once CSS escapes are decoded', () => {
    assert.equal(textUserinfo(`<img src='${URL}'>`), HAS);
    assert.equal(textUserinfo('url(https://user\\40 example.org/a.png)'), HAS);
    assert.equal(textUserinfo('x:image-set("https://user\\@example.org/a.png" 1x)'), HAS);
  });

  // The text scan has no boundary at DEL or a C0 control, which a browser percent-encodes into userinfo: such a URL is
  // found wherever it sits in a larger value.
  it('finds userinfo with a DEL or C0 control in it, alone or inside a larger value', () => {
    assert.equal(textUserinfo('https://u\u007F:p@host/'), HAS);
    assert.equal(textUserinfo('x https://u\u007F:p@host/'), HAS);
    assert.equal(textUserinfo('x https://u\u0001:p@host/'), HAS);
    assert.equal(textUserinfo('image-set("https://u\u007F:p@host/a.png" 1x)'), HAS, 'a CSS string value');
    assert.equal(textUserinfo(`data:text/plain;base64,${b64('x https://u\u007F:p@host/')}`), DATA, 'a data: payload');
    assert.equal(textUserinfo(`data:,${encodeURIComponent('x https://u\u0001:p@host/')}`), DATA);
  });

  // Expressive Code's copy button stores a code block in `data-code`, its lines joined by U+007F (DEL). The getting-started
  // guide's PowerShell block holds `"system":"http://loinc.org"` on one line and a here-string terminator `"@` on a later
  // one; read as one authority, the `@` is a false positive. Only that attribute is split into lines, and only when the
  // caller says the element is Expressive Code's (`codeLines`): a hand-written `data-code` is any other value.
  describe('a data-code attribute, its lines joined by DEL', () => {
    const DEL = '\u007F';
    const SNIPPET = ['$body = @"', '{"system":"http://loinc.org","code":"1234-5"}', '"@', 'Invoke-RestMethod -Body $body'];
    const problems = (name, value) => attributeUserinfo({ attrs: [{ name, value }] }, { codeLines: true });

    it('is judged per line: a URL on one line and a `"@` on a later one is no userinfo', () => {
      assert.deepEqual(problems('data-code', SNIPPET.join(DEL)), []);
      assert.deepEqual(problems('DATA-CODE', SNIPPET.join(DEL)), []);
    });

    it('is not split for an element the caller does not say is Expressive Code', () => {
      assert.deepEqual(attributeUserinfo({ attrs: [{ name: 'data-code', value: SNIPPET.join(DEL) }] }), [{ attribute: 'data-code', reason: HAS }]);
      assert.deepEqual(attributeUserinfo({ attrs: [{ name: 'data-code', value: SNIPPET.join(DEL) }] }, { codeLines: false }), [{ attribute: 'data-code', reason: HAS }]);
    });

    it('still finds real userinfo on one line, alone or among DEL-joined lines', () => {
      assert.deepEqual(problems('data-code', 'curl https://user:pw@host/'), [{ attribute: 'data-code', reason: HAS }]);
      assert.deepEqual(problems('data-code', [...SNIPPET.slice(0, 2), 'curl https://user:pw@host/', ...SNIPPET.slice(2)].join(DEL)), [{ attribute: 'data-code', reason: HAS }]);
    });

    it('scans each line as a whole: a data: payload on a line is decoded', () => {
      assert.deepEqual(problems('data-code', ['ok', `data:text/plain;base64,${b64(URL)}`].join(DEL)), [{ attribute: 'data-code', reason: DATA }]);
    });

    it('splits no other attribute: a DEL in a title does not hide `https://u<DEL>:p@host/`', () => {
      assert.deepEqual(problems('title', `x https://u${DEL}:p@host/`), [{ attribute: 'title', reason: HAS }]);
      assert.deepEqual(problems('data-code-x', `x https://u${DEL}:p@host/`), [{ attribute: 'data-code-x', reason: HAS }]);
    });

    // The documented limit: a line is judged alone, so a URL split across DEL-joined lines is not read as one.
    it('judges a line that holds a control, or a URL split across lines, per line', () => {
      assert.deepEqual(problems('data-code', `x https://u${DEL}:p@host/`), []);
    });
  });

  describe('HTML character references in a srcdoc document or a data: payload', () => {
    const problems = (name, value) => attributeUserinfo({ attrs: [{ name, value }] });
    const HTML_BOUND = 'has HTML nested past the scan bounds (4 levels of srcdoc documents and data: URLs), so it is refused unscanned';
    // A srcdoc document whose iframe's srcdoc is the next, `levels` deep, the last `inner`; each level escaped once more.
    const escape = (html) => html.replaceAll('&', '&amp;').replaceAll('"', '&quot;');
    const srcdocs = (levels, inner) => (levels === 0 ? inner : `<iframe srcdoc="${escape(srcdocs(levels - 1, inner))}"></iframe>`);

    // `//` after `&#58;` is already a scheme-relative authority to the text scan; with the slashes written as references
    // too, only the decoded document holds a URL.
    it('decodes them in a srcdoc value, read as an HTML document, and scans its attributes', () => {
      assert.deepEqual(problems('srcdoc', "<a href='https&#58;//u:p@h/'>"), [{ attribute: 'srcdoc', reason: HAS }]);
      assert.deepEqual(problems('srcdoc', "<a href='https&#58;&#47;&#47;u:p@h/'>"), [{ attribute: 'srcdoc', reason: HAS }]);
      assert.deepEqual(problems('SRCDOC', '<img src="https://u&#64;h/">'), [{ attribute: 'SRCDOC', reason: HAS }]);
      assert.deepEqual(problems('srcdoc', '<p style="background:url(https://u&#x40;h/a.png)">x</p>'), [{ attribute: 'srcdoc', reason: HAS }]);
      assert.deepEqual(problems('srcdoc', `<object data="data:text/html;base64,${b64('<img src="https://u&#64;h/">')}"></object>`), [{ attribute: 'srcdoc', reason: DATA }]);
    });

    it('decodes a srcdoc within a srcdoc once per level, up to 4 levels, and refuses a fifth unscanned', () => {
      assert.deepEqual(problems('srcdoc', srcdocs(3, '<img src="https://u&#64;h/">')), [{ attribute: 'srcdoc', reason: HAS }]);
      assert.deepEqual(problems('srcdoc', srcdocs(4, '<img src="https://example.org/&#97;.png">')), [{ attribute: 'srcdoc', reason: HTML_BOUND }]);
      assert.deepEqual(problems('srcdoc', srcdocs(4, '<img src="https://example.org/a.png">')), [{ attribute: 'srcdoc', reason: HTML_BOUND }], 'a tag at the fifth level, no reference');
      assert.deepEqual(problems('srcdoc', srcdocs(4, 'plain text')), [], 'neither a tag nor a reference at the fifth level: nothing to parse');
    });

    // A document with no reference to decode is parsed too: read whole by the text and CSS scans, a `/*` in its text
    // opens a CSS comment that hides a later style attribute's escaped URL; read attribute by attribute, it does not.
    it('parses a srcdoc document or a data: payload that holds a tag, and scans each attribute alone', () => {
      const hidden = '<p>/*</p><p style="background:url(https://u\\40 h/)">x</p>';
      assert.deepEqual(problems('srcdoc', hidden), [{ attribute: 'srcdoc', reason: HAS }]);
      assert.equal(textUserinfo(`data:text/html,${hidden}`), DATA);
      assert.equal(textUserinfo(`data:text/html;base64,${b64(hidden)}`), DATA);
      assert.deepEqual(problems('srcdoc', '<p>/*</p><p style="background:url(https://example.org/a.png)">x</p>'), []);
    });

    it('reads a data: payload that holds a character reference as HTML too, whatever its media type', () => {
      assert.equal(textUserinfo('data:text/html,<img src="https://u&#64;h/">'), DATA);
      assert.equal(textUserinfo(`data:text/html;base64,${b64('<img src="https://u&#64;h/">')}`), DATA);
      assert.equal(textUserinfo('data:text/html,%3Cimg src="https://u%26%2364;h/"%3E'), DATA);
      assert.equal(textUserinfo('data:image/svg+xml,<svg><image href="https://u&#x40;h/"/></svg>'), DATA);
      assert.equal(textUserinfo(`data:text/html,<iframe srcdoc="<img src='https://u&amp;#64;h/'>">`), DATA);
    });

    it('decodes no other attribute as HTML, and accepts references that decode to no userinfo', () => {
      assert.deepEqual(problems('title', '<img src="https://u&#64;h/">'), []);
      assert.deepEqual(problems('srcdoc', '<p title="a &amp; b">&#64;</p><a href="mailto:a&#64;b">m</a><img src="https://example.org/a&#64;b.png">'), []);
      assert.equal(textUserinfo('data:text/html,<p title="a &amp; b">https://u&#64;h/ in text</p>'), undefined);
    });
  });

  describe('a data: payload in a charset other than us-ascii or utf-8', () => {
    const UNKNOWN = 'has a data: URL with a charset the scan cannot decode, so it is refused unscanned';
    const SECRET = 'https://u:p@h/';
    const b64Bytes = (bytes) => Buffer.from(bytes).toString('base64');
    const percent = (bytes) => [...Buffer.from(bytes)].map((byte) => `%${byte.toString(16).padStart(2, '0')}`).join('');
    const utf16be = (text) => Buffer.from(text, 'utf16le').swap16();

    // A data: marker before a URL's first comma may sit inside that URL's own header (a MIME parameter), so where its
    // header starts is ambiguous: read from the last marker only, it would lose a charset declared before that marker.
    it('refuses, unscanned, a data: URL whose header holds another data: marker', () => {
      const AMBIGUOUS = 'has a data: URL whose header holds another data: marker, so it is refused unscanned';
      const body = percent(Buffer.from(SECRET, 'utf16le'));
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le,${body}`), DATA, 'one marker');
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le;x="data:",${body}`), AMBIGUOUS);
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le;x="DATA:";base64,${b64Bytes(Buffer.from(SECRET, 'utf16le'))}`), AMBIGUOUS, 'base64');
      assert.equal(textUserinfo(`data:,a data:,b data:;base64,${b64('clean')}`), undefined, 'markers side by side, each with its comma');
      assert.equal(textUserinfo('data:'.repeat(1000)), undefined, 'no comma, so no payload');
    });

    // UTF-16 interleaves NUL bytes, so the Latin-1 reading of the bytes spells no URL.
    it('decodes the payload in its declared charset too, and scans that text', () => {
      assert.equal(textUserinfo(`data:text/plain;base64,${b64Bytes(Buffer.from(SECRET, 'utf16le'))}`), undefined, 'undeclared: read as Latin-1 only');
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le;base64,${b64Bytes(Buffer.from(SECRET, 'utf16le'))}`), DATA);
      assert.equal(textUserinfo(`data:text/html; CHARSET="UTF-16LE";base64,${b64Bytes(Buffer.from(`<img src='${SECRET}'>`, 'utf16le'))}`), DATA);
      assert.equal(textUserinfo(`data:text/css;charset=utf-16be,${percent(utf16be(`@import '${SECRET}';`))}`), DATA);
      // ISO-2022-JP's escape sequences switch character sets and decode to nothing: `ESC ( B` hides the URL from Latin-1.
      assert.equal(textUserinfo('data:text/plain;charset=iso-2022-jp,ht%1B(Btps:%1B(B/%1B(B/u:p@h/'), DATA);
      assert.equal(textUserinfo('data:text/plain;charset=iso-2022-jp,ht\u001B(Btps:\u001B(B/\u001B(B/u:p@h/'), DATA, 'unescaped');
    });

    it('decodes a payload that starts with a UTF-16 byte order mark as UTF-16, as a browser sniffs it, whatever is declared', () => {
      assert.equal(textUserinfo(`data:text/html;base64,${b64Bytes(Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(`<img src='${SECRET}'>`, 'utf16le')]))}`), DATA);
      assert.equal(textUserinfo(`data:text/html;charset=utf-8;base64,${b64Bytes(Buffer.concat([Buffer.from([0xfe, 0xff]), utf16be(`<img src='${SECRET}'>`)]))}`), DATA);
    });

    it('refuses a payload in a charset TextDecoder does not know, unscanned, and accepts one with no payload', () => {
      assert.equal(textUserinfo(`data:text/plain;charset=x-no-such-charset;base64,${b64('clean')}`), UNKNOWN);
      assert.equal(textUserinfo('data:text/plain;charset=utf-7,clean'), UNKNOWN);
      assert.equal(textUserinfo('data:text/plain;charset=x-no-such-charset,'), undefined);
    });

    it('accepts a clean payload in any charset, and reads us-ascii and utf-8 as Latin-1 only', () => {
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le;base64,${b64Bytes(Buffer.from('see https://example.org/a@b', 'utf16le'))}`), undefined);
      assert.equal(textUserinfo('data:text/plain;charset=iso-8859-1,caf%E9 a@b'), undefined);
      assert.equal(textUserinfo('data:text/plain;charset=US-ASCII,clean'), undefined);
      assert.equal(textUserinfo('data:text/plain;charset=x-no-such-charset;charset=utf-8,clean'), UNKNOWN, 'the first charset parameter counts');
    });

    // The header's parameters are `;`-separated `name=value`, a value quoted or not, a quoted one with backslash escapes
    // (MIME Sniffing's "parse a MIME type"): `charset=` inside another parameter's quoted value is not a parameter.
    it('takes the charset only from a parameter named charset, not from inside a quoted value', () => {
      const utf16 = b64Bytes(Buffer.from(SECRET, 'utf16le'));
      assert.equal(textUserinfo(`data:text/plain;x="a;charset=utf-8;b";charset=utf-16le;base64,${utf16}`), DATA);
      assert.equal(textUserinfo(`data:text/plain;x="a;charset=utf-16le;b";charset=x-no-such-charset;base64,${b64('clean')}`), UNKNOWN);
      assert.equal(textUserinfo(`data:text/plain;x="a\\";charset=utf-8;b";charset=utf-16le;base64,${utf16}`), DATA, 'an escaped quote does not end the value');
      assert.equal(textUserinfo(`data:text/plain;x="a;charset=x-no-such-charset;b";base64,${b64('clean')}`), undefined);
      assert.equal(textUserinfo(`data:text/plain;charset =x-no-such-charset;charset=utf-16le;base64,${utf16}`), DATA, 'a name with a space is another parameter');
    });

    // TextDecoder is given the label trimmed of leading and trailing ASCII whitespace only, as the Encoding spec's "get an
    // encoding" trims it: a label with whitespace inside names no encoding, whatever it would spell without it.
    it('refuses a label with whitespace inside it, and trims only the whitespace around it', () => {
      assert.equal(textUserinfo(`data:text/plain;charset="utf 16";base64,${b64('clean')}`), UNKNOWN);
      assert.equal(textUserinfo(`data:text/plain;charset="utf -8";base64,${b64('clean')}`), UNKNOWN);
      assert.equal(textUserinfo(`data:text/plain;charset=" utf-16le\t";base64,${b64Bytes(Buffer.from(SECRET, 'utf16le'))}`), DATA);
    });

    // The second reading is charged as the first is, by the bytes it decodes, before it is decoded (an upper bound on
    // the text): payloads of 600,000 bytes in a declared charset come to 1.2 million, past the bound.
    it('charges the decoded reading against the budget too', () => {
      assert.equal(textUserinfo(`data:text/plain;charset=iso-8859-1;base64,${'QUFB'.repeat(170_000)}`), undefined);
      assert.equal(textUserinfo(`data:text/plain;charset=iso-8859-1;base64,${'QUFB'.repeat(200_000)}`), BOUND);
      // us-ascii and utf-8 are read once, as Latin-1, so charged once.
      assert.equal(textUserinfo(`data:text/plain;charset=US-ASCII;base64,${'QUFB'.repeat(200_000)}`), undefined);
      assert.equal(textUserinfo(`data:text/plain;charset="utf-8";base64,${'QUFB'.repeat(200_000)}`), undefined);
    });

    // The URL parser percent-encodes a non-ASCII character of the body as UTF-8 before the body is decoded, so `é` is
    // two bytes: read as one, the UTF-16 units after it would pair the wrong bytes.
    it('reads a non-ASCII character written in the body as its UTF-8 bytes', () => {
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le,\u00e9${percent(Buffer.from(SECRET, 'utf16le'))}`), DATA);
      assert.equal(textUserinfo(`data:text/plain;charset=utf-16le,\u20acx${percent(Buffer.from(SECRET, 'utf16le'))}`), DATA, 'three bytes and one');
    });
  });

  it('decodes a data: URL however its scheme and base64 marker are spelled', () => {
    for (const text of [
      `DATA:text/html;BASE64,${b64(`<img src='${URL}'>`)}`,
      `da\tta:text/html;\nbase64,${b64(`<img src='${URL}'>`)}`,
      `data:text/html;charset=utf-8; base64 ,${b64(`<img src='${URL}'>`).replace(/(.{4})/g, '$1 ')}`,
      `data:,${encodeURIComponent(`<img src='${URL}'>`)}`,
      `data:text/html;base64,${encodeURIComponent(b64(`<img src='${URL}'>`))}`,
    ]) {
      assert.equal(textUserinfo(text), DATA, text);
    }
  });

  // The Fetch spec's data: URL processor reads base64 only when the media type, outer ASCII whitespace stripped, ends
  // with `;`, zero or more U+0020 SPACE and `base64`: a `;base64` inside a quoted parameter value, before another
  // parameter, or after other whitespace (a form feed; tabs and line breaks the URL parser has already dropped) is not
  // the marker, and the payload is percent-decoded, not base64-decoded.
  it('decodes base64 only when the media type ends with the marker', () => {
    const escaped = encodeURIComponent(URL);
    assert.equal(textUserinfo(`data:text/plain;x=";base64",${escaped}`), DATA, 'a quoted value holding ;base64');
    assert.equal(textUserinfo(`data:text/plain;base64;x=y,${escaped}`), DATA, 'a marker followed by another parameter');
    assert.equal(textUserinfo(`data:text/plain;base64x,${escaped}`), DATA, 'a longer parameter name');
    assert.equal(textUserinfo(`data:text/plain;x=";base64",${b64(URL)}`), undefined, 'base64 text is then plain text');
    assert.equal(textUserinfo(`data:text/plain;base64,${b64(URL)}`), DATA, 'a real marker');
    assert.equal(textUserinfo(`data:text/plain;x=";base64";base64,${b64(URL)}`), DATA, 'a quoted ;base64 and a real one');
    assert.equal(textUserinfo(`data:text/plain;base64 ,${b64(URL)}`), DATA, 'trailing whitespace before the comma');
    assert.equal(textUserinfo(`data:text/plain;base64\f ,${b64(URL)}`), DATA, 'trailing form feed and space');
    assert.equal(textUserinfo(`data:text/plain;  base64,${b64(URL)}`), DATA, 'spaces after the semicolon');
    assert.equal(textUserinfo(`data:text/plain;\tbase64,${b64(URL)}`), DATA, 'a tab the URL parser drops');
    assert.equal(textUserinfo(`data:text/plain;\f base64,${b64(URL)}`), undefined, 'a form feed after the semicolon');
    assert.equal(textUserinfo(`data:text/plain;\f base64,${escaped}`), DATA, 'is then read percent-decoded');
  });

  // Fetch removes the terminal `;base64` marker before it parses the MIME type, so an unterminated quoted charset that
  // swallows the marker still yields its charset.
  it('parses the charset of a base64 header without its marker', () => {
    assert.equal(textUserinfo(`data:text/plain;charset="utf-8;base64,${b64('harmless')}`), undefined);
    assert.equal(textUserinfo(`data:text/plain;charset="utf-8;base64,${b64(URL)}`), DATA);
    assert.equal(textUserinfo(`data:text/plain;charset="utf-8; base64 ,${b64(URL)}`), DATA, 'whitespace around the marker');
  });

  it('decodes each of several data: URLs, and one nested in another by percent-encoding', () => {
    assert.equal(textUserinfo(`data:,a data:;base64,QQ== data:;base64,${b64(URL)}`), DATA);
    assert.equal(textUserinfo(`data:text/html,${encodeURIComponent(`<iframe src="data:,${encodeURIComponent(URL)}">`)}`), DATA);
    assert.equal(textUserinfo(`data:text/css,@import url(data:text/css;base64,${b64(`@import '${URL}';`)});`), DATA);
    // A data: URL inside a percent-escaped one is decoded twice, as a browser decodes it, even when written unescaped.
    assert.equal(textUserinfo('data:text/html,%3Ciframe src="data:text/html,%253Cimg src=https://u%2540h%253E"%3E'), DATA);
  });

  it('decodes 1 MiB in all, and refuses one byte more, unscanned', () => {
    const MiB = 'QUFB'.repeat(349_525) + 'QQ=='; // 1,048,575 + 1 bytes
    assert.equal(textUserinfo(`data:;base64,${MiB}`), undefined);
    assert.equal(textUserinfo(`data:;base64,${'QUFB'.repeat(349_525)}QUE=`), BOUND); // 1,048,575 + 2 bytes
    // The bound is on the sum over every data: URL in the value, not on each.
    const half = 'QUFB'.repeat(180_000);
    assert.equal(textUserinfo(`data:;base64,${half} data:;base64,${half}`), BOUND);
  });

  it('decodes 4 levels of data: URLs within data: URLs, and refuses a fifth, unscanned', () => {
    const nested = (levels, inner) => (levels === 0 ? inner : `data:text/plain;base64,${b64(`x ${nested(levels - 1, inner)} y`)}`);
    assert.equal(textUserinfo(nested(4, URL)), DATA);
    assert.equal(textUserinfo(nested(4, 'data:,plain')), BOUND, 'a plain payload is a level too');
    assert.equal(textUserinfo(nested(4, `data:;base64,${b64('clean')}`)), BOUND);
    assert.equal(textUserinfo(nested(5, 'https://example.org/a.png')), BOUND);
  });

  it('decodes a percent-escaped base64 payload in one level, not two', () => {
    const nested = (levels, inner) => (levels === 0 ? inner : `data:text/plain;base64,${b64(`x ${nested(levels - 1, inner)} y`)}`);
    const escaped = (text) => `data:text/plain;base64,${encodeURIComponent(b64(text)).replace(/=/g, '%3D')}`;
    assert.match(escaped('clean?>'), /%2F|%2B|%3D/, 'the base64 is escaped');
    assert.equal(textUserinfo(nested(3, escaped('clean?>'))), undefined);
    assert.equal(textUserinfo(nested(3, escaped(`<img src='${URL}'>`))), DATA);
    assert.equal(textUserinfo(nested(4, escaped('clean?>'))), BOUND);
  });

  it('bounds a plain payload, one neither percent-escaped nor base64, as any other', () => {
    assert.equal(textUserinfo(`data:,${'a'.repeat(1024 * 1024)}`), undefined);
    assert.equal(textUserinfo(`data:,${'a'.repeat(1024 * 1024 + 1)}`), BOUND);
  });

  // A data: URL in a list is not nested in the one before it: each runs to the next `data:` (srcset, several url()s).
  it('decodes plain data: URLs side by side as one level', () => {
    assert.equal(textUserinfo(['a', 'b', 'c', 'd', 'e'].map((x, i) => `data:,${x} ${i + 1}x`).join(', ')), undefined);
  });

  it('charges the payload only, not the data: header before it', () => {
    assert.equal(textUserinfo(`data:text/plain;charset=utf-8,${'%41'.repeat(1024 * 1024)}`), undefined);
    assert.equal(textUserinfo(`data:text/plain;charset=utf-8,${'%41'.repeat(1024 * 1024 + 1)}`), BOUND);
  });

  // The raw pass reads every data: URL in the text, a CSS url()'s included, so the CSS pass does not decode it again.
  it('charges a data: URL in a CSS url() once', () => {
    const bytes = 'A'.repeat(550_000);
    assert.equal(textUserinfo(`background:url(data:image/png;base64,${b64(bytes)})`), undefined);
    assert.equal(textUserinfo(`background:url("data:image/svg+xml,${'%41'.repeat(bytes.length)}")`), undefined);
    // A CSS escape can make a data: URL the raw text does not spell, so then the CSS value's data: URLs are decoded.
    assert.equal(textUserinfo(`fill:url(d\\61 ta:;base64,${b64(URL)})`), DATA);
  });

  it('refuses a payload past the bounds before decoding it', (t) => {
    const oversize = `data:;base64,${'QUFB'.repeat(350_000)}`; // 1,050,000 bytes decoded
    const fifth = ((levels, inner) => {
      let text = inner;
      for (let i = 0; i < levels; i += 1) text = `data:;base64,${b64(text)}`;
      return text;
    })(4, `data:;base64,${b64('clean')}`);
    const from = t.mock.method(Buffer, 'from');
    const base64Decodes = () => from.mock.calls.filter((call) => call.arguments[1] === 'base64').length;
    assert.equal(textUserinfo(oversize), BOUND);
    assert.equal(base64Decodes(), 0, 'decoded the oversize payload');
    // 12 million characters: the run is read without a regexp backtracking stack, so it is refused, not thrown on.
    assert.equal(textUserinfo(`data:;base64,${'QUFB'.repeat(3_000_000)}%3D`), BOUND);
    assert.equal(base64Decodes(), 0, 'decoded the 12 million character payload');
    assert.equal(textUserinfo(fifth), BOUND);
    assert.equal(base64Decodes(), 4, 'decoded the fifth level');
  });

  it('refuses a percent-escaped base64 payload past the bounds before building anything from it', (t) => {
    // 1.4 million base64 characters, a quarter of them written as `%2B`: 1,050,000 bytes decoded.
    const oversize = `data:;base64,${'QUF%2B'.repeat(350_000)}`;
    const fromCharCode = t.mock.method(String, 'fromCharCode');
    const from = t.mock.method(Buffer, 'from');
    assert.equal(textUserinfo(oversize), BOUND);
    assert.equal(fromCharCode.mock.callCount(), 0, 'percent-decoded the oversize run before refusing it');
    assert.equal(from.mock.callCount(), 0, 'built a buffer for the oversize run');
  });

  it('decodes a percent-escaped base64 payload within the bounds exactly as before the preflight', () => {
    // `%2B` is `+`, `%20` and `%0A` are whitespace, and the data ends at `%3D` (`=`).
    const escaped = b64(`${URL} ??>`).replace(/\+/g, '%2B').replace(/=+$/, '').replace(/(.{8})/g, '$1%20%0A');
    assert.equal(textUserinfo(`data:;base64,${escaped}%3Dtrailing`), DATA);
  });

  it('scans many data: markers with no comma in linear time', () => {
    // Each marker's comma search used to run to the end of the text, so comma-free text cost quadratic time
    // (80,000 markers 0.86 s, 160,000 markers 3.22 s); a search that stops at the next marker is linear.
    const text = 'data:'.repeat(160_000);
    const started = performance.now();
    assert.equal(textUserinfo(text), undefined);
    const elapsed = performance.now() - started;
    assert.ok(elapsed < 1000, `${elapsed.toFixed(0)} ms for 160,000 comma-free data: markers`);
  });

  // Trimming a MIME parameter value or a charset label with a `+$` regex retried from every position of an interior
  // whitespace run, so cost grew with its square (8,000 spaces 133 ms, 32,000 spaces 1.97 s). The same total text in
  // runs 4 times as long must then cost about the same, not 4 times as much: a ratio, not a wall-clock limit, so the
  // guard does not depend on the machine's speed.
  it('trims header whitespace in linear time', () => {
    const cost = (header, calls) => {
      let best = Number.POSITIVE_INFINITY;
      for (let trial = 0; trial < 3; trial += 1) {
        const started = performance.now();
        for (let call = 0; call < calls; call += 1) {
          textUserinfo(header);
        }
        best = Math.min(best, performance.now() - started);
      }
      return best;
    };
    for (const [name, value] of [['unquoted', (run) => `a${run}b`], ['quoted', (run) => `"a${run}b"`]]) {
      const header = (spaces) => `data:text/plain;charset=${value(' '.repeat(spaces))},hi`;
      cost(header(1_000), 8); // warm up
      const short = cost(header(4_000), 64);
      const long = cost(header(16_000), 16);
      assert.ok(long < short * 2.5, `${name}: ${long.toFixed(1)} ms for 16 runs of 16,000 spaces, ${short.toFixed(1)} ms for 64 of 4,000`);
    }
  });

  it('accepts text with no userinfo, clean data: URLs, and an @ that is not in an authority', () => {
    for (const text of [
      'Contact a@b',
      'mailto:a@b',
      'see https://example.org/a@b',
      'data:text/plain,a@b',
      `data:image/png;base64,${b64('\x89PNG binary @ //')}`,
      "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg'%3E%3C/svg%3E",
      '',
    ]) {
      assert.equal(textUserinfo(text), undefined, text);
    }
  });
});
