import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, it } from 'node:test';
import { checkDist, conformancePageProblems, repoLinkProblems, showPath, syncedPageTitleProblems, userinfoProblems } from './check-build.mjs';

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

  // `data` is a URL only on <object> (the sync's appliesTo); elsewhere, and in a custom data-* attribute, it is not one.
  it('judges data on <object> only, as the sync does, and never a data-* attribute', () => {
    const html = [
      '<object data="https://author@example.org/o.svg"></object>',
      '<div data="https://author@example.org/d">d</div>',
      '<embed data="https://author@example.org/e">',
      '<div data-src="https://author@example.org/s" data-href="//author@example.org/h">s</div>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), [at('1:1', 'data')]);
  });

  // A meta refresh navigates to its URL and a CSS url() loads one, so a credential there is published as surely as in
  // an attribute. Both are reported once per element, by position and a fixed reason.
  it('reports a meta refresh URL with userinfo, with or without url=, in any case and quoting', () => {
    const html = [
      '<meta http-equiv="refresh" content="0; url=https://MARKER@example.org/">',
      '<meta HTTP-EQUIV="Refresh" content="5;URL = \'//MARKER:pw@example.org/x\'">',
      '<meta http-equiv="refresh" content="0, https://MARKER@example.org/">',
      '<meta http-equiv="refresh" content="0; url=&quot;https://MARKER@example.org/">',
    ].join('\n');
    const problems = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(problems, ['1:1', '2:1', '3:1', '4:1'].map((where) => `${PAGE_PATH}:${where}: meta refresh URL has userinfo`));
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
      '<p style="background: \\75 rl(https://MARKER@example.org/f.png)">f</p>',
    ].join('\n');
    const problems = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(problems, ['1:1', '2:1', '3:1', '6:11', '7:1'].map((where) => `${PAGE_PATH}:${where}: style URL has userinfo`));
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
    assert.deepEqual(problems, ['1:1', '2:1', '3:1', '4:1', '5:1', '6:1', '7:1', '8:1'].map((where) => `${PAGE_PATH}:${where}: style URL has userinfo`));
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

  it('accepts a clean meta refresh and CSS url(), an @ after the host, data: URLs, and look-alikes that are not refreshes or url() calls', () => {
    const html = [
      '<meta http-equiv="refresh" content="0; url=https://example.org/a@b"> <meta http-equiv="refresh" content="30">',
      '<meta http-equiv="refresh" content="0; url=\'https://example.org/\'x@y">',
      '<meta name="refresh" content="0; url=https://author@example.org/"> <meta property="og:url" content="https://author@example.org/">',
      '<p style="background: url(data:image/svg+xml;utf8,<svg/>) url(\'data:text/plain,a@b\') url(https://example.org/a@b.png)">x</p>',
      '<style>.a { background: url(&quot;https://author@example.org/&quot;) } .b { x: myurl(https://author@example.org/) }</style>',
      '<p>url(https://author@example.org/) as text</p>',
      '<p style=\'content: "url(https://author@example.org/)"\'>x</p> <style>/* url(https://author@example.org/) */</style>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
  });

  it('names neither the userinfo, the host nor the URL in a message', () => {
    const html = '<a href="https://author:secret@example.org/manual?token=MARKER">x</a>';
    const [problem, ...rest] = userinfoProblems(PAGE_PATH, html);
    assert.deepEqual(rest, []);
    assert.doesNotMatch(problem, /author|secret|example|MARKER|manual/);
  });

  it('accepts a clean page, an @ after the host, and a scheme hasUserinfo does not judge', () => {
    const html = [
      '<a href="https://example.org/a@b">a</a>',
      '<a href="https://example.org/?q=a@b#c@d">b</a>',
      '<a href="mailto:a@b">m</a>',
      '<a href="/guides/x/#a@b">c</a>',
      '<img srcset="/a.png 1x, https://example.org/b@c.png 2x" src="/a.png" alt="">',
      '<p>https://author@example.org/manual as text</p>',
      '<a title="https://author@example.org/x">t</a>',
    ].join('\n');
    assert.deepEqual(userinfoProblems(PAGE_PATH, html), []);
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

  it('reports a page the HTML parser fails on by page and a fixed reason, never the parser message', () => {
    assert.deepEqual(userinfoProblems(PAGE_PATH, `<a href="https://author@example.org/">x</a>${DEEP}`), [`${PAGE_PATH}: ${UNPARSABLE}`]);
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

  it('walks every HTML page of dist, reports a userinfo URL by dist/ page, line:column and a fixed reason, and counts pages and repository links', async () => {
    const result = await checkPages({
      'index.html': `<!doctype html>\n<p>Clean <a href="${REPO}/blob/main/README.md">readme</a></p>`,
      'guides/bad/index.html': '<!doctype html>\n<p>x</p>\n  <a href="https://u@example.org/">x</a>',
      'assets/site.css': 'a { background: url(https://u@example.org/not-html.png) }',
    });
    assert.deepEqual(result, { problems: ['dist/guides/bad/index.html:3:3: href attribute has userinfo'], pageCount: 2, repoLinkCount: 1 });
  });

  it('reports nothing for a dist of clean pages', async () => {
    const result = await checkPages({ 'a/index.html': '<p>a</p>', 'b/index.html': '<a href="https://example.org/a@b">b</a>' });
    assert.deepEqual(result, { problems: [], pageCount: 2, repoLinkCount: 0 });
  });
});
