import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, describe, it } from 'node:test';
import { listTrackedPaths } from '../../scripts/sync-docs.mjs';
import { CONFIGURED_SUITE_IDS, evidenceHref, parseConformanceReport, referenceHref, summarizeReport } from './conformance.mjs';

// The committed report (docs/conformance-report.json), the page's single source. Only its structure is asserted: its
// values change with every run, and check-build compares the built page with them.
const LIVE_REPORT_TEXT = readFileSync(new URL('../../../conformance-report.json', import.meta.url), 'utf8');
// A small, valid report every other test starts from (10 tests in 3 suites, 5 named exceptions, one variant).
const FIXTURE_TEXT = readFileSync(new URL('./fixtures/report.json', import.meta.url), 'utf8');
const fixtureReport = () => JSON.parse(FIXTURE_TEXT);
const BLOB = 'https://github.com/brendankowitz/ignixa-openehr/blob/main/';
const TREE = 'https://github.com/brendankowitz/ignixa-openehr/tree/main/';

/** The fixture report with `mutate` applied to a fresh copy. */
const mutated = (mutate) => {
  const report = fixtureReport();
  mutate(report);
  return report;
};

const outcomeCounts = (tests) => ({
  total: tests.length,
  passed: tests.filter((t) => t.outcome === 'pass').length,
  failed: tests.filter((t) => t.outcome === 'fail').length,
  namedExceptions: tests.filter((t) => t.outcome === 'named-exception').length,
  skipped: tests.filter((t) => t.outcome === 'skip').length,
});

const findException = (r, id) => r.namedExceptions.find((e) => e.id === id);
const findTest = (r, id) => r.suites.flatMap((s) => s.tests).find((t) => t.id === id);

/** Recomputes every suite summary and the top-level summary from the tests, as the runner does. */
const recount = (r) => {
  for (const suite of r.suites) suite.summary = outcomeCounts(suite.tests);
  r.summary = outcomeCounts(r.suites.flatMap((s) => s.tests));
};

describe('the committed report', () => {
  // Only through the validator: it already checks each suite summary against its tests' outcomes, so what is asserted
  // here is what the page renders from.
  it('passes the validator, its summary adds up over its suites, every suite ran tests, and it holds both runner checks', () => {
    const summary = parseConformanceReport(LIVE_REPORT_TEXT, 'docs/conformance-report.json');
    const { total, passed, failed, namedExceptions, skipped } = summary.summary;
    assert.equal(total, passed + failed + namedExceptions + skipped);
    const keys = Object.keys(summary.summary);
    assert.deepEqual(summary.summary, Object.fromEntries(keys.map((key) => [key, summary.suites.reduce((sum, suite) => sum + suite.summary[key], 0)])));
    assert.ok(summary.suites.length > 0 && summary.suites.every((suite) => suite.summary.total > 0));
    assert.deepEqual(
      summary.runnerChecks.map((c) => c.id),
      ['tenant-zero-unreachable', 'tenant-isolation'],
    );
  });
});

describe('summarizeReport on the fixture report', () => {
  const raw = fixtureReport();
  const summary = summarizeReport(raw);

  it('carries the totals and the per-suite summaries through', () => {
    assert.deepEqual(summary.summary, { total: 10, passed: 5, failed: 0, namedExceptions: 4, skipped: 1 });
    assert.deepEqual(
      summary.suites.map(({ id, title, summary: s }) => ({ id, title, summary: s })),
      raw.suites.map(({ id, title, summary: s }) => ({ id, title, summary: s })),
    );
    assert.deepEqual(summary.summary, outcomeCounts(raw.suites.flatMap((s) => s.tests)));
  });

  it('lists both runner checks, tenant-zero-unreachable first', () => {
    assert.deepEqual(
      summary.runnerChecks.map((c) => c.id),
      ['tenant-zero-unreachable', 'tenant-isolation'],
    );
  });

  it('groups every named exception exactly once by category, in category order', () => {
    const order = ['spec-deviation', 'out-of-scope', 'upstream-defect', 'upstream-not-ready', 'sut-configuration'];
    const categories = summary.exceptionGroups.map((g) => g.category);
    assert.deepEqual(categories, order.filter((c) => categories.includes(c)));
    const ids = summary.exceptionGroups.flatMap((g) => g.exceptions.map((e) => e.id)).sort();
    assert.deepEqual(ids, raw.namedExceptions.map((e) => e.id).sort());
    for (const group of summary.exceptionGroups) {
      assert.ok(group.exceptions.every((e) => e.category === group.category));
    }
  });

  it('carries a reference and an evidence path as the text to show; links are built separately from them', () => {
    const exceptions = summary.exceptionGroups.flatMap((g) => g.exceptions);
    const ne002 = exceptions.find((e) => e.id === 'NE-002').reference;
    const ne005 = exceptions.find((e) => e.id === 'NE-005').evidence;
    const ne003 = exceptions.find((e) => e.id === 'NE-003').reference;
    assert.deepEqual(ne002, { text: 'src/Application/Ignixa.OpenEhr.Api/README.md#deviations-from-the-specification' });
    assert.deepEqual(ne005, { text: 'test/conformance/evidence/ne-005-not-run.json' });
    assert.deepEqual(ne003, { text: 'https://specifications.openehr.org/releases/ITS-REST/latest/definition.html' });
    assert.equal(referenceHref(ne002.text, { isTracked: TRACKED }), `${BLOB}${ne002.text}`);
    assert.equal(evidenceHref(ne005.text, { isTracked: TRACKED }), `${BLOB}${ne005.text}`);
    assert.equal(referenceHref(ne003.text, { isTracked: noGit }), ne003.text);
  });

  it('keeps a reference that is neither a repo path nor an http(s) URL as text without a link', () => {
    const reference = 'https://specifications.openehr.org/releases/ITS-REST/latest/ehr.html (computable/OAS/ehr-validation.openapi.yaml)';
    const ne003 = summarizeReport(mutated((r) => (r.namedExceptions[2].reference = reference))).exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-003');
    assert.deepEqual(ne003.reference, { text: reference });
    assert.equal(referenceHref(reference, { isTracked: TRACKED }), null);
  });

  it('describes the run configuration as rows', () => {
    const rows = Object.fromEntries(summary.configuration.map((r) => [r.setting, r.value]));
    assert.equal(rows['CNF profile'], raw.cnf.profile);
    assert.equal(rows['Server commit'], raw.server.commit);
    assert.equal(rows.Storage, raw.server.storage);
    assert.equal(rows.AQL, raw.server.aqlEnabled ? 'enabled' : 'disabled');
    for (const [key, value] of Object.entries(raw.server.compatibility)) {
      assert.equal(rows[`Compatibility: ${key}`], value);
    }
  });

  it('carries the runner adaptations with their counts and files', () => {
    assert.deepEqual(
      summary.adaptations.map((a) => a.id),
      ['RA-1', 'RA-2', 'RA-3', 'RA-4'],
    );
    assert.deepEqual(summary.adaptations[3].files, raw.runner.adaptations[3].files);
    assert.deepEqual(summary.adaptations[2].counts, [
      { label: 'Leaf files', value: 6 },
      { label: 'First tenant id', value: 1 },
    ]);
  });

  it('describes each variant by its configuration differences from the primary run', () => {
    assert.equal(summary.variants.length, 1);
    const [variant] = summary.variants;
    assert.equal(variant.label, 'SqlServer, AQL on');
    assert.equal(variant.identicalOutcomes, true);
    assert.deepEqual(variant.differences, [
      { setting: 'Storage', primary: 'InMemory', variant: 'SqlServer' },
      { setting: 'AQL', primary: 'disabled', variant: 'enabled' },
    ]);
  });

  it('reports no problems for a clean run', () => {
    assert.deepEqual(summary.problems, []);
  });

  it('accepts unknown extra keys, since the format is additive', () => {
    const report = mutated((r) => {
      r.futureKey = { anything: true };
      r.server.newSetting = 'x';
      r.suites[0].tests[0].extra = 1;
      r.namedExceptions[0].owner = 'someone';
    });
    assert.deepEqual(summarizeReport(report).summary, raw.summary);
  });

  it('accepts a report without variants', () => {
    assert.deepEqual(summarizeReport(mutated((r) => delete r.variants)).variants, []);
  });
});

describe('parseConformanceReport', () => {
  it('parses and summarizes the report text', () => {
    assert.deepEqual(parseConformanceReport(FIXTURE_TEXT, 'docs/conformance-report.json').summary, fixtureReport().summary);
  });

  it('fails on invalid JSON, naming the source', () => {
    assert.throws(() => parseConformanceReport('{ "schemaVersion": ', 'docs/conformance-report.json'), /docs\/conformance-report\.json is not valid JSON$/);
  });

  // The build log is public: the parser's own message can quote the malformed input, so it is never forwarded.
  it('fails on invalid JSON without quoting any of it or adding a location', () => {
    const source = 'docs/conformance-report.json';
    const message = (text) => {
      try {
        parseConformanceReport(text, source);
      } catch (error) {
        return error.message;
      }
      assert.fail('expected the text to be rejected');
    };
    const expected = 'Invalid conformance report: docs/conformance-report.json is not valid JSON';
    for (const text of ['MARKERTEXT', '{ "a": MARKERTEXT }', '{ "a": "MARKERTEXT"', '{ "MARKERTEXT" 1 }', '{ "a": "MARKERTEXT" "b" }']) {
      assert.doesNotMatch(message(text), /MARKERTEXT/, text);
      assert.equal(message(text), expected, text);
    }
    assert.equal(message('{\n  "a" 1\n}'), expected);
  });

  it('does not interpret position-like text in malformed JSON as a location', () => {
    const text = '{ "a": position 4 MARKERJSON }';
    let message;
    try {
      parseConformanceReport(text, 'docs/conformance-report.json');
    } catch (error) {
      message = error.message;
    }

    assert.equal(message, 'Invalid conformance report: docs/conformance-report.json is not valid JSON');
    assert.doesNotMatch(message, /position 4|MARKERJSON/);
    assert.doesNotMatch(message, / \(line \d+, column \d+\)$/);
  });
});

// The build log is public, and a report can hold anything (a repository URL with a token in its query, say), so a
// diagnostic names the field and a fixed reason; it never carries a string taken from the report.
describe('summarizeReport diagnostics never echo a report value', () => {
  const M = 'MARKERHOST/x?q=MARKERQ';
  const MARKER = /MARKER/;
  // Without * or ?, which a listed test id may not hold (named_exceptions.py, _parse_tests).
  const suiteTest = (suite) => `${suite}/MARKERHOST/x&q=MARKERQ`;
  /** Gives exception `index` an id holding the marker and keeps the tests' exceptionId references consistent. */
  const markExceptionId = (r, index) => {
    const exception = r.namedExceptions[index];
    const marked = `${M}-${index}`;
    for (const test of r.suites.flatMap((s) => s.tests)) if (test.exceptionId === exception.id) test.exceptionId = marked;
    exception.id = marked;
  };
  const messageOf = (mutate) => {
    try {
      summarizeReport(mutated(mutate));
    } catch (error) {
      return error.message;
    }
    return assert.fail('expected the report to be rejected');
  };
  const cases = [
    ['a CNF repository that differs in a variant', (r) => (r.variants[0].cnf.repository = `https://${M}`), /variants\[0\]\.cnf\.repository does not match the primary run's cnf\.repository/],
    ['a CNF commit that differs in a variant', (r) => (r.variants[0].cnf.commit = M), /variants\[0\]\.cnf\.commit does not match/],
    ['a CNF profile that differs in a variant', (r) => (r.variants[0].cnf.profile = M), /variants\[0\]\.cnf\.profile does not match/],
    ['a server commit that differs in a variant', (r) => (r.variants[0].server.commit = M), /variants\[0\]\.server\.commit does not match/],
    ['a dirty primary commit', (r) => ((r.server.commit = `${M}-dirty`), (r.variants[0].server.commit = `${M}-dirty`)), /variants\[0\]: variant comparison requires clean server builds/],
    ['a variant label that is not derived', (r) => (r.variants[0].label = M), /variants\[0\]\.label must be/],
    ['a variant storage that disagrees with its label', (r) => (r.variants[0].server.storage = M), /variants\[0\]\.label must be/],
    ['a schemaVersion', (r) => (r.schemaVersion = M), /unsupported schemaVersion/],
    ['a generatedAt', (r) => (r.generatedAt = M), /generatedAt must be an ISO 8601/],
    ['an object where a string belongs', (r) => (r.server.storage = { [M]: M }), /server\.storage must be a non-empty string/],
    ['an array where a string belongs', (r) => (r.server.storage = [M]), /server\.storage must be a non-empty string/],
    ['a string where a boolean belongs', (r) => (r.server.aqlEnabled = M), /server\.aqlEnabled must be a boolean/],
    ['a string where a count belongs', (r) => (r.summary.total = M), /summary\.total must be a non-negative integer/],
    ['a compatibility entry', (r) => (r.server.compatibility = { [M]: 5 }), /server\.compatibility entry 0 must be a non-empty string/],
    ['an unknown outcome', (r) => (r.suites[0].tests[0].outcome = M), /suites\[0\]\.tests\[0\]\.outcome must be one of/],
    ['an unknown Robot status', (r) => (r.suites[0].tests[0].robotStatus = M), /suites\[0\]\.tests\[0\]\.robotStatus must be one of "PASS", "FAIL", "SKIP" \(got a string\)/],
    ['an unknown check id', (r) => (r.runnerChecks[0].id = M), /runnerChecks\[0\]\.id must be one of/],
    ['an unknown check status', (r) => (r.runnerChecks[0].status = M), /runnerChecks\[0\]\.status must be one of/],
    ['an unknown category', (r) => (r.namedExceptions[0].category = M), /namedExceptions\[0\]\.category must be one of/],
    ['an unknown approval', (r) => (r.namedExceptions[0].approval = M), /namedExceptions\[0\]\.approval must be one of/],
    ['an unconfigured suite', (r) => (r.suites[0].id = M), /suites\[0\]\.id must be one of/],
    ['a named exception id in a field path', (r) => ((r.namedExceptions[0].id = M), (r.namedExceptions[0].pending = true)), /namedExceptions\[0\]\.pending is true but approval is "approved"/],
    ['a named exception id with a missing field', (r) => ((r.namedExceptions[0].id = M), delete r.namedExceptions[0].reason), /namedExceptions\[0\]\.reason must be a string that is not empty or whitespace \(got missing\)/],
    ['an empty exception test list', (r) => ((r.namedExceptions[0].id = M), (r.namedExceptions[0].tests = [])), /namedExceptions\[0\]\.tests must not be empty/],
    ['a stale test that is not listed', (r) => (r.namedExceptions[4].staleTests = [suiteTest('I_EHR_SERVICE')]), /namedExceptions\[4\]\.staleTests must only list tests that are in namedExceptions\[4\]\.tests/],
    ['a stale test that did not run', (r) => (r.namedExceptions[4].tests.push(suiteTest('I_EHR_SERVICE')), (r.namedExceptions[4].staleTests = [suiteTest('I_EHR_SERVICE')])), /namedExceptions\[4\]\.staleTests lists a test that did not run/],
    ['a listed test that did not run', (r) => r.namedExceptions[4].tests.push(suiteTest('I_EHR_SERVICE')), /namedExceptions\[4\]\.tests lists a test that did not run/],
    ['a listed test of an unconfigured suite', (r) => r.namedExceptions[4].tests.push('NOT_MARKERSUITE/x'), /namedExceptions\[4\]\.tests lists a test of a suite that is not configured/],
    [
      'a test listed by two exceptions',
      (r) => {
        r.namedExceptions[0].tests.push(suiteTest('I_EHR_SERVICE'));
        r.namedExceptions[1].tests.push(suiteTest('I_EHR_SERVICE'));
      },
      /namedExceptions\[1\]\.tests lists a test already listed by namedExceptions\[0\]/,
    ],
    ['a duplicate named exception id', (r) => ((r.namedExceptions[0].id = M), (r.namedExceptions[1].id = M)), /duplicate named exception id at namedExceptions\[1\]\.id/],
    [
      'a duplicate test id',
      (r) => {
        r.suites[1].tests[0].id = suiteTest('I_EHR_SERVICE');
        r.suites[1].tests[1].id = suiteTest('I_EHR_SERVICE');
      },
      /duplicate test id at suites\[1\]\.tests\[1\]\.id/,
    ],
    ['a test id outside its suite', (r) => (r.suites[1].tests[0].id = M), /suites\[1\]\.tests\[0\]\.id must start with "I_EHR_SERVICE\/"/],
    [
      'a test exceptionId that no exception owns',
      (r) => (r.suites[0].tests.find((t) => t.outcome === 'named-exception').exceptionId = M),
      /\.exceptionId must be the id of namedExceptions\[\d+\], the approved exception that lists the test/,
    ],
    [
      'an exceptionId on an unlisted test',
      (r) => (r.suites[0].tests.find((t) => t.exceptionId === null).exceptionId = M),
      /\.exceptionId must be null: no approved named exception lists the test/,
    ],
    [
      'an outcome the exception rules cannot produce',
      (r) => {
        for (let i = 0; i < r.namedExceptions.length; i += 1) markExceptionId(r, i);
        findTest(r, r.namedExceptions[4].tests[0]).outcome = 'fail';
        recount(r);
      },
      /\.outcome must be one of "named-exception", "skip" because namedExceptions\[4\] lists the test/,
    ],
    [
      'a differing test of an unconfigured suite',
      (r) => {
        Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: `NOT_${M}/x`, primary: null, variant: 'pass' }] });
      },
      /variants\[0\]\.differingTests\[0\]\.id is of a suite that is not configured/,
    ],
    [
      'a duplicate differing test',
      (r) => {
        const id = suiteTest('I_EHR_SERVICE');
        Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id, primary: null, variant: 'pass' }, { id, primary: null, variant: 'pass' }] });
      },
      /duplicate differing test id at variants\[0\]\.differingTests\[1\]\.id/,
    ],
    [
      'a differing test whose outcome breaks the ownership rule',
      (r) => {
        markExceptionId(r, 4);
        Object.assign(r.variants[0], {
          identicalOutcomes: false,
          differingTests: [{ id: r.namedExceptions[4].tests[0], primary: 'named-exception', variant: 'fail' }],
        });
      },
      /variants\[0\]\.differingTests\[0\]\.variant is "fail", but an approved named exception lists the test/,
    ],
  ];
  for (const [name, mutate, pattern] of cases) {
    it(`reports ${name} by field path and a fixed reason`, () => {
      const message = messageOf(mutate);
      assert.match(message, pattern);
      assert.doesNotMatch(message, MARKER);
    });
  }
});

describe('summarizeReport rejects', () => {
  const rejects = (mutate, pattern) => assert.throws(() => summarizeReport(mutated(mutate)), pattern);

  it('a report with no suites, or with no tests', () => {
    const empty = (mutate) => mutated((r) => (mutate(r), recount(r), delete r.variants));
    assert.throws(() => summarizeReport(empty((r) => (r.suites = []))), /suites must not be empty: the runner runs at least one suite/);
    assert.throws(() => summarizeReport(empty((r) => r.suites.forEach((s) => (s.tests = [])))), /suites\[0\]\.tests must not be empty: the runner records at least one test for every suite it runs$/);
    assert.throws(() => summarizeReport(empty((r) => (r.suites = r.suites.slice(0, 1).map((s) => ({ ...s, tests: [] }))))), /suites\[0\]\.tests must not be empty/);
  });

  // runner.py (_collect_suites) stops on a suite with no test results, and run_metadata.py requires a non-empty
  // inventory per suite, so an empty suite is never written, even beside suites that ran tests.
  it('a suite with no tests, even when the other suites have tests and every summary balances', () => {
    const withEmptySuite = mutated((r) => {
      r.suites.push({ id: 'I_EHR_STATUS', title: 'EHR status', summary: outcomeCounts([]), tests: [] });
      recount(r);
    });
    assert.throws(() => summarizeReport(withEmptySuite), /^Error: Invalid conformance report: suites\[3\]\.tests must not be empty: the runner records at least one test for every suite it runs$/);
  });

  it('a report that is not an object', () => {
    assert.throws(() => summarizeReport(null), /report must be an object/);
    assert.throws(() => summarizeReport([]), /report must be an object/);
  });

  it('a wrong or missing schemaVersion', () => {
    rejects((r) => (r.schemaVersion = '1.1'), /unsupported schemaVersion \(this site supports "1\.0"\)/);
    rejects((r) => (r.schemaVersion = 1), /unsupported schemaVersion/);
    rejects((r) => delete r.schemaVersion, /schemaVersion/);
  });

  it('a missing field, naming it', () => {
    rejects((r) => delete r.server.storage, /server\.storage/);
    rejects((r) => delete r.cnf.commit, /cnf\.commit/);
    rejects((r) => delete r.runner.robotFramework, /runner\.robotFramework/);
    rejects((r) => delete r.runner.adaptations[1].description, /runner\.adaptations\[1\]\.description/);
    rejects((r) => delete r.suites[2].title, /suites\[2\]\.title/);
    rejects((r) => delete r.suites[0].tests[3].name, /suites\[0\]\.tests\[3\]\.name/);
    rejects((r) => delete r.namedExceptions[4].reason, /namedExceptions\[4\].*reason/);
    rejects((r) => delete r.runnerChecks[0].detail, /runnerChecks\[0\]\.detail/);
  });

  it('fields of the wrong type', () => {
    rejects((r) => (r.server.aqlEnabled = 'false'), /server\.aqlEnabled must be a boolean/);
    rejects((r) => (r.server.compatibility = []), /server\.compatibility must be an object/);
    rejects((r) => (r.server.compatibility = { a: 1 }), /server\.compatibility entry 0 must be a non-empty string/);
    rejects((r) => (r.runner.adaptations[1].removed = -1), /runner\.adaptations\[1\]\.removed/);
    rejects((r) => (r.runner.adaptations[3].files = 'a.robot'), /runner\.adaptations\[3\]\.files/);
    rejects((r) => (r.namedExceptions[0].pending = 'yes'), /namedExceptions\[0\].*pending/);
  });

  it('a generatedAt that is not an ISO 8601 date-time', () => {
    for (const generatedAt of ['yesterday', '2026-12-13', '2026-12-13 18:24:21Z', '2026-12-13T18:24:21', '2026-02-30T00:00:00Z']) {
      rejects((r) => (r.generatedAt = generatedAt), /generatedAt.*ISO 8601/);
    }
  });

  it('a summary whose counts do not add up to its total', () => {
    rejects((r) => (r.summary.total += 1), /summary: total .* passed \+ failed \+ namedExceptions \+ skipped/);
  });

  it('a negative or fractional count', () => {
    rejects((r) => (r.summary.failed = -1), /summary\.failed must be a non-negative integer/);
    rejects((r) => (r.suites[1].summary.skipped = 0.5), /suites\[1\]\.summary\.skipped must be a non-negative integer/);
  });

  it('a top-level summary that is self-consistent but differs from the suites', () => {
    rejects((r) => {
      r.summary.passed += 1;
      r.summary.total += 1;
    }, /summary\.passed .* sum over suites/);
  });

  it("a suite summary that does not match its tests' outcomes", () => {
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'pass');
      test.outcome = 'skip';
      test.exceptionId = r.namedExceptions[0].id;
    }, /suites\[0\]\.summary\.passed .* tests/);
  });

  it('an unknown test outcome', () => {
    rejects((r) => (r.suites[0].tests[0].outcome = 'stale'), /suites\[0\]\.tests\[0\]\.outcome must be one of "pass", "fail", "named-exception", "skip" \(got a string\)/);
  });

  it('a named-exception outcome without a known exceptionId', () => {
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'named-exception');
      test.exceptionId = 'NE-999';
    }, /\.exceptionId must be the id of namedExceptions\[\d+\]/);
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'named-exception');
      test.exceptionId = null;
    }, /exceptionId/);
  });

  it('an unknown named-exception category or approval', () => {
    rejects((r) => (r.namedExceptions[2].category = 'wont-fix'), /namedExceptions\[2\]\.category must be one of "spec-deviation".*\(got a string\)/);
    rejects((r) => (r.namedExceptions[2].approval = 'maybe'), /namedExceptions\[2\]\.approval must be one of "approved", "proposed" \(got a string\)/);
  });

  it('a duplicate suite id', () => {
    rejects((r) => r.suites.push(structuredClone(r.suites[0])), /duplicate suite id at suites\[3\]\.id/);
  });

  it('a duplicate test id, even when the counts still add up', () => {
    // Replacing one test id with another of the same suite keeps every summary balanced; only the ids show it.
    rejects((r) => (r.suites[1].tests[1].id = r.suites[1].tests[0].id), /duplicate test id at suites\[1\]\.tests\[1\]\.id/);
    rejects((r) => (r.suites[0].tests[3].id = r.suites[0].tests[1].id), /duplicate test id at suites\[0\]\.tests\[3\]\.id/);
  });

  it('a duplicate named-exception id', () => {
    rejects((r) => (r.namedExceptions[1].id = r.namedExceptions[0].id), /duplicate named exception id at namedExceptions\[1\]\.id/);
  });

  // The build log is public, and a reference or evidence path can hold a token, so a bad one is reported by its field
  // path and a fixed reason only, never by any part of its value.
  it('a malformed reference or evidence, without echoing any part of it', () => {
    const malformed = {
      reference: [{ MARKERPATH: 'MARKERQ', MARKERF: 1 }, '', ' \t ', ['MARKERPATH']],
      evidence: [
        'docs/MARKERPATH.md?q=MARKERQ#MARKERF',
        'docs/MARKERPATH.json#MARKERF',
        '../docs/MARKERPATH.json',
        'https://example.org/MARKERPATH.json',
        { MARKERPATH: 'MARKERQ', MARKERF: 1 },
        '',
      ],
    };
    for (const [field, values] of Object.entries(malformed)) {
      for (const value of values) {
        assert.throws(
          () => summarizeReport(mutated((r) => (r.namedExceptions[3][field] = value))),
          (error) =>
            error.message.startsWith(`Invalid conformance report: namedExceptions[3].${field} `) &&
            !/MARKERPATH|MARKERQ|MARKERF/.test(error.message),
          `${field} = ${JSON.stringify(value)}`,
        );
      }
    }
  });

  // adaptations.py (build_adaptations) always emits RA-1, RA-2 and RA-3, and RA-4 when the layout shim is enabled, so a
  // report without them would silently drop the disclosure of how the run differs from upstream.
  it('runner adaptations without exactly one RA-1, RA-2 and RA-3, or with more than one RA-4', () => {
    const byId = (r, id) => r.runner.adaptations.find((a) => a.id === id);
    rejects((r) => (r.runner.adaptations = []), /runner\.adaptations must hold exactly one "RA-1" adaptation \(found 0\)/);
    for (const id of ['RA-1', 'RA-2', 'RA-3']) {
      const pattern = new RegExp(`runner\\.adaptations must hold exactly one "${id}" adaptation \\(found (0|2)\\)`);
      rejects((r) => (r.runner.adaptations = r.runner.adaptations.filter((a) => a.id !== id)), pattern);
      rejects((r) => r.runner.adaptations.push(structuredClone(byId(r, id))), pattern);
    }
    rejects((r) => r.runner.adaptations.push(structuredClone(byId(r, 'RA-4'))), /runner\.adaptations must hold at most one "RA-4" adaptation \(found 2\)/);
  });

  it('accepts runner adaptations without RA-4, as in a run with the layout shim disabled', () => {
    const summary = summarizeReport(mutated((r) => (r.runner.adaptations = r.runner.adaptations.filter((a) => a.id !== 'RA-4'))));
    assert.deepEqual(summary.adaptations.map((a) => a.id), ['RA-1', 'RA-2', 'RA-3']);
  });

  it('a duplicate, missing or unknown runner check', () => {
    rejects((r) => r.runnerChecks.push({ ...r.runnerChecks[0] }), /runnerChecks.*tenant-zero-unreachable/);
    rejects((r) => r.runnerChecks.pop(), /runnerChecks.*tenant-isolation/);
    rejects((r) => (r.runnerChecks[1].id = 'tenant-other'), /runnerChecks\[1\]\.id must be one of "tenant-zero-unreachable", "tenant-isolation" \(got a string\)/);
  });

  it('an unknown runner check status', () => {
    rejects((r) => (r.runnerChecks[0].status = 'pass'), /runnerChecks\[0\]\.status must be one of "PASS", "FAIL" \(got a string\)/);
  });

  it('a bad variant shape', () => {
    rejects((r) => (r.variants = {}), /variants must be an array/);
    rejects((r) => delete r.variants[0].label, /variants\[0\]\.label/);
    rejects((r) => delete r.variants[0].server.storage, /variants\[0\]\.server\.storage/);
    rejects((r) => (r.variants[0].identicalOutcomes = 'yes'), /variants\[0\]\.identicalOutcomes must be a boolean/);
    rejects((r) => (r.variants[0].summary.total += 1), /variants\[0\]\.summary: total/);
    rejects((r) => r.variants[0].runnerChecks.pop(), /variants\[0\]\.runnerChecks/);
    rejects((r) => (r.variants[0].differingTests = [{ id: 'x', primary: 'pass', variant: 'broken' }]), /variants\[0\]\.differingTests\[0\]\.variant must be one of .* \(got a string\)/);
    rejects(
      (r) => (r.variants[0].differingTests = [{ id: 'x', primary: 'pass', variant: 'fail' }]),
      /variants\[0\]\.identicalOutcomes is true but differingTests lists 1 test/,
    );
  });
});

describe('summarizeReport checks the named exceptions against the tests', () => {
  const rejects = (mutate, pattern) => assert.throws(() => summarizeReport(mutated(mutate)), pattern);
  // Changing outcomes of the primary run would make the variant disagree with it; these cases are about the primary run.
  const accepted = (mutate) => summarizeReport(mutated((r) => (mutate(r), delete r.variants)));

  it('rejects an empty test list outside sut-configuration, and accepts it for sut-configuration', () => {
    rejects((r) => {
      const ne001 = findException(r, 'NE-001');
      assert.equal(ne001.category, 'upstream-not-ready');
      ne001.tests = [];
    }, /namedExceptions\[0\]\.tests must not be empty/);
    assert.equal(findException(fixtureReport(), 'NE-004').tests.length, 0);
    assert.equal(findException(fixtureReport(), 'NE-004').category, 'sut-configuration');
  });

  it('rejects a pending flag that disagrees with the approval', () => {
    rejects((r) => (findException(r, 'NE-001').pending = true), /namedExceptions\[0\]\.pending is true but approval is "approved"/);
    rejects((r) => (findException(r, 'NE-001').approval = 'proposed'), /namedExceptions\[0\]\.pending is false but approval is "proposed"/);
  });

  it('rejects a pending exception that still classifies its tests', () => {
    rejects((r) => {
      const ne001 = findException(r, 'NE-001');
      ne001.approval = 'proposed';
      ne001.pending = true;
    }, /\.exceptionId must be null: no approved named exception lists the test/);
  });

  it('accepts a pending exception whose tests keep their own outcome', () => {
    const summary = accepted((r) => {
      const ne005 = findException(r, 'NE-005');
      ne005.approval = 'proposed';
      ne005.pending = true;
      Object.assign(findTest(r, ne005.tests[0]), { outcome: 'fail', exceptionId: null });
      recount(r);
    });
    assert.deepEqual(summary.problems, ['1 test failed without a named exception', 'named exception NE-005 is pending approval']);
  });

  it('rejects a test listed by an approved exception without its exceptionId, or with another one', () => {
    rejects((r) => (findTest(r, findException(r, 'NE-005').tests[0]).exceptionId = null), /\.exceptionId must be the id of namedExceptions\[4\], the approved exception that lists the test/);
    rejects((r) => (findTest(r, findException(r, 'NE-005').tests[0]).exceptionId = 'NE-001'), /\.exceptionId must be the id of namedExceptions\[4\], the approved exception that lists the test/);
  });

  it('rejects a test listed by two exceptions', () => {
    rejects((r) => findException(r, 'NE-002').tests.push(findException(r, 'NE-001').tests[0]), /namedExceptions\[1\]\.tests lists a test already listed by namedExceptions\[0\]/);
    rejects((r) => findException(r, 'NE-001').tests.push(findException(r, 'NE-001').tests[0]), /namedExceptions\[0\]\.tests lists a test already listed by namedExceptions\[0\]/);
  });

  it('rejects an outcome the exception rules cannot produce', () => {
    // An unlisted test is pass or fail; a skip or named exception needs an approved exception that lists it.
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'pass' && t.exceptionId === null);
      test.outcome = 'skip';
      recount(r);
    }, /\.outcome must be one of "pass", "fail" because no approved named exception lists the test/);
    // A listed test that failed is a named exception, never a fail.
    rejects((r) => {
      findTest(r, findException(r, 'NE-005').tests[0]).outcome = 'fail';
      recount(r);
    }, /\.outcome must be one of "named-exception", "skip" because namedExceptions\[4\] lists the test/);
  });

  it('rejects a listed test that passed but is not marked stale', () => {
    rejects((r) => {
      Object.assign(findTest(r, findException(r, 'NE-005').tests[0]), { robotStatus: 'PASS', outcome: 'pass' });
      recount(r);
    }, /\.outcome must be one of "named-exception", "skip" because namedExceptions\[4\] lists the test/);
  });

  it('accepts a stale test: listed, passed, marked stale, counted as a pass', () => {
    const summary = accepted((r) => {
      const ne005 = findException(r, 'NE-005');
      Object.assign(findTest(r, ne005.tests[0]), { robotStatus: 'PASS', outcome: 'pass' });
      ne005.staleTests = [ne005.tests[0]];
      recount(r);
    });
    const ne005 = summary.exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-005');
    assert.deepEqual(ne005.staleTests, ne005.tests);
    assert.equal(summary.summary.passed, fixtureReport().summary.passed + 1);
  });

  it('rejects a stale test that did not pass, is not listed, did not run, or belongs to a pending exception', () => {
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      ne005.staleTests = [ne005.tests[0]];
    }, /\.outcome must be one of "pass" because namedExceptions\[4\] lists the test as stale/);
    rejects((r) => (findException(r, 'NE-005').staleTests = [findException(r, 'NE-001').tests[0]]), /namedExceptions\[4\]\.staleTests must only list tests that are in namedExceptions\[4\]\.tests/);
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      const ghost = 'I_EHR_SERVICE/x/I_EHR_SERVICE.x.robot::Ghost';
      ne005.tests.push(ghost);
      ne005.staleTests = [ghost];
    }, /namedExceptions\[4\]\.staleTests lists a test that did not run/);
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      Object.assign(ne005, { approval: 'proposed', pending: true, staleTests: [ne005.tests[0]] });
      Object.assign(findTest(r, ne005.tests[0]), { robotStatus: 'PASS', outcome: 'pass', exceptionId: null });
      recount(r);
    }, /namedExceptions\[4\]: a pending exception has staleTests/);
  });

  it('rejects a listed test of a suite that ran but is missing from the run', () => {
    rejects((r) => findException(r, 'NE-005').tests.push('I_EHR_SERVICE/x/I_EHR_SERVICE.x.robot::Ghost'), /namedExceptions\[4\]\.tests lists a test that did not run although its suite ran/);
  });

  it('accepts a partial run in which an exception lists tests of a suite that did not run', () => {
    const summary = accepted((r) => {
      const dropped = r.suites.pop();
      assert.ok(r.namedExceptions.some((e) => e.tests.some((t) => t.startsWith(`${dropped.id}/`))));
      recount(r);
    });
    assert.equal(summary.suites.length, fixtureReport().suites.length - 1);
  });

  it('rejects a listed test of a suite that is not configured, even in a partial run', () => {
    const typo = 'NOT_A_CONFIGURED_SUITE/missing.robot::Missing';
    rejects((r) => findException(r, 'NE-005').tests.push(typo), /namedExceptions\[4\]\.tests lists a test of a suite that is not configured/);
    rejects((r) => {
      r.suites.pop();
      findException(r, 'NE-005').tests.push(typo);
      recount(r);
    }, /namedExceptions\[4\]\.tests lists a test of a suite that is not configured/);
  });

  it('configures exactly the suites of test/conformance/conformance.json', () => {
    const config = JSON.parse(readFileSync(new URL('../../../../test/conformance/conformance.json', import.meta.url), 'utf8'));
    assert.deepEqual([...CONFIGURED_SUITE_IDS], config.suites.map((suite) => suite.id));
  });

  it('rejects a test whose id does not belong to its suite', () => {
    rejects((r) => (r.suites[1].tests[0].id = 'I_DEFINITION_ADL14/x/y.robot::Moved'), /suites\[1\]\.tests\[0\]\.id must start with "I_EHR_SERVICE\/"/);
  });

  // runner.py (_select_suites) refuses a suite that conformance.json does not configure, so a report holding one was not
  // written by the runner; counting its tests would inflate the published totals.
  it('rejects a suite that is not configured, even when every summary balances', () => {
    rejects((r) => {
      r.suites.push({
        id: 'NOT_A_CONFIGURED_SUITE',
        title: 'Not configured',
        summary: outcomeCounts([]),
        tests: [{ id: 'NOT_A_CONFIGURED_SUITE/x.robot::Extra', name: 'Extra', robotStatus: 'PASS', outcome: 'pass', exceptionId: null }],
      });
      recount(r);
      r.variants[0].summary = { ...r.summary };
      assert.equal(r.summary.passed, fixtureReport().summary.passed + 1);
    }, /suites\[3\]\.id must be one of .*"I_EHR_CONTRIBUTION" \(got a string\)/);
  });

  it('accepts a partial run of any subset of the configured suites', () => {
    const summary = accepted((r) => {
      r.suites = r.suites.filter((s) => ['I_DEFINITION_ADL14', 'I_EHR_CONTRIBUTION'].includes(s.id));
      recount(r);
    });
    assert.deepEqual(summary.suites.map((s) => s.id), ['I_DEFINITION_ADL14', 'I_EHR_CONTRIBUTION']);
  });
});

// report.py (classify_outcome) derives each outcome from the Robot status and whether an approved exception lists the
// test: PASS -> pass (stale when listed), or, when the body ran `Pass Execution`, skip if listed else fail;
// FAIL -> named-exception if listed else fail; SKIP -> skip if listed else fail. Any other status stops the run.
describe('summarizeReport checks robotStatus against the outcome', () => {
  // Outcomes change, so the variant (identical to the primary run) is dropped.
  const accepted = (mutate) => summarizeReport(mutated((r) => (mutate(r), recount(r), delete r.variants)));
  const rejects = (mutate, pattern) => assert.throws(() => accepted(mutate), pattern);
  const unlisted = (r) => r.suites[1].tests[0]; // PASS, pass, no exception
  const listed = (r) => findTest(r, findException(r, 'NE-005').tests[0]); // FAIL, named-exception, NE-005

  it('accepts the pairs in the fixture: PASS/pass, PASS/skip (a listed vacuous pass), FAIL/named-exception', () => {
    const pairs = fixtureReport().suites.flatMap((s) => s.tests.map((t) => `${t.robotStatus}/${t.outcome}`));
    assert.deepEqual([...new Set(pairs)].sort(), ['FAIL/named-exception', 'PASS/pass', 'PASS/skip']);
    assert.doesNotThrow(() => summarizeReport(fixtureReport()));
  });

  it('accepts an unlisted FAIL, SKIP or vacuous PASS as fail', () => {
    for (const robotStatus of ['FAIL', 'SKIP', 'PASS']) {
      const summary = accepted((r) => Object.assign(unlisted(r), { robotStatus, outcome: 'fail' }));
      assert.equal(summary.summary.failed, 1, robotStatus);
    }
  });

  it('accepts a listed SKIP as skip', () => {
    assert.equal(accepted((r) => Object.assign(listed(r), { robotStatus: 'SKIP', outcome: 'skip' })).summary.skipped, 2);
  });

  it('accepts a stale pass: listed, PASS, pass', () => {
    const summary = accepted((r) => {
      Object.assign(listed(r), { robotStatus: 'PASS', outcome: 'pass' });
      findException(r, 'NE-005').staleTests = [listed(r).id];
    });
    assert.equal(summary.summary.passed, 6);
  });

  it('rejects a pass whose Robot status is not PASS', () => {
    for (const [robotStatus, allowed] of [
      ['FAIL', '"named-exception", "fail"'],
      ['SKIP', '"skip", "fail"'],
    ]) {
      rejects((r) => (unlisted(r).robotStatus = robotStatus), new RegExp(`suites\\[1\\]\\.tests\\[0\\]\\.outcome must be one of ${allowed} for robotStatus "${robotStatus}"`));
    }
  });

  it('rejects a named-exception whose Robot status is not FAIL', () => {
    rejects((r) => (listed(r).robotStatus = 'PASS'), /suites\[2\]\.tests\[1\]\.outcome must be one of "pass", "skip", "fail" for robotStatus "PASS"/);
    rejects((r) => (listed(r).robotStatus = 'SKIP'), /suites\[2\]\.tests\[1\]\.outcome must be one of "skip", "fail" for robotStatus "SKIP"/);
  });

  it('rejects a skip whose Robot status is FAIL', () => {
    rejects((r) => Object.assign(listed(r), { outcome: 'skip' }), /suites\[2\]\.tests\[1\]\.outcome must be one of "named-exception", "fail" for robotStatus "FAIL"/);
  });

  it('rejects a missing or unknown Robot status', () => {
    rejects((r) => delete unlisted(r).robotStatus, /suites\[1\]\.tests\[0\]\.robotStatus must be one of "PASS", "FAIL", "SKIP" \(got missing\)/);
    for (const robotStatus of ['NOT RUN', 'pass', '']) {
      rejects((r) => (unlisted(r).robotStatus = robotStatus), /suites\[1\]\.tests\[0\]\.robotStatus must be one of "PASS", "FAIL", "SKIP"/);
    }
  });
});

// test/conformance/named_exceptions.py validates the exceptions before the report is written; the site accepts exactly
// what it accepts, so a report the runner could write always renders and one it could not never does.
describe('summarizeReport validates named exceptions as named_exceptions.py does', () => {
  const rejects = (mutate, pattern) => assert.throws(() => summarizeReport(mutated(mutate)), pattern);
  const accepts = (mutate) => summarizeReport(mutated(mutate)).exceptionGroups.flatMap((g) => g.exceptions);
  // Exactly the characters Python's str.strip() removes (str.isspace): JS trim() also strips U+FEFF, and misses
  // U+001C..U+001F and U+0085.
  const PYTHON_BLANKS = ['', ' ', '\t\n\v\f\r', '\x1c\x1d\x1e\x1f', '\x85', '\xa0', '\u1680', '\u2000\u200a', '\u2028\u2029', '\u202f\u205f\u3000'];

  for (const field of ['id', 'title', 'reason', 'reference']) {
    it(`rejects a missing, non-string, empty or whitespace-only ${field} (_required_text)`, () => {
      rejects((r) => delete r.namedExceptions[1][field], new RegExp(`namedExceptions\\[1\\]\\.${field} must be a string that is not empty or whitespace \\(got missing\\)`));
      rejects((r) => (r.namedExceptions[1][field] = 7), new RegExp(`namedExceptions\\[1\\]\\.${field} must be a string that is not empty or whitespace \\(got a number\\)`));
      for (const blank of PYTHON_BLANKS) {
        rejects((r) => (r.namedExceptions[1][field] = blank), new RegExp(`namedExceptions\\[1\\]\\.${field} must be a string that is not empty or whitespace`));
      }
    });
  }

  it('accepts a text field holding only U+FEFF, which Python does not strip', () => {
    const ne002 = accepts((r) => (r.namedExceptions[1].title = '\ufeff')).find((e) => e.id === 'NE-002');
    assert.equal(ne002.title, '\ufeff');
  });

  it('accepts any non-blank reference, as text when it is no link (prose, another scheme, a URL with userinfo)', () => {
    for (const reference of ['ADR 2612, Appendix B', 'TBD', 'ftp://example.com/x', 'https://user:secret@example.com/x', '../outside.md']) {
      const exception = accepts((r) => (r.namedExceptions[1].reference = reference)).find((e) => e.id === 'NE-002');
      assert.deepEqual(exception.reference, { text: reference }, reference);
      assert.equal(referenceHref(reference, { isTracked: TRACKED }), null, reference);
    }
  });

  // JSON can escape a lone surrogate, which Python's json accepts and strip() keeps as non-blank, but encodeURIComponent
  // refuses; validation must accept it and only the link falls back to text.
  it('accepts a reference with an escaped lone surrogate, which then renders as text rather than throwing', () => {
    for (const reference of ['\ud800', 'docs/\ud800/x.md', 'docs/x.md#\udc00']) {
      const exception = accepts((r) => (r.namedExceptions[1].reference = reference)).find((e) => e.id === 'NE-002');
      assert.deepEqual(exception.reference, { text: reference });
      assert.equal(referenceHref(reference, { isTracked: () => 'file' }), null);
    }
  });

  it('rejects a test id with a wildcard (_parse_tests)', () => {
    for (const wildcard of ['*', '?']) {
      rejects((r) => r.namedExceptions[1].tests.push(`I_EHR_SERVICE/has_ehr/x.robot::Has ${wildcard}`), /namedExceptions\[1\]\.tests\[2\] must be an exact test id, without the wildcard \* or \?/);
    }
  });

  describe('evidence (_parse_evidence): a repository-relative POSIX path to a .json file', () => {
    const rejectsEvidence = (evidence) =>
      rejects((r) => (r.namedExceptions[4].evidence = evidence), /namedExceptions\[4\]\.evidence must be a repository-relative POSIX path to a \.json file$/);
    const evidenceOf = (evidence) => accepts((r) => (r.namedExceptions[4].evidence = evidence)).find((e) => e.id === 'NE-005').evidence;

    it('rejects a value that is not a string, including null', () => {
      for (const evidence of [null, 7, ['a.json'], { path: 'a.json' }]) rejectsEvidence(evidence);
    });
    it('rejects a path that does not end in .json, which also rules out an #anchor', () => {
      for (const evidence of ['', 'test/x.md', 'test/x.json#anchor', 'test/x.JSON', 'test/x.json/']) rejectsEvidence(evidence);
    });
    it('rejects a leading /', () => rejectsEvidence('/test/x.json'));
    it('rejects a backslash', () => rejectsEvidence('test\\x.json'));
    it('rejects a colon, which also rules out a URL', () => {
      for (const evidence of ['C:/x.json', 'https://example.com/x.json', 'test/a:b.json']) rejectsEvidence(evidence);
    });
    it('rejects an empty, . or .. segment', () => {
      for (const evidence of ['test//x.json', './x.json', 'test/./x.json', '../x.json', 'test/../x.json']) rejectsEvidence(evidence);
    });
    it('accepts anything else, linking to its blob with each segment percent-encoded', () => {
      assert.deepEqual(evidenceOf('.json'), { text: '.json' });
      assert.deepEqual(evidenceOf('test/a b/#c?.json'), { text: 'test/a b/#c?.json' });
      assert.equal(evidenceHref('.json', { isTracked: trackedPaths('.json') }), `${BLOB}.json`);
      assert.equal(evidenceHref('test/a b/#c?.json', { isTracked: trackedPaths('test/a b/#c?.json') }), `${BLOB}test/a%20b/%23c%3F.json`);
    });
    it('accepts a path with an escaped lone surrogate, which Python accepts, and shows it as text instead of throwing', () => {
      assert.deepEqual(evidenceOf('test/\ud800.json'), { text: 'test/\ud800.json' });
      assert.equal(evidenceHref('test/\ud800.json', { isTracked: () => 'file' }), null);
    });
  });
});

// The predicate ConformanceReport.astro builds from git ls-files: 'file', 'directory' or undefined for a repo-relative path.
const trackedPaths = (...files) => {
  const directories = new Set();
  for (const file of files) for (let dir = file.split('/').slice(0, -1); dir.length > 0; dir.pop()) directories.add(dir.join('/'));
  return (path) => (files.includes(path) ? 'file' : directories.has(path) ? 'directory' : undefined);
};
const TRACKED = trackedPaths(
  'README.md',
  'docs/adr/x.md',
  'docs/a%b/c.md',
  'src/Application/Ignixa.OpenEhr.Api/README.md',
  'test/conformance/evidence/ne-005-not-run.json',
);
const noGit = () => assert.fail('a URL must not be looked up in git');

const scratch = mkdtempSync(path.join(tmpdir(), 'conformance-git-'));
after(() => rmSync(scratch, { recursive: true, force: true }));
let repoCount = 0;
/**
 * What ConformanceReport.astro builds from `git ls-files`, over a new git repository whose index tracks exactly `names`.
 * The names are staged from a blob, not written to disk, so a name the file system refuses (a trailing space on
 * Windows) can still be tracked, as git allows.
 */
const gitTracking = (...names) => {
  const root = path.join(scratch, String((repoCount += 1)));
  const git = (...args) => execFileSync('git', ['-c', 'core.protectNTFS=false', '-C', root, ...args], { encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'] });
  execFileSync('git', ['init', '--quiet', root]);
  const blob = execFileSync('git', ['-C', root, 'hash-object', '-w', '--stdin'], { input: '', encoding: 'utf8' }).trim();
  for (const name of names) git('update-index', '--add', '--cacheinfo', '100644', blob, name);
  const tracked = listTrackedPaths(root);
  return { isTracked: (p) => (tracked.files.has(p) ? 'file' : tracked.directories.has(p) ? 'directory' : undefined) };
};

describe('referenceHref with # in a tracked file name, against a git repository', () => {
  it('links the whole reference when git tracks it as given, encoding # as %23', () => {
    assert.equal(referenceHref('docs/a#b.md', gitTracking('docs/a#b.md')), `${BLOB}docs/a%23b.md`);
  });

  it('prefers the whole tracked name over a tracked file named by the part before the #', () => {
    assert.equal(referenceHref('docs/a#b.md', gitTracking('docs/a', 'docs/a#b.md')), `${BLOB}docs/a%23b.md`);
  });

  it('otherwise splits at the first #, keeping the rest as the anchor, as before', () => {
    assert.equal(referenceHref('docs/a#b.md', gitTracking('docs/a')), `${BLOB}docs/a#b.md`);
    // Neither the whole reference nor the part before its first # is tracked.
    assert.equal(referenceHref('docs/a#b.md#top', gitTracking('docs/a#b.md')), null);
  });

  it('asks git about the whole reference first, then the part before the first #', () => {
    const asked = [];
    const isTracked = (p) => (asked.push(p), undefined);
    assert.equal(referenceHref('docs/a#b.md#top', { isTracked }), null);
    assert.deepEqual(asked, ['docs/a#b.md#top', 'docs/a']);
  });
});

// named_exceptions.py (_required_text) only checks that a reference is not blank; it never strips it. Git can track a
// name with surrounding whitespace, so the reference is looked up exactly as written, and is text when git does not
// track it so.
describe('referenceHref with surrounding whitespace, against a git repository', () => {
  it('keeps the whitespace in the validated reference', () => {
    const ne002 = summarizeReport(mutated((r) => (r.namedExceptions[1].reference = ' docs/a.md \x85'))).exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-002');
    assert.deepEqual(ne002.reference, { text: ' docs/a.md \x85' });
  });

  it('links a tracked name with a trailing space, encoded', () => {
    assert.equal(referenceHref('docs/a.md ', gitTracking('docs/a.md ')), `${BLOB}docs/a.md%20`);
  });

  it('shows as text a reference whose whitespace git does not track, even when the trimmed name is tracked', () => {
    const tracking = gitTracking('docs/x.md');
    for (const reference of ['docs/x.md ', ' docs/x.md', 'docs/x.md\t', 'docs/x.md\x85', '\u00a0docs/x.md', 'docs/x.md\n']) {
      assert.equal(referenceHref(reference, tracking), null, JSON.stringify(reference));
    }
  });
});

describe('referenceHref', () => {
  it('links a tracked file to its GitHub blob, percent-encoding each segment and keeping the #anchor', () => {
    assert.equal(referenceHref('docs/adr/x.md', { isTracked: TRACKED }), `${BLOB}docs/adr/x.md`);
    assert.equal(referenceHref('src/Application/Ignixa.OpenEhr.Api/README.md#contributions', { isTracked: TRACKED }), `${BLOB}src/Application/Ignixa.OpenEhr.Api/README.md#contributions`);
    assert.equal(referenceHref('docs/a%b/c.md', { isTracked: TRACKED }), `${BLOB}docs/a%25b/c.md`);
  });

  it('links a tracked file at the repository root', () => {
    assert.equal(referenceHref('README.md', { isTracked: TRACKED }), `${BLOB}README.md`);
    assert.equal(referenceHref('README.md#build', { isTracked: TRACKED }), `${BLOB}README.md#build`);
  });

  it('links a tracked directory to its GitHub tree', () => {
    assert.equal(referenceHref('docs/adr', { isTracked: TRACKED }), `${TREE}docs/adr`);
    assert.equal(referenceHref('docs/adr#index', { isTracked: TRACKED }), `${TREE}docs/adr#index`);
  });

  it('links a tracked path that contains whitespace, encoding it per segment', () => {
    const tracked = trackedPaths('vendor/openehr-cnf-templates/valid_templates/minimal/Minimal action.oet', 'docs/my folder/x.md');
    assert.equal(
      referenceHref('vendor/openehr-cnf-templates/valid_templates/minimal/Minimal action.oet', { isTracked: tracked }),
      `${BLOB}vendor/openehr-cnf-templates/valid_templates/minimal/Minimal%20action.oet`,
    );
    assert.equal(referenceHref('docs/my folder', { isTracked: tracked }), `${TREE}docs/my%20folder`);
    assert.equal(referenceHref('docs/my folder/x.md#top', { isTracked: tracked }), `${BLOB}docs/my%20folder/x.md#top`);
  });

  it('gives no link for a path with whitespace that git does not track', () => {
    assert.equal(referenceHref('docs/Minimal action.oet', { isTracked: TRACKED }), null);
  });

  // Git can track a name with a control character (anything but NUL and `/` on POSIX), so no character class is a
  // reason to show a path as text: only what git tracks decides.
  it('links a tracked path that contains a control character, encoded', () => {
    assert.equal(referenceHref('docs/a\tb.md', { isTracked: trackedPaths('docs/a\tb.md') }), `${BLOB}docs/a%09b.md`);
  });

  it('encodes whitespace in a #anchor so the href holds no raw whitespace', () => {
    assert.equal(referenceHref('docs/adr/x.md#a b', { isTracked: TRACKED }), `${BLOB}docs/adr/x.md#a%20b`);
  });

  it('gives no link for a path git does not track, or for prose', () => {
    for (const reference of ['foo.md', 'docs/missing.md', 'docs/adr/x.md/', 'docs/adr/X.md', 'TBD', 'ADR 2612, Appendix B', '/abs/x.md', '../x.md', 'docs/../README.md', 'docs\\x.md', 'C:/x.md', 'docs/x.md?q=1']) {
      assert.equal(referenceHref(reference, { isTracked: TRACKED }), null, reference);
    }
  });

  it('gives no link, without throwing, for a reference with a lone surrogate, even if git were to track it', () => {
    const tracksAnything = () => 'file';
    for (const reference of ['\ud800', 'docs/\ud800/x.md', 'docs/x.md#\udc00']) {
      assert.equal(referenceHref(reference, { isTracked: tracksAnything }), null);
    }
  });

  it('links an http(s) URL with a host and no userinfo, as the URL parser serializes it, without asking git', () => {
    assert.equal(referenceHref('https://specifications.openehr.org/releases/ITS-REST/latest/ehr.html', { isTracked: noGit }), 'https://specifications.openehr.org/releases/ITS-REST/latest/ehr.html');
    assert.equal(referenceHref('http://example.com', { isTracked: noGit }), 'http://example.com/');
    assert.equal(referenceHref('HTTPS://Example.COM/a#Frag', { isTracked: noGit }), 'https://example.com/a#Frag');
  });

  it('gives no link for a URL with userinfo, even empty or hidden behind a backslash', () => {
    for (const reference of ['https://user:secret@example.com/x', 'https://token@example.com/', 'https://@example.com/', 'https://:@example.com/', 'https://example.com\\@evil.example/', 'http://a@b@example.com/']) {
      assert.equal(referenceHref(reference, { isTracked: TRACKED }), null, reference);
    }
  });

  // The URL parser reads userinfo after any run of `/` and `\` following an http(s) scheme, none included, so a browser
  // would read each of these as a URL with userinfo: it is text even if git were to track a path spelled so.
  it('gives no link for a non-canonical http(s) spelling with userinfo, even if git tracks a path spelled so', () => {
    const tracksAnything = () => 'file';
    for (const reference of ['https:///user@example.com/', 'https:\\\\user@example.com/', 'https:/user:pw@example.com/', 'https:user@example.com/', 'HTTP:/\\/@example.com/']) {
      assert.equal(referenceHref(reference, { isTracked: tracksAnything }), null, reference);
    }
  });

  it('gives no link for a URL without a host, an invalid URL, or one followed by prose', () => {
    for (const reference of ['https://', 'https:///x', 'https:x', 'https://exa mple.com/', 'https://example.org:99999/x', 'https://example.com/x (note)', 'https://example.com/x\n']) {
      assert.equal(referenceHref(reference, { isTracked: TRACKED }), null, JSON.stringify(reference));
    }
  });

  it('gives no link for another scheme or for prose', () => {
    for (const reference of ['ftp://example.com/x', 'javascript:alert(1)', 'mailto:a@example.com', 'ADR 2612, Appendix B', 'see https://example.com']) {
      assert.equal(referenceHref(reference, { isTracked: TRACKED }), null, reference);
    }
  });

  // JS `\s` and trim() miss U+0085 (NEL), which Python's isspace() counts, and the URL parser silently percent-encodes
  // a C1 control or drops a tab or line feed, so a URL holding any Cc character is not linked as written: it is text.
  it('gives no link for a URL holding a control character, C1 (U+0085 NEL included) or C0', () => {
    for (const reference of ['https://example.com/x\x85', 'https://example.com/\x80', 'https://exa\x9fmple.com/', 'https://example.com/a#b\x85', 'http://example.com/?q=\x85', 'https://example.com/\x7f', 'https://example.com/\x01']) {
      assert.equal(referenceHref(reference, { isTracked: noGit }), null, JSON.stringify(reference));
    }
  });

  it('encodes a C1 control in the #anchor of a repository path, so the href holds no raw control character', () => {
    assert.equal(referenceHref('docs/adr/x.md#a\x85b\x9f', { isTracked: TRACKED }), `${BLOB}docs/adr/x.md#a%C2%85b%C2%9F`);
  });
});

describe('evidenceHref', () => {
  it('links a tracked evidence file to its blob, and shows an untracked one as text', () => {
    assert.equal(evidenceHref('test/conformance/evidence/ne-005-not-run.json', { isTracked: TRACKED }), `${BLOB}test/conformance/evidence/ne-005-not-run.json`);
    assert.equal(evidenceHref('test/conformance/evidence/missing.json', { isTracked: TRACKED }), null);
  });

  it('percent-encodes a # or ? in a tracked file name', () => {
    assert.equal(evidenceHref('test/a b/#c?.json', { isTracked: trackedPaths('test/a b/#c?.json') }), `${BLOB}test/a%20b/%23c%3F.json`);
  });

  it('looks up the whole evidence path, any # included, never just the part before it', () => {
    const asked = [];
    const isTracked = (path) => (asked.push(path), path === 'test/a#b.json' ? 'file' : undefined);
    assert.equal(evidenceHref('test/a#b.json', { isTracked }), `${BLOB}test/a%23b.json`);
    assert.deepEqual(asked, ['test/a#b.json']);
    // Were it cut at the #, `test/a` would be looked up; a tracked `test/a` must not make an untracked evidence file link.
    assert.equal(evidenceHref('test/a#b.json', { isTracked: trackedPaths('test/a') }), null);
  });

  it('links a tracked evidence file with whitespace in its path, encoded', () => {
    assert.equal(evidenceHref('test/a b.json', { isTracked: trackedPaths('test/a b.json') }), `${BLOB}test/a%20b.json`);
  });

  it('shows a lone surrogate path as text, without throwing', () => {
    assert.equal(evidenceHref('test/\ud800.json', { isTracked: () => 'file' }), null);
  });
});


describe('summarizeReport flags, without failing,', () => {
  // runner.py (execute) exits 1 when report.py (has_pending_exceptions) finds a proposed exception, even with no failed
  // test: the run is not accepted until the exception is approved or removed.
  it('a pending named exception, by id, even when no test failed', () => {
    const report = mutated((r) => {
      Object.assign(findException(r, 'NE-004'), { approval: 'proposed', pending: true });
      Object.assign(findException(r, 'NE-002'), { approval: 'proposed', pending: true });
      for (const test of r.suites[1].tests.filter((t) => t.exceptionId === 'NE-002')) Object.assign(test, { outcome: 'fail', exceptionId: null });
      recount(r);
      delete r.variants;
    });
    assert.deepEqual(summarizeReport(report).problems, [
      '2 tests failed without a named exception',
      'named exception NE-002 is pending approval',
      'named exception NE-004 is pending approval',
    ]);
    const onlyPending = mutated((r) => Object.assign(findException(r, 'NE-004'), { approval: 'proposed', pending: true }));
    assert.deepEqual(summarizeReport(onlyPending).problems, ['named exception NE-004 is pending approval']);
  });

  it('a failed test', () => {
    const report = mutated((r) => {
      const test = r.suites[1].tests.find((t) => t.outcome === 'pass');
      test.outcome = 'fail';
      r.suites[1].summary.passed -= 1;
      r.suites[1].summary.failed += 1;
      r.summary.passed -= 1;
      r.summary.failed += 1;
      delete r.variants; // the variant's identical outcomes would no longer hold
    });
    assert.deepEqual(summarizeReport(report).problems, ['1 test failed without a named exception']);
  });

  it('a failed runner check, in the primary run or a variant', () => {
    const report = mutated((r) => {
      r.runnerChecks[1].status = 'FAIL';
      r.variants[0].runnerChecks[0].status = 'FAIL';
    });
    assert.deepEqual(summarizeReport(report).problems, [
      'runner check tenant-isolation failed',
      `variant "${report.variants[0].label}": runner check tenant-zero-unreachable failed`,
    ]);
  });

  it('a variant with failed tests', () => {
    const report = mutated((r) => {
      const v = r.variants[0];
      const passing = r.suites[1].tests.find((t) => t.outcome === 'pass');
      // One test passes in the primary run and fails here; one ran only here, and failed.
      v.summary.total += 1;
      v.summary.passed -= 1;
      v.summary.failed += 2;
      v.identicalOutcomes = false;
      v.differingTests = [
        { id: passing.id, primary: 'pass', variant: 'fail' },
        { id: 'I_EHR_SERVICE/new/I_EHR_SERVICE.new.robot::Only in the variant', primary: null, variant: 'fail' },
      ];
    });
    const summary = summarizeReport(report);
    assert.deepEqual(summary.problems, [`variant "${report.variants[0].label}": 2 tests failed without a named exception`]);
    assert.deepEqual(summary.variants[0].differingTests, report.variants[0].differingTests);
  });
});

describe('summarizeReport checks each variant against the primary run', () => {
  const rejects = (mutate, pattern) => assert.throws(() => summarizeReport(mutated(mutate)), pattern);
  const passingId = (r) => r.suites[1].tests.find((t) => t.outcome === 'pass').id;

  it('rejects a variant that claims identical outcomes although its summary differs', () => {
    rejects((r) => {
      r.variants[0].summary.passed -= 1;
      r.variants[0].summary.failed += 1;
    }, /variants\[0\]\.summary\.passed is 4 but the primary outcomes with differingTests applied is 5/);
  });

  it('rejects a dirty server build, in the variant or the primary run', () => {
    rejects((r) => (r.variants[0].server.commit += '-dirty'), /variants\[0\]: variant comparison requires clean server builds/);
    rejects((r) => {
      r.server.commit += '-dirty';
      r.variants[0].server.commit += '-dirty';
    }, /variants\[0\]: variant comparison requires clean server builds/);
  });

  it('rejects another server commit', () => {
    rejects((r) => (r.variants[0].server.commit = 'f'.repeat(64)), /variants\[0\]\.server\.commit does not match the primary run's server\.commit/);
  });

  // report.py (variant_entry) derives the label from the variant's configuration, so a label that disagrees with it
  // would publish one configuration's results under another's name.
  it('rejects a label that is not the one report.py derives from its storage and AQL setting', () => {
    const label = /variants\[0\]\.label must be "<server\.storage>, AQL on" or "<server\.storage>, AQL off" as the runner derives it from server\.storage and server\.aqlEnabled/;
    rejects((r) => (r.variants[0].label = 'InMemory, AQL off'), label);
    rejects((r) => (r.variants[0].label = 'SqlServer, AQL off'), label);
    rejects((r) => (r.variants[0].label = 'SqlServer AQL on'), label);
    rejects((r) => (r.variants[0].server.aqlEnabled = false), label);
    rejects((r) => (r.variants[0].server.storage = 'InMemory'), label);
  });

  it('accepts the label report.py derives', () => {
    assert.equal(fixtureReport().variants[0].label, 'SqlServer, AQL on');
    const summary = summarizeReport(
      mutated((r) => Object.assign(r.variants[0], { label: 'InMemory, AQL off', server: { ...r.variants[0].server, storage: 'InMemory', aqlEnabled: false } })),
    );
    assert.equal(summary.variants[0].label, 'InMemory, AQL off');
  });

  it('rejects another CNF repository, commit or profile, but not another vendor path', () => {
    for (const key of ['repository', 'commit', 'profile']) {
      rejects((r) => (r.variants[0].cnf[key] += 'x'), new RegExp(`variants\\[0\\]\\.cnf\\.${key} does not match the primary run's cnf\\.${key}`));
    }
    assert.doesNotThrow(() => summarizeReport(mutated((r) => (r.variants[0].cnf.vendorPath = 'vendor/elsewhere'))));
  });

  it('rejects a differing test listed twice, or whose outcomes do not differ', () => {
    rejects((r) => {
      const id = passingId(r);
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id, primary: 'pass', variant: 'fail' }, { id, primary: 'pass', variant: 'fail' }] });
    }, /duplicate differing test id at variants\[0\]\.differingTests\[1\]\.id/);
    rejects((r) => {
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: passingId(r), primary: 'pass', variant: 'pass' }] });
    }, /variants\[0\]\.differingTests\[0\] has the same outcome "pass" in both runs/);
  });

  it("rejects a primary side that is not the primary run's outcome", () => {
    rejects((r) => {
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: passingId(r), primary: 'skip', variant: 'fail' }] });
      r.variants[0].summary.passed -= 1;
      r.variants[0].summary.failed += 1;
    }, /variants\[0\]\.differingTests\[0\]\.primary is "skip" but the primary run's outcome is "pass"/);
    rejects((r) => {
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: passingId(r), primary: null, variant: 'fail' }] });
    }, /variants\[0\]\.differingTests\[0\]\.primary is null but the primary run's outcome is "pass"/);
    rejects((r) => {
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: 'I_EHR_SERVICE/x.robot::Absent', primary: 'pass', variant: null }] });
    }, /variants\[0\]\.differingTests\[0\]\.primary is "pass" but the primary run's outcome is null/);
  });

  it('rejects deltas that do not reproduce the variant summary', () => {
    rejects((r) => {
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: passingId(r), primary: 'pass', variant: 'fail' }] });
    }, /variants\[0\]\.summary\.passed is 5 but the primary outcomes with differingTests applied is 4/);
  });

  // The variant runs through the same runner, which refuses unconfigured suites, so a test of one cannot differ.
  it('rejects a differing test of a suite that is not configured, even when the summary balances', () => {
    rejects((r) => {
      const v = r.variants[0];
      Object.assign(v, { identicalOutcomes: false, differingTests: [{ id: 'NOT_A_CONFIGURED_SUITE/x.robot::Extra', primary: null, variant: 'pass' }] });
      v.summary.total += 1;
      v.summary.passed += 1;
    }, /variants\[0\]\.differingTests\[0\]\.id is of a suite that is not configured/);
  });

  it('accepts a differing test of a configured suite that did not run in the primary run', () => {
    const summary = summarizeReport(
      mutated((r) => {
        const dropped = r.suites.pop();
        recount(r);
        const v = r.variants[0];
        const extra = dropped.tests.find((t) => t.outcome === 'pass');
        v.summary = { ...r.summary, total: r.summary.total + 1, passed: r.summary.passed + 1 };
        Object.assign(v, { identicalOutcomes: false, differingTests: [{ id: extra.id, primary: null, variant: 'pass' }] });
      }),
    );
    assert.equal(summary.variants[0].differingTests.length, 1);
  });

  describe('against the approved exceptions that own the tests', () => {
    const KEYS = { pass: 'passed', fail: 'failed', 'named-exception': 'namedExceptions', skip: 'skipped' };
    // Records `id` as differing in the variant, and moves the variant summary the same way.
    const vary = (r, id, variant) => {
      const primary = findTest(r, id).outcome;
      const v = r.variants[0];
      v.identicalOutcomes = false;
      v.differingTests = [{ id, primary, variant }];
      v.summary[KEYS[primary]] -= 1;
      v.summary[KEYS[variant]] += 1;
    };
    const ownedId = (r) => findException(r, 'NE-005').tests[0];

    it('rejects a named exception, or a skip, for a test that no exception lists', () => {
      rejects((r) => vary(r, passingId(r), 'named-exception'), /variants\[0\]\.differingTests\[0\]\.variant is "named-exception".*must be one of "pass", "fail"/);
      rejects((r) => vary(r, passingId(r), 'skip'), /variants\[0\]\.differingTests\[0\]\.variant is "skip".*must be one of "pass", "fail"/);
    });

    it('rejects a named exception for a test that only a pending exception lists', () => {
      rejects((r) => {
        const ne005 = findException(r, 'NE-005');
        Object.assign(ne005, { approval: 'proposed', pending: true });
        Object.assign(findTest(r, ne005.tests[0]), { outcome: 'fail', exceptionId: null });
        recount(r);
        r.variants[0].summary = { ...r.summary };
        vary(r, ne005.tests[0], 'named-exception');
      }, /variants\[0\]\.differingTests\[0\]\.variant is "named-exception".*must be one of "pass", "fail"/);
    });

    it('rejects a fail for a test that an approved exception lists', () => {
      rejects((r) => vary(r, ownedId(r), 'fail'), /variants\[0\]\.differingTests\[0\]\.variant is "fail".*must be one of/);
    });

    it('accepts a skip for a listed test, and a fail for an unlisted one', () => {
      const withSkip = summarizeReport(mutated((r) => vary(r, ownedId(r), 'skip')));
      assert.equal(withSkip.variants[0].differingTests[0].variant, 'skip');
      assert.deepEqual(withSkip.problems, []);
      assert.doesNotThrow(() => summarizeReport(mutated((r) => vary(r, passingId(r), 'fail'))));
    });
  });

  it('accepts a variant in which a test did not run', () => {
    const summary = summarizeReport(
      mutated((r) => {
        Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id: passingId(r), primary: 'pass', variant: null }] });
        r.variants[0].summary.total -= 1;
        r.variants[0].summary.passed -= 1;
      }),
    );
    assert.equal(summary.variants[0].differingTests[0].variant, null);
    assert.deepEqual(summary.problems, []);
  });
});
