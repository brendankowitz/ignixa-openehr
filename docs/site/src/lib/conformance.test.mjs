import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { summarizeReport } from './conformance.mjs';

const validReport = () => ({
  schemaVersion: 1,
  generatedAt: '2026-12-09T00:00:00Z',
  server: { name: 'Ignixa openEHR', version: '0.1.0', commit: 'abc1234' },
  suite: { name: 'openEHR CNF', commit: 'def5678' },
  profiles: [
    {
      name: 'CORE',
      suites: [
        { name: 'COMPOSITION', passed: 10, failed: 2, skipped: 1, exceptions: [{ test: 'T1', reason: 'not implemented' }] },
        { name: 'EHR', passed: 5, failed: 0, skipped: 0, exceptions: [] },
      ],
    },
    { name: 'AQL', suites: [{ name: 'QUERY', passed: 0, failed: 4, skipped: 0, exceptions: [] }] },
  ],
});

describe('summarizeReport', () => {
  it('totals per suite, per profile and overall', () => {
    const summary = summarizeReport(validReport());

    assert.deepEqual(summary.profiles[0].suites[0], {
      name: 'COMPOSITION',
      passed: 10,
      failed: 2,
      skipped: 1,
      total: 13,
      exceptions: [{ test: 'T1', reason: 'not implemented' }],
    });
    assert.deepEqual(
      { passed: summary.profiles[0].passed, failed: summary.profiles[0].failed, skipped: summary.profiles[0].skipped, total: summary.profiles[0].total },
      { passed: 15, failed: 2, skipped: 1, total: 18 },
    );
    assert.deepEqual(summary.totals, { passed: 15, failed: 6, skipped: 1, total: 22 });
  });

  it('carries the provenance fields through', () => {
    const summary = summarizeReport(validReport());
    assert.equal(summary.generatedAt, '2026-12-09T00:00:00Z');
    assert.equal(summary.server.commit, 'abc1234');
    assert.equal(summary.suite.name, 'openEHR CNF');
  });

  it('accepts a report with no profiles', () => {
    const report = { ...validReport(), profiles: [] };
    assert.deepEqual(summarizeReport(report).totals, { passed: 0, failed: 0, skipped: 0, total: 0 });
  });

  it('throws on an unknown schemaVersion', () => {
    assert.throws(() => summarizeReport({ ...validReport(), schemaVersion: 2 }), /schemaVersion.*2/);
  });

  it('throws on a missing schemaVersion', () => {
    const { schemaVersion, ...rest } = validReport();
    assert.throws(() => summarizeReport(rest), /schemaVersion/);
  });

  it('throws when the report is not an object', () => {
    assert.throws(() => summarizeReport(null), /object/);
    assert.throws(() => summarizeReport([]), /object/);
  });

  it('throws when profiles is not an array', () => {
    assert.throws(() => summarizeReport({ ...validReport(), profiles: {} }), /profiles/);
  });

  it('throws on a negative or non-integer count and names its location', () => {
    const negative = validReport();
    negative.profiles[0].suites[0].failed = -1;
    assert.throws(() => summarizeReport(negative), /CORE.*COMPOSITION.*failed/s);

    const fractional = validReport();
    fractional.profiles[0].suites[1].passed = 1.5;
    assert.throws(() => summarizeReport(fractional), /EHR.*passed/s);

    const text = validReport();
    text.profiles[1].suites[0].skipped = '1';
    assert.throws(() => summarizeReport(text), /QUERY.*skipped/s);
  });

  it('throws on a malformed exception entry', () => {
    const report = validReport();
    report.profiles[0].suites[0].exceptions = [{ test: 'T1' }];
    assert.throws(() => summarizeReport(report), /exceptions/);
  });

  it('throws when a profile or suite has no name', () => {
    const noProfileName = validReport();
    delete noProfileName.profiles[0].name;
    assert.throws(() => summarizeReport(noProfileName), /profile.*name/i);

    const noSuiteName = validReport();
    delete noSuiteName.profiles[0].suites[0].name;
    assert.throws(() => summarizeReport(noSuiteName), /suite.*name/i);
  });

  it('throws when server or suite provenance is missing', () => {
    const report = validReport();
    delete report.server;
    assert.throws(() => summarizeReport(report), /server/);
  });

  it('accepts ISO 8601 date-times with seconds, fractions and offsets', () => {
    for (const generatedAt of ['2026-12-09T00:00Z', '2026-12-09T00:00:00Z', '2026-12-09T11:52:31.257+13:00', '2026-12-09T00:00:00.5-05:30']) {
      assert.equal(summarizeReport({ ...validReport(), generatedAt }).generatedAt, generatedAt);
    }
  });

  it('rejects a generatedAt that is not an ISO 8601 date-time with a clear error', () => {
    for (const generatedAt of ['yesterday', '2026-12-09', '2026-12-09 00:00:00Z', '2026-12-09T00:00:00', 'Dec 9 2026', '2026-13-40T00:00:00Z', '2026-02-30T00:00:00Z', '2026-12-09T25:00:00Z']) {
      assert.throws(() => summarizeReport({ ...validReport(), generatedAt }), /generatedAt.*ISO 8601/, generatedAt);
    }
  });
});
