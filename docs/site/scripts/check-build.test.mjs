import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { conformancePageProblems, repoLinkProblems, showPath, syncedPageTitleProblems } from './check-build.mjs';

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
