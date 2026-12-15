import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { textUserinfo } from './attribute-userinfo.mjs';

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

  it('decodes each of several data: URLs, and one nested in another by percent-encoding', () => {
    assert.equal(textUserinfo(`data:,a data:;base64,QQ== data:;base64,${b64(URL)}`), DATA);
    assert.equal(textUserinfo(`data:text/html,${encodeURIComponent(`<iframe src="data:,${encodeURIComponent(URL)}">`)}`), DATA);
    assert.equal(textUserinfo(`data:text/css,@import url(data:text/css;base64,${b64(`@import '${URL}';`)});`), DATA);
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
    assert.equal(textUserinfo(nested(4, 'data:,plain')), undefined, 'a data: URL that decodes to itself needs no fifth level');
    assert.equal(textUserinfo(nested(4, `data:;base64,${b64('clean')}`)), BOUND);
    assert.equal(textUserinfo(nested(5, 'https://example.org/a.png')), BOUND);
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
