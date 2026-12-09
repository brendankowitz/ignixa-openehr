/**
 * Conformance report input (schema version 1). The real format is owned by the conformance runner;
 * see src/data/conformance/README.md.
 *
 * @typedef {{ test: string, reason: string }} ConformanceException
 * @typedef {{ name: string, passed: number, failed: number, skipped: number, exceptions: ConformanceException[] }} ConformanceSuite
 * @typedef {{ name: string, suites: ConformanceSuite[] }} ConformanceProfile
 * @typedef {{
 *   schemaVersion: 1,
 *   generatedAt: string,
 *   server: { name: string, version: string, commit: string },
 *   suite: { name: string, commit: string },
 *   profiles: ConformanceProfile[]
 * }} ConformanceReport
 *
 * @typedef {{ passed: number, failed: number, skipped: number, total: number }} Totals
 * @typedef {Totals & { name: string, exceptions: ConformanceException[] }} SuiteSummary
 * @typedef {Totals & { name: string, suites: SuiteSummary[] }} ProfileSummary
 */

const SUPPORTED_SCHEMA_VERSION = 1;

const fail = (message) => {
  throw new Error(`Invalid conformance report: ${message}`);
};

const requireString = (value, where) => {
  if (typeof value !== 'string' || value === '') {
    fail(`${where} must be a non-empty string`);
  }
  return value;
};

const ISO_8601_DATE_TIME = /^(\d{4})-(\d{2})-(\d{2})T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?(?:Z|[+-]\d{2}:\d{2})$/;

// Date.parse alone rolls impossible days over (Feb 30 becomes Mar 2), so the calendar day is checked too.
const isIsoDateTime = (value) => {
  const match = ISO_8601_DATE_TIME.exec(value);
  if (match === null || Number.isNaN(Date.parse(value))) {
    return false;
  }
  const [year, month, day] = match.slice(1).map(Number);
  return new Date(Date.UTC(year, month - 1, day)).getUTCDate() === day;
};

const requireIsoDateTime = (value, where) => {
  requireString(value, where);
  if (!isIsoDateTime(value)) {
    fail(`${where} must be an ISO 8601 date-time such as 2026-12-09T00:00:00Z (got ${JSON.stringify(value)})`);
  }
  return value;
};

const requireCount = (value, where) => {
  if (!Number.isInteger(value) || value < 0) {
    fail(`${where} must be a non-negative integer (got ${JSON.stringify(value)})`);
  }
  return value;
};

const requireArray = (value, where) => {
  if (!Array.isArray(value)) {
    fail(`${where} must be an array`);
  }
  return value;
};

const requireObject = (value, where) => {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    fail(`${where} must be an object`);
  }
  return value;
};

const addTotals = (items) => {
  const passed = items.reduce((sum, item) => sum + item.passed, 0);
  const failed = items.reduce((sum, item) => sum + item.failed, 0);
  const skipped = items.reduce((sum, item) => sum + item.skipped, 0);
  return { passed, failed, skipped, total: passed + failed + skipped };
};

function summarizeSuite(suite, profileName, index) {
  const where = `profile "${profileName}" suite #${index}`;
  requireObject(suite, where);
  const name = requireString(suite.name, `${where} name`);
  const label = `profile "${profileName}" suite "${name}"`;
  const passed = requireCount(suite.passed, `${label} passed`);
  const failed = requireCount(suite.failed, `${label} failed`);
  const skipped = requireCount(suite.skipped, `${label} skipped`);
  const exceptions = requireArray(suite.exceptions, `${label} exceptions`).map((entry, i) => {
    requireObject(entry, `${label} exceptions[${i}]`);
    return {
      test: requireString(entry.test, `${label} exceptions[${i}].test`),
      reason: requireString(entry.reason, `${label} exceptions[${i}].reason`),
    };
  });
  return { name, passed, failed, skipped, total: passed + failed + skipped, exceptions };
}

function summarizeProfile(profile, index) {
  requireObject(profile, `profile #${index}`);
  const name = requireString(profile.name, `profile #${index} name`);
  const suites = requireArray(profile.suites, `profile "${name}" suites`).map((suite, i) => summarizeSuite(suite, name, i));
  return { name, suites, ...addTotals(suites) };
}

/**
 * Validates a conformance report and computes pass/fail/skip totals per suite, per profile and overall.
 * Fails loudly so a malformed report breaks the build instead of rendering wrong numbers.
 *
 * @param {unknown} report parsed JSON
 * @returns {{ generatedAt: string, server: ConformanceReport['server'], suite: ConformanceReport['suite'], profiles: ProfileSummary[], totals: Totals }}
 * @throws {Error} on an unsupported `schemaVersion` or any shape violation
 */
export function summarizeReport(report) {
  requireObject(report, 'report');
  if (report.schemaVersion !== SUPPORTED_SCHEMA_VERSION) {
    fail(`unsupported schemaVersion ${JSON.stringify(report.schemaVersion)} (this site supports ${SUPPORTED_SCHEMA_VERSION})`);
  }
  const generatedAt = requireIsoDateTime(report.generatedAt, 'generatedAt');
  const server = requireObject(report.server, 'server');
  const suite = requireObject(report.suite, 'suite');
  const profiles = requireArray(report.profiles, 'profiles').map(summarizeProfile);

  return {
    generatedAt,
    server: {
      name: requireString(server.name, 'server.name'),
      version: requireString(server.version, 'server.version'),
      commit: requireString(server.commit, 'server.commit'),
    },
    suite: { name: requireString(suite.name, 'suite.name'), commit: requireString(suite.commit, 'suite.commit') },
    profiles,
    totals: addTotals(profiles),
  };
}
