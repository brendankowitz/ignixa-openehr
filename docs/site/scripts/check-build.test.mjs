import assert from 'node:assert/strict';
import { assertLinear } from './assert-linear.mjs';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, it } from 'node:test';
import { agentNameProblems, checkDist, conformancePageProblems, repoLinkProblems, showPath, syncedPageTitleProblems, userinfoProblems } from './check-build.mjs';

// check-build prints to the public build log, so a message gives a location (the page, and line:column where there is an
// element) and a fixed reason, never text read from the page or its source: a title, a cell, a link.
const REPO = 'https://github.com/brendankowitz/ignixa-openehr';
const PAGE = 'dist/conformance/index.html';
const report = {
  summary: { total: 3, passed: 1, namedExceptions: 1, skipped: 0, failed: 1 },
  runnerChecks: [{ id: 'tenant-zero-unreachable' }, { id: 'tenant-isolation' }],
};
const totalsRow = (...cells) => `<tr><th>Total</th>${cells.map((cell) => `<th>${cell}</th>`).join('')}</tr>`;
const checksTable = (...ids) => `<table><tbody>${ids.map((id) => `<tr><td><code>${id}</code></td></tr>`).join('')}</tbody></table>`;
// The totals row starts at 2:15 and the runner-check table at 4:3.
const conformancePage = (totals, checks) => `<main>\n<table><tbody>${totals}</tbody></table>\n<h3 id="runner-checks">Runner checks</h3>\n  ${checks}\n</main>`;
const MARKER = /MARKER/;
// Deep enough nesting makes the HTML parser throw, as any library may; its message must not reach the log.
const UNPARSABLE = 'the HTML parser failed on it (its message is not shown, as it can quote the page)';
const DEEP = `${'<div>'.repeat(10000)}MARKER`;

describe('showPath', () => {
  it('escapes every control character, C0, DEL and C1, and leaves the rest of the path as it is', () => {
    assert.equal(showPath('dist/a\x1b[2J\x7f\x85\x9f/é b/index.html'), 'dist/a\\x1b[2J\\x7f\\x85\\x9f/é b/index.html');
  });
});

describe('conformancePageProblems', () => {
  it('accepts a page that shows the report totals and its runner checks once each, in order', () => {
    assert.deepEqual(conformancePageProblems(PAGE, conformancePage(totalsRow(3, 1, 1, 0, 1), checksTable('tenant-zero-unreachable', 'tenant-isolation')), report), []);
  });

  it('reports a totals row and a runner-check table that differ from the report by position and a fixed reason, never their text', () => {
    const problems = conformancePageProblems(PAGE, conformancePage(totalsRow(3, 1, 1, 1, 0), checksTable('tenant-isolation', 'MARKER<b>x</b>\x1b[31m')), report);
    assert.deepEqual(problems, [
      `${PAGE}:2:15: the totals row does not match the summary of docs/conformance-report.json`,
      `${PAGE}:4:3: the runner-check table does not list the runner checks of docs/conformance-report.json, once each and in order`,
    ]);
    assert.doesNotMatch(problems.join('\n'), MARKER);
  });

  it('reports a missing totals row or runner-check table by page and a fixed reason', () => {
    assert.deepEqual(conformancePageProblems(PAGE, '<main><h3 id="runner-checks">Runner checks</h3><p>MARKER</p></main>', report), [
      `${PAGE}: has no totals row (a row headed "Total" whose cells are numbers)`,
      `${PAGE}: has no runner-check table directly after the "Runner checks" heading`,
    ]);
  });

  it('escapes control characters in the page path', () => {
    const [problem] = conformancePageProblems('dist/x\x1b/index.html', '', report);
    assert.ok(problem.startsWith('dist/x\\x1b/index.html: '), problem);
  });

  it('reports a page the HTML parser fails on by page and a fixed reason, never the parser message', () => {
    const problems = conformancePageProblems(PAGE, `${totalsRow(3, 1, 1, 0, 1)}${DEEP}`, report);
    assert.deepEqual(problems, [`${PAGE}: ${UNPARSABLE}`]);
  });
});

describe('syncedPageTitleProblems', () => {
  const source = (title) => `---\ntitle: ${JSON.stringify(title)}\neditUrl: "x"\n---\n\nBody\n`;

  it('accepts a page that contains the title, entities decoded', () => {
    assert.deepEqual(syncedPageTitleProblems('dist/adr/x/index.html', '<h1>A &amp; &lt;B&gt;</h1>', source('A & <B>')), []);
  });

  it('reports a page missing its title by page and a fixed reason, never the title', () => {
    const problems = syncedPageTitleProblems('dist/adr/x\x85/index.html', '<h1>Other</h1>', source('MARKER title\x1b[31m'));
    assert.deepEqual(problems, ['dist/adr/x\\x85/index.html: does not contain the title its synced source gives in its frontmatter']);
  });

  // JSON.parse quotes the text it fails on, so its message must never reach the log.
  for (const frontmatter of ['title: MARKER', 'title: "MARKER', 'title: ["MARKER"]', 'name: "MARKER"']) {
    it(`reports frontmatter without a JSON string title by page and a fixed reason, never the source (${frontmatter})`, () => {
      const problems = syncedPageTitleProblems('dist/adr/x/index.html', '<h1>MARKER</h1>', `---\n${frontmatter}\n---\n\nBody\n`);
      assert.deepEqual(problems, ['dist/adr/x/index.html: its synced source has no title in its frontmatter, or one that is not a JSON string; run "npm run sync"']);
    });
  }

  // String.fromCodePoint throws on these and quotes the number; a browser reads each as U+FFFD.
  for (const reference of ['&#99999999;', '&#x110000;', '&#xD800;', '&#0;']) {
    it(`reads the invalid character reference ${reference} as U+FFFD, without throwing or echoing it`, () => {
      assert.deepEqual(syncedPageTitleProblems('dist/adr/x/index.html', `<h1>${reference}MARKER</h1>`, source('\uFFFDMARKER')), []);
      const problems = syncedPageTitleProblems('dist/adr/x/index.html', `<h1>${reference}MARKER</h1>`, source('Other'));
      assert.deepEqual(problems, ['dist/adr/x/index.html: does not contain the title its synced source gives in its frontmatter']);
    });
  }

  it('reports a page the HTML parser fails on by page and a fixed reason, never the parser message', () => {
    const problems = syncedPageTitleProblems('dist/adr/x/index.html', DEEP, source('MARKER'));
    assert.deepEqual(problems, [`dist/adr/x/index.html: ${UNPARSABLE}`]);
  });
});

describe('repoLinkProblems', () => {
  const tracked = { files: new Set(['README.md']), directories: new Set(['.']) };

  it('counts the repository links and reports each broken one by escaped page, line:column, kind and a fixed reason', () => {
    const html = `<a href="${REPO}/blob/main/README.md">ok</a>\n<a href="${REPO}/blob/main/MARKER.md?q=MARKER#MARKER">bad</a>`;
    const { problems, count } = repoLinkProblems('dist/a\x1b[2J/index.html', html, tracked);
    assert.equal(count, 2);
    assert.deepEqual(problems, ['dist/a\\x1b[2J/index.html:2:1: GitHub blob link is broken: not a git-tracked file']);
  });

  it('reports a page the HTML parser fails on by page and a fixed reason, never the parser message', () => {
    assert.deepEqual(repoLinkProblems('dist/a/index.html', `<a href="${REPO}/blob/main/MARKER.md">x</a>${DEEP}`, tracked), {
      problems: [`dist/a/index.html: ${UNPARSABLE}`],
      count: 0,
    });
  });
});

describe('userinfoProblems', () => {
  const PAGE_PATH = 'dist/guides/x/index.html';
  const at = (where, attribute) => `${PAGE_PATH}:${where}: ${attribute} attribute has userinfo`;

  it('reports an autolink that Astro rendered from prose, by page, line:column and a fixed reason', () => {
    const html = '<p>KiteProbe A <a href="https://author@example.org/manual">https://author@example.org/manual</a> end.</p>';
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('1:16', 'href')]);
  });

  it('reports a github.com repository link with userinfo, which the tracked-path check does not judge', () => {
    const html = '<main>\n<a href="https://author@github.com/brendankowitz/ignixa-openehr/blob/main/README.md">x</a></main>';
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('2:1', 'href')]);
  });

  it('reports a srcset entry, an img src and a link inside a template', () => {
    const html = [
      '<img srcset="/a.png 1x, https://author@example.org/b.png 2x" alt="">',
      '<img src="//author@example.org/c.png" alt="">',
      '<template><a href="https://author@example.org/t">t</a></template>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('1:1', 'srcset'), at('2:1', 'src'), at('3:11', 'href')]);
  });

  it('reports every other URL-bearing attribute under its HTML name', () => {
    const URL_WITH_USERINFO = 'https://author@example.org/x';
    const html = [
      `<video poster="${URL_WITH_USERINFO}"></video>`,
      `<object data="${URL_WITH_USERINFO}"></object>`,
      `<form action="${URL_WITH_USERINFO}"><button formaction="${URL_WITH_USERINFO}">b</button></form>`,
      `<blockquote cite="${URL_WITH_USERINFO}">q</blockquote>`,
      `<table background="${URL_WITH_USERINFO}"></table>`,
      `<img longdesc="${URL_WITH_USERINFO}" alt="">`,
      `<link rel="preload" as="image" imagesrcset="${URL_WITH_USERINFO} 1x">`,
      `<a href="/ok" ping="/ok ${URL_WITH_USERINFO}">p</a>`,
      `<svg><use xlink:href="${URL_WITH_USERINFO}"></use><a href="${URL_WITH_USERINFO}"></a></svg>`,
    ].join('\n');
    const attributes = userinfoProblems(PAGE_PATH, html).map((problem) => problem.split(': ')[1].split(' ')[0]);
    assert.deepEqual(attributes, ['poster', 'data', 'action', 'formaction', 'cite', 'background', 'longdesc', 'imagesrcset', 'ping', 'xlink:href', 'href']);
  });

  // Every attribute is scanned, failing closed: `data` outside <object> and a data-* attribute have no URL meaning, but
  // userinfo in them is refused too.
  it('reports data on <object> and anywhere else, and a data-* attribute', () => {
    const html = [
      '<object data="https://author@example.org/o.svg"></object>',
      '<div data="https://author@example.org/d">d</div>',
      '<embed data="https://author@example.org/e">',
      '<div data-src="https://author@example.org/s" data-href="//author@example.org/h">s</div>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('1:1', 'data'), at('2:1', 'data'), at('3:1', 'data'), at('4:1', 'data-src'), at('4:1', 'data-href')]);
  });

  // A meta refresh navigates to its URL and a CSS url() loads one, so a credential there is published as surely as in
  // a link. Each is reported once per attribute that holds it, by position and a fixed reason.
  it('reports a meta refresh URL with userinfo, with or without url=, in any case and quoting', () => {
    const html = [
      '<meta http-equiv="refresh" content="0; url=https://MARKER@example.org/">',
      '<meta HTTP-EQUIV="Refresh" content="5;URL = \'//MARKER:pw@example.org/x\'">',
      '<meta http-equiv="refresh" content="0, https://MARKER@example.org/">',
      '<meta http-equiv="refresh" content="0; url=&quot;https://MARKER@example.org/">',
    ].join('\n');
    const problems = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(problems, ['1:1', '2:1', '3:1', '4:1'].map((where) => at(where, 'content')));
    assert.doesNotMatch(problems.join('\n'), /MARKER|example|pw/);
  });

  it('reports a CSS url() with userinfo in a style attribute or a <style> element, quoted or not, CSS escapes decoded', () => {
    const html = [
      '<p style="background: url(https://MARKER@example.org/a.png)">a</p>',
      '<p style="background: URL( \'//MARKER@example.org/b.png\' ) url(/c.png)">b</p>',
      '<style>',
      '.a { background: url("data:image/png;base64,AA") } .b { background: url(https://MARKER\\40 example.org/d.png) }',
      '</style>',
      '<template><div style="mask: url(&quot;https://MARKER@example.org/e.svg&quot;)"></div></template>',
      '<p style="background: \\75 rl(https://MARKER\\40 example.org/f.png)">f</p>',
    ].join('\n');
    const problems = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(problems, [at('1:1', 'style'), at('2:1', 'style'), `${PAGE_PATH}:3:1: style URL has userinfo`, at('6:11', 'style'), at('7:1', 'style')]);
    assert.doesNotMatch(problems.join('\n'), /MARKER|example/);
  });

  it('reports a CSS string with userinfo, as image-set(), -webkit-image-set(), @import and src() load one', () => {
    const html = [
      '<p style=\'background: image-set("https://MARKER:pw@example.org/a.png" 1x)\'>a</p>',
      '<p style=\'background: -webkit-image-set("//MARKER@example.org/b.png" 1x)\'>b</p>',
      '<p style=\'@import "https://MARKER@example.org/c.css";\'>c</p>',
      '<p style=\'src: src("https://MARKER@example.org/d.woff")\'>d</p>',
      '<style>.a { background: image-set("https://MARKER:pw@example.org/a.png" 1x) }</style>',
      "<style>.b { background: -webkit-image-set('https://MARKER@example.org/b.png' 1x) }</style>",
      '<style>@import "https://MARKER@example.org/c.css";</style>',
      '<style>@font-face { src: src("https://MARKER@example.org/d.woff") }</style>',
    ].join('\n');
    const problems = userinfoProblems(PAGE_PATH, html);
    const styleUrl = (where) => `${PAGE_PATH}:${where}: style URL has userinfo`;
    assert.deepEqual(problems, [...['1:1', '2:1', '3:1', '4:1'].map((where) => at(where, 'style')), ...['5:1', '6:1', '7:1', '8:1'].map(styleUrl)]);
    assert.doesNotMatch(problems.join('\n'), /MARKER|example|pw/);
  });

  it('accepts a CSS string that is not a URL, and a clean @import or image-set() string', () => {
    const html = [
      '<p style=\'font-family: "Segoe UI", sans-serif; content: "→"\'>x</p> <p style=\'content: "url(img.png)"\'>y</p>',
      '<style>.a { font-family: "Segoe UI" } .b::before { content: "→" } .c::after { content: "mail a@b" }</style>',
      '<style>@import "https://example.org/x.css"; .d { background: image-set("https://example.org/a@b.png" 1x, "img.png" 2x) }</style>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
  });

  it('accepts a clean meta refresh and CSS url(), an @ after the host, data: URLs, and <style> look-alikes that load nothing', () => {
    const html = [
      '<meta http-equiv="refresh" content="0; url=https://example.org/a@b"> <meta http-equiv="refresh" content="30">',
      '<meta http-equiv="refresh" content="0; url=\'https://example.org/\'x@y">',
      '<p style="background: url(data:image/svg+xml;utf8,<svg/>) url(\'data:text/plain,a@b\') url(https://example.org/a@b.png)">x</p>',
      '<style>.a { background: url(&quot;https://author@example.org/&quot;) } .b { x: myurl(https://author@example.org/) }</style>',
      '<p>url(https://author@example.org/) as text</p>',
      '<style>/* url(https://author@example.org/) */</style>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
  });

  // An attribute is scanned as text, so userinfo in one that loads nothing is refused as well.
  it('reports look-alikes in attributes that load nothing: a meta that is not a refresh, a CSS string of prose', () => {
    const html = [
      '<meta name="refresh" content="0; url=https://author@example.org/"> <meta property="og:url" content="https://author@example.org/">',
      '<p style=\'content: "url(https://author@example.org/)"\'>x</p>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('1:1', 'content'), at('1:68', 'content'), at('2:1', 'style')]);
  });

  it('names neither the userinfo, the host nor the URL in a message', () => {
    const html = '<a href="https://author:secret@example.org/manual?token=MARKER">x</a>';
    const [problem, ...rest] = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(rest, []);
    assert.doesNotMatch(problem, /author|secret|example|MARKER|manual/);
  });

  it('accepts a clean page, an @ after the host, a scheme hasUserinfo does not judge, and userinfo in text', () => {
    const html = [
      '<a href="https://example.org/a@b">a</a>',
      '<a href="https://example.org/?q=a@b#c@d">b</a>',
      '<a href="mailto:a@b">m</a>',
      '<a href="/guides/x/#a@b">c</a>',
      '<img srcset="/a.png 1x, https://example.org/b@c.png 2x" src="/a.png" alt="">',
      '<p>https://author@example.org/manual as text</p>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
  });

  // Expressive Code's copy button stores a code block in `data-code`, its lines joined by U+007F (DEL). The getting-started
  // guide's PowerShell block holds `"system":"http://loinc.org"` on one line and a here-string terminator `"@` on a later
  // one; read as one authority, the `@` is a false positive. A real URL with userinfo in a code line is still refused.
  // Only Expressive Code's own attribute is split: a <button> in a `copy` <div> inside an `expressive-code` container,
  // as dist/ holds it; a data-code anywhere else is a hand-written value like any other.
  describe('a data-code attribute of Expressive Code, its lines joined by DEL', () => {
    const DEL = '\u007F';
    const encode = (lines) => lines.join(DEL).replaceAll('"', '&quot;');
    const codeBlock = (...lines) => `<div data-code="${encode(lines)}">x</div>`;
    // The structure of a code block in dist/ (dist/index.html, Expressive Code under Starlight).
    const expressiveCode = (...lines) =>
      `<div class="expressive-code"><figure class="frame not-content"><figcaption class="header"></figcaption><pre data-language="powershell"><code><div class="ec-line"><div class="code">x</div></div></code></pre><div class="copy"><div aria-live="polite"></div><button title="Copy to clipboard" data-copied="Copied!" data-code="${encode(lines)}"><div></div></button></div></figure></div>`;
    const SNIPPET = ['$body = @"', '{"system":"http://loinc.org","code":"1234-5"}', '"@', 'Invoke-RestMethod -Body $body'];
    const BUTTON_AT = '1:255';

    it("reports nothing for a URL on one line and a `\"@` on a later one in Expressive Code's copy button", () => {
      assert.deepEqual(userinfoProblems(PAGE_PATH, expressiveCode(...SNIPPET)), []);
    });

    it("still reports real userinfo on a single code line of Expressive Code's button, alone or among DEL-joined lines", () => {
      assert.deepEqual(userinfoProblems(PAGE_PATH, expressiveCode('curl https://user:pw@host/')), [at(BUTTON_AT, 'data-code')]);
      assert.deepEqual(userinfoProblems(PAGE_PATH, expressiveCode(...SNIPPET.slice(0, 2), 'curl https://user:pw@host/', ...SNIPPET.slice(2))), [at(BUTTON_AT, 'data-code')]);
    });

    it('does not split a data-code outside that structure: it is read whole, a DEL no boundary', () => {
      assert.deepEqual(userinfoProblems(PAGE_PATH, codeBlock(...SNIPPET)), [at('1:1', 'data-code')]);
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<button data-code="${encode(SNIPPET)}">c</button>`), [at('1:1', 'data-code')], 'a button outside Expressive Code');
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<div class="copy"><button data-code="${encode(SNIPPET)}">c</button></div>`), [at('1:19', 'data-code')], 'a copy div outside Expressive Code');
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<div class="expressive-code"><div class="frame"><button data-code="${encode(SNIPPET)}">c</button></div></div>`), [at('1:49', 'data-code')], 'a button not in a copy div');
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<div class="expressive-code"><div class="copy"><p data-code="${encode(SNIPPET)}">c</p></div></div>`), [at('1:48', 'data-code')], 'not a button');
    });

    // Whether an element is inside Expressive Code is carried down the tree walk, not found by walking each copy
    // button's ancestors again, which is quadratic in a chain of copy buttons each nested in the last.
    it('decides Expressive Code for many nested copy buttons under one deep chain in linear time', () => {
      const page = (depth) => {
        const chain = '<div class="a b c d"><div class="copy"><button>b</button></div>'.repeat(depth);
        return `<div class="expressive-code">${chain}<div class="copy"><button data-code="${encode(SNIPPET)}">c</button></div>${'</div>'.repeat(depth)}</div>`;
      };
      assert.deepEqual(userinfoProblems(PAGE_PATH, page(10_000)), []);
      assertLinear((size) => {
        const html = page(size);
        return () => userinfoProblems(PAGE_PATH, html);
      }, 10_000, 'nested copy buttons');
    });
  });

  // A DEL or C0 control is no boundary of an authority (a browser percent-encodes one into userinfo), so such a URL is
  // reported wherever it sits in a larger value of any attribute but `data-code`, which is split into lines.
  it('reports a DEL or a C0 control inside the userinfo of a URL, alone or embedded in a larger value', () => {
    for (const control of ['\u007F', '\u0001', '\u001F']) {
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<a href="https://u${control}:p@host/">x</a>`), [at('1:1', 'href')], JSON.stringify(control));
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<p title="x https://u${control}:p@host/">x</p>`), [at('1:1', 'title')], JSON.stringify(control));
    }
  });

  it('splits no attribute but data-code at a DEL', () => {
    assert.deepEqual(userinfoProblems(PAGE_PATH, '<p data-src="x https://u\u007F:p@host/">x</p>'), [at('1:1', 'data-src')]);
    assert.deepEqual(userinfoProblems(PAGE_PATH, '<p data-code-x="x https://u\u007F:p@host/">x</p>'), [at('1:1', 'data-code-x')]);
  });

  // The parser merges a stray <body> tag's attributes into the body it implied, which has no source position.
  it('reports an element without a source position by page only, with no line:column', () => {
    assert.deepEqual(userinfoProblems(PAGE_PATH, '<div></div><body href="https://author@example.org/">'), [`${PAGE_PATH}: href attribute has userinfo`]);
  });

  it('escapes the page path', () => {
    assert.deepEqual(userinfoProblems('dist/a\x1b[2J/index.html', '<a href="https://author@example.org/">x</a>'), [
      'dist/a\\x1b[2J/index.html:1:1: href attribute has userinfo',
    ]);
  });

  // The scan reads parse5's tree with a stack, so a page too deep for hast (repoLinkProblems reports it as unparsable)
  // is still scanned; a parser failure would be reported by page and a fixed reason, never the parser message.
  it('scans a page nested too deep for hast', () => {
    assert.deepEqual(userinfoProblems(PAGE_PATH, `<a href="https://author@example.org/">x</a>${DEEP}`), [`${PAGE_PATH}:1:1: href attribute has userinfo`]);
  });

  // A URL also loads from an attribute the sync's URL rules do not know, or from inside a data: URL, so every attribute
  // value is scanned for userinfo as text, failing closed, with each CSS url and string in it and each data: payload
  // decoded. One problem per attribute, by position, attribute name and a fixed reason; never the value.
  describe('every attribute is scanned, failing closed', () => {
    const URL = 'https://MARKER:pw@example.org/a.png';
    const b64 = (text) => Buffer.from(text, 'latin1').toString('base64');
    const HAS = 'has userinfo';
    const DATA = 'has a data: URL with userinfo';
    const BOUND = 'has a data: URL that decodes past the scan bounds (1 MiB decoded, 4 levels of nesting), so it is refused unscanned';
    // A data: URL `levels` deep, each level an HTML page whose iframe loads the next, the last an image of `src`.
    const nested = (levels, src) =>
      levels === 1 ? `data:text/html;base64,${b64(`<img src='${src}'>`)}` : `data:text/html;base64,${b64(`<iframe src="${nested(levels - 1, src)}"></iframe>`)}`;
    // `//MARKER@example.org/` in base64, split by a space at a 4-character boundary: one payload to a base64 decoder.
    const SPLIT_B64 = b64('//MARKER@example.org/').replace(/^(.{8})/, '$1 ');

    // [channel, page, where the element starts, attribute, reason]
    for (const [channel, html, where, attribute, reason] of [
      ['iframe srcdoc', `<iframe srcdoc="<img src='${URL}'>"></iframe>`, ':1:1', 'srcdoc', HAS],
      ['iframe srcdoc, entity-encoded', '<iframe srcdoc="&lt;img src=&apos;//MARKER&#64;example.org/a.png&apos;&gt;"></iframe>', ':1:1', 'srcdoc', HAS],
      // The srcdoc document's own character references are decoded when it is read as HTML.
      ['iframe srcdoc, references in the document', '<iframe srcdoc="&lt;img src=&apos;https:&amp;#47;&amp;#47;MARKER&amp;#64;example.org/a.png&apos;&gt;"></iframe>', ':1:1', 'srcdoc', HAS],
      ['object data data:text/html, a reference in the payload', '<object data="data:text/html,<img src=\'https://MARKER&amp;#64;example.org/a.png\'>"></object>', ':1:1', 'data', DATA],
      ['img src data: in a declared UTF-16 charset', `<img src="data:text/plain;charset=utf-16le;base64,${Buffer.from(URL, 'utf16le').toString('base64')}">`, ':1:1', 'src', DATA],
      ['link href data:text/css with @import', `<link rel="stylesheet" href="data:text/css,@import '${URL}';">`, ':1:1', 'href', HAS],
      // The CSS escape is read in the data: URL's payload, which is scanned a level down, plain as it is.
      ['link href data:text/css with @import, CSS-escaped', "<link rel=\"stylesheet\" href=\"data:text/css,@import 'https://MARKER\\40 example.org/x.css';\">", ':1:1', 'href', DATA],
      ['link href data:text/css with @import, percent-encoded', '<link rel="stylesheet" href="data:text/css,@import%20\'https://MARKER%3Apw%40example.org/x.css\';">', ':1:1', 'href', DATA],
      ['object data data:text/html', `<object data="data:text/html,<img src='${URL}'>"></object>`, ':1:1', 'data', HAS],
      ['object data data:text/html, base64', `<object data="data:text/html;base64,${b64(`<img src='${URL}'>`)}"></object>`, ':1:1', 'data', DATA],
      ['svg fill', `<svg><rect fill="url(${URL}#p)"/></svg>`, ':1:6', 'fill', HAS],
      ['svg fill, CSS-escaped', '<svg><rect fill="url(https://MARKER\\40 example.org/p.svg#p)"/></svg>', ':1:6', 'fill', HAS],
      ['svg mask', `<svg><rect mask="url(${URL}#m)"/></svg>`, ':1:6', 'mask', HAS],
      ['svg filter', `<svg><rect filter="url(${URL}#f)"/></svg>`, ':1:6', 'filter', HAS],
      ['svg clip-path', `<svg><rect clip-path="url(${URL}#c)"/></svg>`, ':1:6', 'clip-path', HAS],
      ['svg marker-start', `<svg><path marker-start="url(${URL}#m)"/></svg>`, ':1:6', 'marker-start', HAS],
      ['svg marker-mid', `<svg><path marker-mid="url(${URL}#m)"/></svg>`, ':1:6', 'marker-mid', HAS],
      ['svg marker-end', `<svg><path marker-end="url(${URL}#m)"/></svg>`, ':1:6', 'marker-end', HAS],
      ['svg cursor', `<svg><rect cursor="url(${URL}), auto"/></svg>`, ':1:6', 'cursor', HAS],
      ['html manifest', `<html manifest="${URL}"></html>`, ':1:1', 'manifest', HAS],
      // The parser merges a later <html> tag's attributes into the root element it implied, which has no source position.
      ['html manifest after content', `<p>x</p><html manifest="${URL}">`, '', 'manifest', HAS],
      ['an unknown attribute', `<div data-src="${URL}">x</div>`, ':1:1', 'data-src', HAS],
      // The parser's raw attributes are scanned, not hast's properties: hast splits a list attribute into tokens, and
      // maps `arialabel` and `aria-label` (in any case) to one property, keeping only the last.
      ['a class list', '<p class="a //MARKER@example.org b">x</p>', ':1:1', 'class', HAS],
      ['a class list holding a base64 payload across its tokens', `<p class="a data:;base64,${SPLIT_B64} b">x</p>`, ':1:1', 'class', DATA],
      ['an attribute hast drops for a later one it names alike', `<p ARIALABEL="${URL}" aria-label="clean">x</p>`, ':1:1', 'arialabel', HAS],
      ['an attribute a stray <body> merges onto the body, which hast drops', `<p>x</p><body arialabel="${URL}" aria-label="clean">`, '', 'arialabel', HAS],
      ['a title', `<a title="${URL}">t</a>`, ':1:1', 'title', HAS],
      ['a template', `<template><p title="${URL}">x</p></template>`, ':1:11', 'title', HAS],
      ['a data: URL nested in a data: URL', `<object data="${nested(2, URL)}"></object>`, ':1:1', 'data', DATA],
      ['a data: URL nested 4 deep', `<object data="${nested(4, URL)}"></object>`, ':1:1', 'data', DATA],
      ['a data: URL nested 5 deep, clean', `<object data="${nested(5, 'https://example.org/a.png')}"></object>`, ':1:1', 'data', BOUND],
      ['a data: URL over 1 MiB decoded, clean', `<img src="data:text/plain;base64,${'QUFB'.repeat(350_000)}">`, ':1:1', 'src', BOUND],
    ]) {
      it(`reports userinfo in ${channel}`, () => {
        assert.deepEqual(userinfoProblems(PAGE_PATH, html), [`${PAGE_PATH}${where}: ${attribute} attribute ${reason}`]);
      });
    }

    it('reports each attribute once, in order, however many URLs in it have userinfo', () => {
      const html = `<img src="${URL}" srcset="${URL} 1x, ${URL} 2x" alt="${URL}" title="clean">`;
      assert.deepEqual(userinfoProblems(PAGE_PATH, html), ['src', 'srcset', 'alt'].map((name) => `${PAGE_PATH}:1:1: ${name} attribute ${HAS}`));
    });

    it('scans a 200k adversarial attribute value in linear time', () => {
      const piece = "//a/ https:x/ http:/y ///z data:;base64,QQ== data:,%41 url(c\\41) 'd' \\\\e ";
      const page = (size, suffix = '') => `<p title="${piece.repeat(Math.ceil(size / piece.length)).slice(0, size)}${suffix}">x</p>`;
      assert.deepEqual(userinfoProblems(PAGE_PATH, page(200_000)), []);
      assert.deepEqual(userinfoProblems(PAGE_PATH, page(200_000, '//MARKER@example.org/')), [`${PAGE_PATH}:1:1: title attribute ${HAS}`]);
      assertLinear((size) => {
        const html = page(size);
        return () => userinfoProblems(PAGE_PATH, html);
      }, 200_000, 'built page attribute scan');
    });

    it('accepts a clean page, an @ that is not in an authority, and clean data: URLs', () => {
      const html = [
        '<p alt="Contact a@b" title="see https://example.org/a@b">x</p> <a href="mailto:a@b">m</a>',
        `<object data="${nested(4, 'https://example.org/a.png')}"></object>`,
        '<img src="data:image/svg+xml,%3Csvg xmlns=\'http://www.w3.org/2000/svg\'%3E%3C/svg%3E" alt="">',
        '<svg><rect fill="url(#p)" clip-path="url(https://example.org/c.svg#c)"/></svg>',
      ].join('\n');
      assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
    });

    it('names an attribute whose name is not printable by a fixed phrase', () => {
      assert.deepEqual(userinfoProblems(PAGE_PATH, `<p x\x1b[2J="${URL}">x</p>`), [`${PAGE_PATH}:1:1: (unprintable name) attribute ${HAS}`]);
    });
  });
});

// F211: published pages name no agent. A name is matched in visible text only, as a whole capitalised word; the report
// gives where it starts and the name, which is from the fixed list, never the text around it.
describe('agentNameProblems', () => {
  const PAGE_PATH = 'dist/guides/x/index.html';
  const NAMES = [
    'Anvil', 'Auk', 'Bison', 'Cormorant', 'Falcon', 'Gannet', 'Heron', 'Ibis', 'Kite', 'Merlin', 'Petrel', 'Rook', 'Tern', 'Wren',
    'Osprey', 'Plover', 'Shrike', 'Bunting', 'Curlew', 'Egret', 'Dunlin', 'Harrier', 'Godwit', 'Finch', 'Siskin', 'Linnet', 'Avocet',
  ];
  const at = (where, name) => `${PAGE_PATH}:${where}: names agent ${name}`;

  it('reports a name in text by page, line:column of the name and the name, never the text around it', () => {
    const problems = agentNameProblems(PAGE_PATH, '<p>Owner: Tern</p>\n<ul>\n  <li>reviewed by\n  Wren, and Tern\'s notes</li></ul>');
    assert.deepEqual(problems, [at('1:11', 'Tern'), at('4:3', 'Wren'), at('4:13', 'Tern')]);
    assert.doesNotMatch(problems.join('\n'), /Owner|reviewed|notes/);
  });

  it('reports each listed name', () => {
    for (const name of NAMES) {
      assert.deepEqual(agentNameProblems(PAGE_PATH, `<p>${name}</p>`), [at('1:4', name)], name);
    }
  });

  // Text is read as a browser shows it, so a name spelled with a character reference is found; its position in the
  // source is not the decoded one, so it is given where its text starts.
  it('reports a name spelled with a character reference, where its text starts', () => {
    assert.deepEqual(agentNameProblems(PAGE_PATH, '<p>a &amp; T&#101;rn</p>'), [at('1:4', 'Tern')]);
  });

  // Within one text node written as shown, a name's line and column follow the source's line feeds; after a CR LF the
  // parser's text no longer matches the source, so each name is given where the text starts.
  it('reports each of several names in one text node by its own line and column', () => {
    assert.deepEqual(agentNameProblems(PAGE_PATH, '<p>Tern Wren\n  Kite\n\nIbis, Rook Auk\n</p>'), [
      at('1:4', 'Tern'), at('1:9', 'Wren'), at('2:3', 'Kite'), at('4:1', 'Ibis'), at('4:7', 'Rook'), at('4:12', 'Auk'),
    ]);
    assert.deepEqual(agentNameProblems(PAGE_PATH, '<p>Tern\r\n  Wren\r\nKite</p>'), [at('1:4', 'Tern'), at('1:4', 'Wren'), at('1:4', 'Kite')]);
  });

  // One pass over the text: a name's position is found by advancing from the one before, not by rescanning from the
  // start (20,000 names in a node took 0.7 s, 40,000 took 2.8 s).
  it('reports 40,000 names in one text node in linear time', () => {
    const page = (size) => `<p>${'Tern Wren\n'.repeat(size)}</p>`;
    const problems = agentNameProblems(PAGE_PATH, page(20_000));
    assert.equal(problems.length, 40_000);
    assert.deepEqual([problems[0], problems[1], problems[2], problems[39_999]], [at('1:4', 'Tern'), at('1:9', 'Wren'), at('2:1', 'Tern'), at('20000:6', 'Wren')]);
    assertLinear((size) => {
      const html = page(size);
      return () => agentNameProblems(PAGE_PATH, html);
    }, 20_000, 'positions of reported names');
  });

  // The title is shown in the tab and in search results; <noscript> text is shown without JavaScript.
  it('reports a name in the title and in <noscript> text', () => {
    assert.deepEqual(agentNameProblems(PAGE_PATH, '<head><title>Kite</title></head><body><noscript><p>Ibis</p></noscript></body>'), [at('1:14', 'Kite'), at('1:52', 'Ibis')]);
  });

  it('does not match a name in an attribute, script, style, template or comment, in lowercase, plural or inside a word', () => {
    const html = [
      '<h2 id="fhir-connect-operations-api-contract-for-bison-task-23">FHIR Connect operations</h2>',
      '<a href="#fhir-connect-operations-api-contract-for-bison-task-23">the contract</a>',
      '<abbr title="Kite">k</abbr> <p data-agent="Heron" aria-label="Rook" class="Wren">x</p> <img alt="Merlin" src="x.png">',
      '<p>Bisons and Kites, a lowercase kite and bison, Ternary, KiteProbe, MerlinX</p>',
      '<p>Ospreys, a lowercase osprey, Finches, Linnets, OspreyProbe, Plovers</p>',
      '<p>Avocets, a lowercase avocet, AvocetProbe</p>',
      '<script>const Tern = "Wren";</script> <style>.Wren::after { content: "Tern" }</style>',
      '<template><p>Owner: Tern</p></template> <!-- Owner: Tern --> <noscript><style>.Ibis{}</style></noscript>',
    ].join('\n');
    assert.deepEqual(agentNameProblems(PAGE_PATH, html), []);
  });

  it('escapes the page path', () => {
    assert.deepEqual(agentNameProblems('dist/a\x1b[2J/index.html', '<p>Tern</p>'), ['dist/a\\x1b[2J/index.html:1:4: names agent Tern']);
  });
});

// main() runs this over dist/; it is tested on a temporary folder so the per-page wiring is covered, not only the
// per-page checks.
describe('checkDist', () => {
  const tracked = { files: new Set(['README.md']), directories: new Set(['.']) };
  // checkDist(dist) on a temporary dist holding `pages`, removed afterwards.
  const checkPages = async (pages) => {
    const dist = mkdtempSync(path.join(tmpdir(), 'check-build-dist-'));
    try {
      for (const [page, html] of Object.entries(pages)) {
        mkdirSync(path.dirname(path.join(dist, page)), { recursive: true });
        writeFileSync(path.join(dist, page), html);
      }
      return await checkDist(dist, { tracked });
    } finally {
      rmSync(dist, { recursive: true, force: true });
    }
  };

  // Spreading a page's problems into one push() passes each as an argument, so a page with more than the engine's
  // argument limit threw a RangeError instead of reporting them.
  it('reports every problem of a page that has more than a call can take as arguments', async () => {
    const result = await checkPages({ 'index.html': `<!doctype html>\n<p>${'Wren '.repeat(200_000)}</p>` });
    assert.equal(result.problems.length, 200_000);
    assert.equal(result.problems[0], 'dist/index.html:2:4: names agent Wren');
  });

  it('walks every HTML page of dist, reports a userinfo URL by dist/ page, line:column and a fixed reason, and counts pages and repository links', async () => {
    const result = await checkPages({
      'index.html': `<!doctype html>\n<p>Clean <a href="${REPO}/blob/main/README.md">readme</a></p>`,
      'guides/bad/index.html': '<!doctype html>\n<p>x</p>\n  <a href="https://u@example.org/">x</a>',
      'assets/site.css': 'a { background: url(https://u@example.org/not-html.png) }',
    });
    assert.deepEqual(result, {
      problems: ['dist/assets/site.css:1:17: CSS URL or string has userinfo', 'dist/guides/bad/index.html:3:3: href attribute has userinfo'],
      pageCount: 2,
      stylesheetCount: 1,
      repoLinkCount: 1,
    });
  });

  // A stylesheet in dist (Starlight's, Expressive Code's, a hand-written one) loads its url()s and strings as a <style>
  // element's would, so each is read by the CSS tokenizer and judged the same way; one problem per file, where the
  // first URL or string with userinfo starts (CR LF and CR count as one line break), never the URL.
  it('reads every CSS file in dist as a <style> is read, reporting the first URL or string with userinfo by file and line:column', async () => {
    const result = await checkPages({
      'index.html': '<p>a</p>',
      '_astro/a.css': '.a{background:url("data:image/png;base64,AA")}\r\n.b{background:image-set("https://MARKER:pw@example.org/a.png" 1x)}\r\n.c{x:url(//MARKER@example.org/)}',
      '_astro/nested/b.css': '/* https://MARKER@example.org/ in a comment */\r.b{mask:URL( \'//MARKER\\40 example.org/m.svg\' )}',
      'c.css': '@import "https://MARKER@example.org/x.css";',
      'clean.css': '.a{background:url(https://example.org/a@b.png)} .b::after{content:"mail a@b"} .c{font-family:"Segoe UI"}',
      'not-css.css.map': '{"x":"https://MARKER@example.org/"}',
    });
    assert.deepEqual(result.problems, [
      'dist/_astro/a.css:2:25: CSS URL or string has userinfo',
      'dist/_astro/nested/b.css:2:9: CSS URL or string has userinfo',
      'dist/c.css:1:9: CSS URL or string has userinfo',
    ]);
    assert.equal(result.stylesheetCount, 4);
    assert.doesNotMatch(result.problems.join('\n'), /MARKER|example|pw/);
  });

  // CSS Syntax decodes a stylesheet by its bytes: a BOM (UTF-8, UTF-16LE, UTF-16BE) wins; else an `@charset "…";` at
  // byte 0 names the encoding, a UTF-16 label there meaning UTF-8 (the rule itself is ASCII); else UTF-8. An unknown
  // label falls back to UTF-8, as a browser does on a UTF-8 page. ISO-2022-JP's `ESC ( B` decodes to nothing, so only
  // that reading spells `//` in `https:/<ESC>(B/MARKER:pw@h/`.
  it('decodes a stylesheet by its BOM, then its @charset rule, then as UTF-8, before reading it', async () => {
    const css = '.a{background:url(https://MARKER:pw@example.org/a.png)}';
    const hidden = '.a{background:url("https:/\u001B(B/MARKER:pw@h/a.png")}';
    const result = await checkPages({
      'index.html': '<p>a</p>',
      'utf16le.css': Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(css, 'utf16le')]),
      'utf16be.css': Buffer.concat([Buffer.from([0xfe, 0xff]), Buffer.from(css, 'utf16le').swap16()]),
      'utf8bom.css': Buffer.concat([Buffer.from([0xef, 0xbb, 0xbf]), Buffer.from(css)]),
      'charset.css': `@charset "iso-2022-jp";\n${hidden}`,
      'charset-utf16.css': `@charset "UTF-16";\n${css}`,
      'charset-unknown.css': `@charset "x-no-such-charset";\n${css}`,
      'charset-not-first.css': ` @charset "iso-2022-jp";\n${hidden}`,
    });
    assert.deepEqual(result.problems, [
      'dist/charset-unknown.css:2:15: CSS URL or string has userinfo',
      'dist/charset-utf16.css:2:15: CSS URL or string has userinfo',
      'dist/charset.css:2:15: CSS URL or string has userinfo',
      'dist/utf16be.css:1:15: CSS URL or string has userinfo',
      'dist/utf16le.css:1:15: CSS URL or string has userinfo',
      'dist/utf8bom.css:1:15: CSS URL or string has userinfo',
    ]);
    assert.equal(result.stylesheetCount, 7);
  });

  it('reports a page whose text names an agent, by dist/ page, line:column and the name', async () => {
    const result = await checkPages({ 'a/index.html': '<p id="bison">clean</p>', 'b/index.html': '<main>\n<p>Owner: Tern</p></main>' });
    assert.deepEqual(result.problems, ['dist/b/index.html:2:11: names agent Tern']);
  });

  it('reports nothing for a dist of clean pages', async () => {
    const result = await checkPages({ 'a/index.html': '<p>a</p>', 'b/index.html': '<a href="https://example.org/a@b">b</a>' });
    assert.deepEqual(result, { problems: [], pageCount: 2, stylesheetCount: 0, repoLinkCount: 0 });
  });
});
