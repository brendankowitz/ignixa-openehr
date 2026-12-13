import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { describe, it } from 'node:test';
import { CONFIGURED_SUITE_IDS, parseConformanceReport, summarizeReport } from './conformance.mjs';

// The real, committed report (docs/conformance-report.json), the page's single source.
const REPORT_TEXT = readFileSync(new URL('../../../conformance-report.json', import.meta.url), 'utf8');
const realReport = () => JSON.parse(REPORT_TEXT);
const BLOB = 'https://github.com/brendankowitz/ignixa-openehr/blob/main/';

/** The real report with `mutate` applied to a fresh copy. */
const mutated = (mutate) => {
  const report = realReport();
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

describe('summarizeReport on the real report', () => {
  const raw = realReport();
  const summary = summarizeReport(raw);

  it('carries the totals and the per-suite summaries through', () => {
    assert.deepEqual(summary.summary, raw.summary);
    assert.deepEqual(
      summary.suites.map(({ id, title, summary: s }) => ({ id, title, summary: s })),
      raw.suites.map(({ id, title, summary: s }) => ({ id, title, summary: s })),
    );
    // The totals as published (265 tests, 137 passed, 125 named exceptions, 3 skipped, 0 failed) are the sum of the tests.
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

  it('links a repo-path reference to its GitHub blob, keeping the anchor', () => {
    const ne003 = summary.exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-003');
    assert.deepEqual(ne003.reference, {
      href: `${BLOB}src/Application/Ignixa.OpenEhr.Api/README.md#deviations-from-the-specification`,
      text: 'src/Application/Ignixa.OpenEhr.Api/README.md#deviations-from-the-specification',
      note: '',
    });
    const ne013 = summary.exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-013');
    assert.equal(ne013.evidence.href, `${BLOB}test/conformance/evidence/ne-013-not-run.json`);
  });

  it('keeps an http(s) reference as is, with any trailing note as text', () => {
    const ne004 = summary.exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-004');
    assert.deepEqual(ne004.reference, {
      href: 'https://specifications.openehr.org/releases/ITS-REST/latest/ehr.html',
      text: 'https://specifications.openehr.org/releases/ITS-REST/latest/ehr.html',
      note: '(computable/OAS/ehr-validation.openapi.yaml)',
    });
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
      raw.runner.adaptations.map((a) => a.id),
    );
    const ra4 = summary.adaptations.find((a) => a.id === 'RA-4');
    assert.deepEqual(ra4.files, raw.runner.adaptations.find((a) => a.id === 'RA-4').files);
    const ra3 = summary.adaptations.find((a) => a.id === 'RA-3');
    assert.ok(ra3.counts.some((c) => c.value === raw.runner.adaptations.find((a) => a.id === 'RA-3').leafFiles));
  });

  it('describes each variant by its configuration differences from the primary run', () => {
    assert.equal(summary.variants.length, raw.variants.length);
    const [variant] = summary.variants;
    assert.equal(variant.label, raw.variants[0].label);
    assert.equal(variant.identicalOutcomes, true);
    assert.deepEqual(
      variant.differences.map((d) => d.setting),
      ['Storage', 'AQL'],
    );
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
  it('parses and summarizes the real report text', () => {
    assert.deepEqual(parseConformanceReport(REPORT_TEXT, 'docs/conformance-report.json').summary, realReport().summary);
  });

  it('fails on invalid JSON, naming the source', () => {
    assert.throws(() => parseConformanceReport('{ "schemaVersion": ', 'docs/conformance-report.json'), /docs\/conformance-report\.json.*not valid JSON/);
  });
});

describe('summarizeReport rejects', () => {
  const rejects = (mutate, pattern) => assert.throws(() => summarizeReport(mutated(mutate)), pattern);

  it('a report that is not an object', () => {
    assert.throws(() => summarizeReport(null), /report must be an object/);
    assert.throws(() => summarizeReport([]), /report must be an object/);
  });

  it('a wrong or missing schemaVersion', () => {
    rejects((r) => (r.schemaVersion = '1.1'), /schemaVersion.*"1\.1"/);
    rejects((r) => (r.schemaVersion = 1), /schemaVersion.*1/);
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
    rejects((r) => (r.server.compatibility = { a: 1 }), /server\.compatibility\.a must be a non-empty string/);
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
    rejects((r) => (r.suites[0].tests[0].outcome = 'stale'), /suites\[0\]\.tests\[0\]\.outcome.*"stale"/);
  });

  it('a named-exception outcome without a known exceptionId', () => {
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'named-exception');
      test.exceptionId = 'NE-999';
    }, /exceptionId "NE-999"/);
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'named-exception');
      test.exceptionId = null;
    }, /exceptionId/);
  });

  it('an unknown named-exception category or approval', () => {
    rejects((r) => (r.namedExceptions[2].category = 'wont-fix'), /namedExceptions\[2\].*category.*"wont-fix"/);
    rejects((r) => (r.namedExceptions[2].approval = 'maybe'), /namedExceptions\[2\].*approval.*"maybe"/);
  });

  it('a duplicate suite id', () => {
    rejects((r) => r.suites.push(structuredClone(r.suites[0])), /duplicate suite id "I_DEFINITION_ADL14"/);
  });

  it('a duplicate test id, even when the counts still add up', () => {
    // Replacing one test id with another of the same suite keeps every summary balanced; only the ids show it.
    rejects((r) => (r.suites[1].tests[1].id = r.suites[1].tests[0].id), /duplicate test id ".*"/);
    rejects((r) => (r.suites[2].tests[5].id = r.suites[2].tests[0].id), /duplicate test id ".*"/);
  });

  it('a duplicate named-exception id', () => {
    rejects((r) => (r.namedExceptions[1].id = r.namedExceptions[0].id), /duplicate named exception id/);
  });

  it('a reference that is neither an http(s) URL nor a repository path', () => {
    for (const reference of ['ADR 2612', '/abs/path.md', '../outside.md', 'C:\\x.md', 'ftp://example.com/x']) {
      rejects((r) => (r.namedExceptions[0].reference = reference), /namedExceptions\[0\].*reference/);
    }
  });

  // The build log is public, and a reference's path, query or fragment can hold a token, so a bad reference or evidence
  // link is reported by its field path and a fixed reason only, never by any part of its value.
  it('a malformed reference or evidence link, without echoing any part of it', () => {
    const malformed = [
      'docs/MARKERPATH.md?q=MARKERQ#MARKERF',
      '../docs/MARKERPATH.md?q=MARKERQ#MARKERF',
      'https://example.org:99999/MARKERPATH?q=MARKERQ#MARKERF',
      'https://[MARKERPATH]/x?q=MARKERQ#MARKERF',
      { MARKERPATH: 'MARKERQ', MARKERF: 1 },
      '',
    ];
    for (const field of ['reference', 'evidence']) {
      for (const value of malformed) {
        assert.throws(
          () => summarizeReport(mutated((r) => (r.namedExceptions[3][field] = value))),
          (error) =>
            error.message.startsWith(`Invalid conformance report: namedExceptions[3] (${realReport().namedExceptions[3].id}).${field} `) &&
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
    rejects((r) => (r.runnerChecks[1].id = 'tenant-other'), /runnerChecks\[1\]\.id.*"tenant-other"/);
  });

  it('an unknown runner check status', () => {
    rejects((r) => (r.runnerChecks[0].status = 'pass'), /runnerChecks\[0\]\.status.*"pass"/);
  });

  it('a bad variant shape', () => {
    rejects((r) => (r.variants = {}), /variants must be an array/);
    rejects((r) => delete r.variants[0].label, /variants\[0\]\.label/);
    rejects((r) => delete r.variants[0].server.storage, /variants\[0\]\.server\.storage/);
    rejects((r) => (r.variants[0].identicalOutcomes = 'yes'), /variants\[0\]\.identicalOutcomes must be a boolean/);
    rejects((r) => (r.variants[0].summary.total += 1), /variants\[0\]\.summary: total/);
    rejects((r) => r.variants[0].runnerChecks.pop(), /variants\[0\]\.runnerChecks/);
    rejects((r) => (r.variants[0].differingTests = [{ id: 'x', primary: 'pass', variant: 'broken' }]), /variants\[0\]\.differingTests\[0\]\.variant.*"broken"/);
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
    }, /NE-001.*tests must not be empty/);
    assert.equal(findException(realReport(), 'NE-011').tests.length, 0);
    assert.equal(findException(realReport(), 'NE-011').category, 'sut-configuration');
  });

  it('rejects a pending flag that disagrees with the approval', () => {
    rejects((r) => (findException(r, 'NE-001').pending = true), /NE-001.*pending is true but approval is "approved"/);
    rejects((r) => (findException(r, 'NE-001').approval = 'proposed'), /NE-001.*pending is false but approval is "proposed"/);
  });

  it('rejects a pending exception that still classifies its tests', () => {
    rejects((r) => {
      const ne001 = findException(r, 'NE-001');
      ne001.approval = 'proposed';
      ne001.pending = true;
    }, /exceptionId "NE-001", expected null/);
  });

  it('accepts a pending exception whose tests keep their own outcome', () => {
    const summary = accepted((r) => {
      const ne005 = findException(r, 'NE-005');
      ne005.approval = 'proposed';
      ne005.pending = true;
      Object.assign(findTest(r, ne005.tests[0]), { outcome: 'fail', exceptionId: null });
      recount(r);
    });
    assert.deepEqual(summary.problems, ['1 test failed without a named exception']);
  });

  it('rejects a test listed by an approved exception without its exceptionId, or with another one', () => {
    rejects((r) => (findTest(r, findException(r, 'NE-005').tests[0]).exceptionId = null), /exceptionId null, expected "NE-005"/);
    rejects((r) => (findTest(r, findException(r, 'NE-005').tests[0]).exceptionId = 'NE-001'), /exceptionId "NE-001", expected "NE-005"/);
  });

  it('rejects a test listed by two exceptions', () => {
    rejects((r) => findException(r, 'NE-002').tests.push(findException(r, 'NE-001').tests[0]), /listed in both NE-001 and NE-002/);
    rejects((r) => findException(r, 'NE-001').tests.push(findException(r, 'NE-001').tests[0]), /listed in both NE-001 and NE-001/);
  });

  it('rejects an outcome the exception rules cannot produce', () => {
    // An unlisted test is pass or fail; a skip or named exception needs an approved exception that lists it.
    rejects((r) => {
      const test = r.suites[0].tests.find((t) => t.outcome === 'pass' && t.exceptionId === null);
      test.outcome = 'skip';
      recount(r);
    }, /outcome "skip".*must be one of "pass", "fail"/);
    // A listed test that failed is a named exception, never a fail.
    rejects((r) => {
      findTest(r, findException(r, 'NE-005').tests[0]).outcome = 'fail';
      recount(r);
    }, /outcome "fail".*must be one of "named-exception", "skip"/);
  });

  it('rejects a listed test that passed but is not marked stale', () => {
    rejects((r) => {
      findTest(r, findException(r, 'NE-005').tests[0]).outcome = 'pass';
      recount(r);
    }, /outcome "pass".*must be one of "named-exception", "skip"/);
  });

  it('accepts a stale test: listed, passed, marked stale, counted as a pass', () => {
    const summary = accepted((r) => {
      const ne005 = findException(r, 'NE-005');
      findTest(r, ne005.tests[0]).outcome = 'pass';
      ne005.staleTests = [ne005.tests[0]];
      recount(r);
    });
    const ne005 = summary.exceptionGroups.flatMap((g) => g.exceptions).find((e) => e.id === 'NE-005');
    assert.deepEqual(ne005.staleTests, ne005.tests);
    assert.equal(summary.summary.passed, realReport().summary.passed + 1);
  });

  it('rejects a stale test that did not pass, is not listed, did not run, or belongs to a pending exception', () => {
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      ne005.staleTests = [ne005.tests[0]];
    }, /outcome "named-exception".*must be one of "pass"/);
    rejects((r) => (findException(r, 'NE-005').staleTests = [findException(r, 'NE-001').tests[0]]), /NE-005.*staleTests.*not in its tests/);
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      const ghost = 'I_EHR_SERVICE/x/I_EHR_SERVICE.x.robot::Ghost';
      ne005.tests.push(ghost);
      ne005.staleTests = [ghost];
    }, /NE-005 has .*Ghost.* in staleTests, but that test did not run/);
    rejects((r) => {
      const ne005 = findException(r, 'NE-005');
      Object.assign(ne005, { approval: 'proposed', pending: true, staleTests: [ne005.tests[0]] });
      Object.assign(findTest(r, ne005.tests[0]), { outcome: 'pass', exceptionId: null });
      recount(r);
    }, /NE-005.*pending exception has staleTests/);
  });

  it('rejects a listed test of a suite that ran but is missing from the run', () => {
    rejects((r) => findException(r, 'NE-005').tests.push('I_EHR_SERVICE/x/I_EHR_SERVICE.x.robot::Ghost'), /NE-005 lists .*Ghost.*did not run/);
  });

  it('accepts a partial run in which an exception lists tests of a suite that did not run', () => {
    const summary = accepted((r) => {
      const dropped = r.suites.pop();
      assert.ok(r.namedExceptions.some((e) => e.tests.some((t) => t.startsWith(`${dropped.id}/`))));
      recount(r);
    });
    assert.equal(summary.suites.length, realReport().suites.length - 1);
  });

  it('rejects a listed test of a suite that is not configured, even in a partial run', () => {
    const typo = 'NOT_A_CONFIGURED_SUITE/missing.robot::Missing';
    rejects((r) => findException(r, 'NE-005').tests.push(typo), /NE-005 lists .*NOT_A_CONFIGURED_SUITE.*not a configured suite/);
    rejects((r) => {
      r.suites.pop();
      findException(r, 'NE-005').tests.push(typo);
      recount(r);
    }, /NE-005 lists .*NOT_A_CONFIGURED_SUITE.*not a configured suite/);
  });

  it('configures exactly the suites of test/conformance/conformance.json', () => {
    const config = JSON.parse(readFileSync(new URL('../../../../test/conformance/conformance.json', import.meta.url), 'utf8'));
    assert.deepEqual([...CONFIGURED_SUITE_IDS], config.suites.map((suite) => suite.id));
  });

  it('rejects a test whose id does not belong to its suite', () => {
    rejects((r) => (r.suites[1].tests[0].id = 'I_DEFINITION_ADL14/x/y.robot::Moved'), /suites\[1\]\.tests\[0\]\.id .* must start with "I_EHR_SERVICE\/"/);
  });

  // runner.py (_select_suites) refuses a suite that conformance.json does not configure, so a report holding one was not
  // written by the runner; counting its tests would inflate the published totals.
  it('rejects a suite that is not configured, even when every summary balances', () => {
    rejects((r) => {
      r.suites.push({
        id: 'NOT_A_CONFIGURED_SUITE',
        title: 'Not configured',
        summary: outcomeCounts([]),
        tests: [{ id: 'NOT_A_CONFIGURED_SUITE/x.robot::Extra', name: 'Extra', outcome: 'pass', exceptionId: null }],
      });
      recount(r);
      r.variants[0].summary = { ...r.summary };
      assert.equal(r.summary.passed, realReport().summary.passed + 1);
    }, /suites\[5\]\.id must be one of .*"I_EHR_CONTRIBUTION" \(got "NOT_A_CONFIGURED_SUITE"\)/);
  });

  it('accepts a partial run of any subset of the configured suites', () => {
    const summary = accepted((r) => {
      r.suites = r.suites.filter((s) => ['I_EHR_STATUS', 'I_EHR_CONTRIBUTION'].includes(s.id));
      recount(r);
    });
    assert.deepEqual(summary.suites.map((s) => s.id), ['I_EHR_STATUS', 'I_EHR_CONTRIBUTION']);
  });
});

describe('summarizeReport flags, without failing,', () => {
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
    }, /variants\[0\]\.summary\.passed is 136 but the primary outcomes with differingTests applied is 137/);
  });

  it('rejects a dirty server build, in the variant or the primary run', () => {
    rejects((r) => (r.variants[0].server.commit += '-dirty'), /variants\[0\]: variant comparison requires clean server builds/);
    rejects((r) => {
      r.server.commit += '-dirty';
      r.variants[0].server.commit += '-dirty';
    }, /variants\[0\]: variant comparison requires clean server builds/);
  });

  it('rejects another server commit', () => {
    rejects((r) => (r.variants[0].server.commit = 'f'.repeat(64)), /variants\[0\]\.server\.commit "f+" differs from the primary run's/);
  });

  // report.py (variant_entry) derives the label from the variant's configuration, so a label that disagrees with it
  // would publish one configuration's results under another's name.
  it('rejects a label that is not the one report.py derives from its storage and AQL setting', () => {
    const label = /variants\[0\]\.label "(.*)" must be "SqlServer, AQL on", as the runner derives it from server\.storage and server\.aqlEnabled/;
    rejects((r) => (r.variants[0].label = 'InMemory, AQL off'), label);
    rejects((r) => (r.variants[0].label = 'SqlServer, AQL off'), label);
    rejects((r) => (r.variants[0].label = 'SqlServer AQL on'), label);
    rejects((r) => (r.variants[0].server.aqlEnabled = false), /variants\[0\]\.label "SqlServer, AQL on" must be "SqlServer, AQL off"/);
    rejects((r) => (r.variants[0].server.storage = 'InMemory'), /variants\[0\]\.label "SqlServer, AQL on" must be "InMemory, AQL on"/);
  });

  it('accepts the label report.py derives', () => {
    assert.equal(realReport().variants[0].label, 'SqlServer, AQL on');
    const summary = summarizeReport(
      mutated((r) => Object.assign(r.variants[0], { label: 'InMemory, AQL off', server: { ...r.variants[0].server, storage: 'InMemory', aqlEnabled: false } })),
    );
    assert.equal(summary.variants[0].label, 'InMemory, AQL off');
  });

  it('rejects another CNF repository, commit or profile, but not another vendor path', () => {
    for (const key of ['repository', 'commit', 'profile']) {
      rejects((r) => (r.variants[0].cnf[key] += 'x'), new RegExp(`variants\\[0\\]\\.cnf\\.${key} .* differs from the primary run's`));
    }
    assert.doesNotThrow(() => summarizeReport(mutated((r) => (r.variants[0].cnf.vendorPath = 'vendor/elsewhere'))));
  });

  it('rejects a differing test listed twice, or whose outcomes do not differ', () => {
    rejects((r) => {
      const id = passingId(r);
      Object.assign(r.variants[0], { identicalOutcomes: false, differingTests: [{ id, primary: 'pass', variant: 'fail' }, { id, primary: 'pass', variant: 'fail' }] });
    }, /duplicate variants\[0\]\.differingTests id/);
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
    }, /variants\[0\]\.summary\.passed is 137 but the primary outcomes with differingTests applied is 136/);
  });

  // The variant runs through the same runner, which refuses unconfigured suites, so a test of one cannot differ.
  it('rejects a differing test of a suite that is not configured, even when the summary balances', () => {
    rejects((r) => {
      const v = r.variants[0];
      Object.assign(v, { identicalOutcomes: false, differingTests: [{ id: 'NOT_A_CONFIGURED_SUITE/x.robot::Extra', primary: null, variant: 'pass' }] });
      v.summary.total += 1;
      v.summary.passed += 1;
    }, /variants\[0\]\.differingTests\[0\]\.id "NOT_A_CONFIGURED_SUITE\/x\.robot::Extra" is of suite "NOT_A_CONFIGURED_SUITE", which is not a configured suite/);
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
