/**
 * Validates and summarizes the openEHR CNF conformance report, `docs/conformance-report.json`, written by
 * test/conformance/run_cnf.py (schema "1.0"; see "Outputs" in test/conformance/README.md). The page renders only what
 * this returns, so a report the site does not understand fails the build instead of publishing wrong numbers.
 * Unknown extra keys are ignored: the format is additive.
 */
import { hasUserinfo } from './url-userinfo.mjs';

const SUPPORTED_SCHEMA_VERSION = '1.0';
const REPO_BLOB_URL = 'https://github.com/brendankowitz/ignixa-openehr/blob/main/';
const REPO_TREE_URL = 'https://github.com/brendankowitz/ignixa-openehr/tree/main/';

/** Test outcomes, mapped to the summary key that counts them. */
const OUTCOME_KEYS = Object.freeze({ pass: 'passed', fail: 'failed', 'named-exception': 'namedExceptions', skip: 'skipped' });
const SUMMARY_KEYS = ['total', 'passed', 'failed', 'namedExceptions', 'skipped'];
/** Named-exception categories, in the order the page lists them. */
export const CATEGORIES = Object.freeze(['spec-deviation', 'out-of-scope', 'upstream-defect', 'upstream-not-ready', 'sut-configuration']);
const APPROVALS = ['approved', 'proposed'];
/** The runner checks every report has exactly one of, in the order the page lists them. */
const RUNNER_CHECK_IDS = ['tenant-zero-unreachable', 'tenant-isolation'];
const CHECK_STATUSES = ['PASS', 'FAIL'];

/**
 * Every message below reaches the public build log, so it names a field path and a fixed reason, never a string taken
 * from the report (a repository URL, commit, id, label or test name can hold a token or any other text). What may be
 * shown: integers, and names this module supplies itself (allowed values, suite ids it configures, outcome names a
 * check has already validated).
 */
const fail = (message) => {
  throw new Error(`Invalid conformance report: ${message}`);
};

const show = (value) => JSON.stringify(value);

/** The kind of a value, for "got ..." in a message; the value itself is never shown. */
const kindOf = (value) => {
  if (value === undefined) return 'missing';
  if (value === null) return 'null';
  if (Array.isArray(value)) return 'an array';
  if (value === '') return 'an empty string';
  return `a ${typeof value}`;
};

const requireObject = (value, where) => {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    fail(`${where} must be an object`);
  }
  return value;
};

const requireString = (value, where) => {
  if (typeof value !== 'string' || value === '') {
    fail(`${where} must be a non-empty string (got ${kindOf(value)})`);
  }
  return value;
};

const requireBoolean = (value, where) => {
  if (typeof value !== 'boolean') {
    fail(`${where} must be a boolean (got ${kindOf(value)})`);
  }
  return value;
};

const requireCount = (value, where) => {
  if (!Number.isInteger(value) || value < 0) {
    fail(`${where} must be a non-negative integer (got ${kindOf(value)})`);
  }
  return value;
};

const requireArray = (value, where) => {
  if (!Array.isArray(value)) {
    fail(`${where} must be an array`);
  }
  return value;
};

const requireOneOf = (value, allowed, where) => {
  if (!allowed.includes(value)) {
    fail(`${where} must be one of ${allowed.map(show).join(', ')} (got ${kindOf(value)})`);
  }
  return value;
};

const optional = (value, check, where) => (value === undefined ? undefined : check(value, where));

const requireStrings = (value, where) => requireArray(value, where).map((item, i) => requireString(item, `${where}[${i}]`));

/**
 * Fails on the first entry whose value occurs earlier; the runner rejects duplicate ids, so counts over them would be
 * inflated. `entries` are `[value, path]` pairs, the path being what the message names.
 */
const requireUnique = (entries, what) => {
  const seen = new Set();
  for (const [value, path] of entries) {
    if (seen.has(value)) fail(`duplicate ${what} at ${path}`);
    seen.add(value);
  }
};

const ISO_8601_DATE_TIME = /^(\d{4})-(\d{2})-(\d{2})T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?(?:Z|[+-]\d{2}:\d{2})$/;

// Date.parse alone rolls impossible days over (Feb 30 becomes Mar 2), so the calendar day is checked too.
const requireIsoDateTime = (value, where) => {
  requireString(value, where);
  const match = ISO_8601_DATE_TIME.exec(value);
  const valid =
    match !== null &&
    !Number.isNaN(Date.parse(value)) &&
    new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]))).getUTCDate() === Number(match[3]);
  if (!valid) {
    fail(`${where} must be an ISO 8601 date-time such as 2026-12-13T18:24:21Z`);
  }
  return value;
};

/** A summary: non-negative integer counts whose parts add up to `total`. */
function readSummary(value, where) {
  requireObject(value, where);
  const summary = Object.fromEntries(SUMMARY_KEYS.map((key) => [key, requireCount(value[key], `${where}.${key}`)]));
  const parts = summary.passed + summary.failed + summary.namedExceptions + summary.skipped;
  if (summary.total !== parts) {
    fail(`${where}: total ${summary.total} must equal passed + failed + namedExceptions + skipped (${parts})`);
  }
  return summary;
}

/** Fails unless `actual` has the same counts as `expected`, naming the first outcome count (then total) that differs. */
function requireSameSummary(actual, expected, where, against) {
  const key = [...SUMMARY_KEYS.slice(1), 'total'].find((k) => actual[k] !== expected[k]);
  if (key !== undefined) {
    fail(`${where}.${key} is ${actual[key]} but the ${against} is ${expected[key]}`);
  }
}

const countOutcomes = (outcomes) => {
  const summary = { total: outcomes.length, passed: 0, failed: 0, namedExceptions: 0, skipped: 0 };
  for (const outcome of outcomes) summary[OUTCOME_KEYS[outcome]] += 1;
  return summary;
};

const addSummaries = (summaries) =>
  Object.fromEntries(SUMMARY_KEYS.map((key) => [key, summaries.reduce((sum, s) => sum + s[key], 0)]));

const readCnf = (value, where) => {
  requireObject(value, where);
  return {
    repository: requireString(value.repository, `${where}.repository`),
    commit: requireString(value.commit, `${where}.commit`),
    vendorPath: requireString(value.vendorPath, `${where}.vendorPath`),
    profile: requireString(value.profile, `${where}.profile`),
  };
};

const readServer = (value, where) => {
  requireObject(value, where);
  const compatibility = requireObject(value.compatibility, `${where}.compatibility`);
  return {
    commit: requireString(value.commit, `${where}.commit`),
    storage: requireString(value.storage, `${where}.storage`),
    tenancyMode: requireString(value.tenancyMode, `${where}.tenancyMode`),
    baseUrlTemplate: requireString(value.baseUrlTemplate, `${where}.baseUrlTemplate`),
    authentication: requireString(value.authentication, `${where}.authentication`),
    aqlEnabled: requireBoolean(value.aqlEnabled, `${where}.aqlEnabled`),
    compatibility: Object.entries(compatibility).map(([key, setting], i) => [key, requireString(setting, `${where}.compatibility entry ${i}`)]),
  };
};

/** The configuration of a run as display rows; a variant's differences are the rows whose values differ. */
const configurationRows = (cnf, server) => [
  { setting: 'CNF repository', value: cnf.repository },
  { setting: 'CNF commit', value: cnf.commit },
  { setting: 'CNF profile', value: cnf.profile },
  { setting: 'Server commit', value: server.commit },
  { setting: 'Storage', value: server.storage },
  { setting: 'Tenancy', value: server.tenancyMode },
  { setting: 'Base URL template', value: server.baseUrlTemplate },
  { setting: 'Authentication', value: server.authentication },
  { setting: 'AQL', value: server.aqlEnabled ? 'enabled' : 'disabled' },
  ...server.compatibility.map(([key, value]) => ({ setting: `Compatibility: ${key}`, value })),
];

const configurationDifferences = (primary, variant) => {
  const before = new Map(primary.map((row) => [row.setting, row.value]));
  const after = new Map(variant.map((row) => [row.setting, row.value]));
  return [...new Set([...before.keys(), ...after.keys()])]
    .filter((setting) => before.get(setting) !== after.get(setting))
    .map((setting) => ({ setting, primary: before.get(setting) ?? 'not set', variant: after.get(setting) ?? 'not set' }));
};

/** Exactly one check per id in RUNNER_CHECK_IDS, returned in that order. */
function readRunnerChecks(value, where) {
  const checks = requireArray(value, where).map((check, i) => {
    requireObject(check, `${where}[${i}]`);
    return {
      id: requireOneOf(check.id, RUNNER_CHECK_IDS, `${where}[${i}].id`),
      status: requireOneOf(check.status, CHECK_STATUSES, `${where}[${i}].status`),
      detail: requireString(check.detail, `${where}[${i}].detail`),
    };
  });
  return RUNNER_CHECK_IDS.map((id) => {
    const matching = checks.filter((check) => check.id === id);
    if (matching.length !== 1) {
      fail(`${where} must hold exactly one "${id}" check (found ${matching.length})`);
    }
    return matching[0];
  });
}

const readOutcome = (value, where) => requireOneOf(value, Object.keys(OUTCOME_KEYS), where);

/**
 * The outcomes report.py (classify_outcome) can derive from each Robot status: PASS is `pass` (stale when listed), or,
 * when the body ran `Pass Execution`, `skip` if listed else `fail`; FAIL is `named-exception` if listed else `fail`; SKIP
 * is `skip` if listed else `fail`. It stops the run on any other status, so every test carries one of these three.
 * Whether the test is listed is checked separately (checkNamedExceptions); together they give classify_outcome exactly.
 */
const OUTCOMES_BY_ROBOT_STATUS = Object.freeze({ PASS: ['pass', 'skip', 'fail'], FAIL: ['named-exception', 'fail'], SKIP: ['skip', 'fail'] });

/** A test's outcome, which must be one report.py derives from its `robotStatus`. */
function readTestOutcome(test, at) {
  const outcome = readOutcome(test.outcome, `${at}.outcome`);
  const robotStatus = requireOneOf(test.robotStatus, Object.keys(OUTCOMES_BY_ROBOT_STATUS), `${at}.robotStatus`);
  const allowed = OUTCOMES_BY_ROBOT_STATUS[robotStatus];
  if (!allowed.includes(outcome)) {
    fail(`${at}.outcome must be one of ${allowed.map(show).join(', ')} for robotStatus ${show(robotStatus)}`);
  }
  return outcome;
}

/**
 * The characters Python's str.strip() removes (str.isspace), which named_exceptions.py (_required_text) treats as blank.
 * JS trim() differs: it also strips U+FEFF and misses U+001C..U+001F and U+0085.
 */
const PYTHON_BLANK = /^[\t\n\v\f\r\x1c-\x1f \x85\xa0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]*$/;

/** named_exceptions.py (_required_text): a string that is not empty or only whitespace. */
const requireText = (value, where) => {
  if (typeof value !== 'string' || PYTHON_BLANK.test(value)) {
    fail(`${where} must be a string that is not empty or whitespace (got ${kindOf(value)})`);
  }
  return value;
};

/** A repository-relative POSIX path with no empty, `.` or `..` segment, as named_exceptions.py (_parse_evidence) requires. */
const isRepoRelativePosixPath = (path) =>
  !path.startsWith('/') && !path.includes('\\') && !path.includes(':') && path.split('/').every((segment) => segment !== '' && segment !== '.' && segment !== '..');

/**
 * The GitHub blob URL of a tracked file, or tree URL of a tracked directory, each path segment percent-encoded. Null
 * when git does not track the path, or when a segment cannot be encoded (a lone surrogate, which JSON can escape and
 * named_exceptions.py accepts): the text is then shown without a link.
 * @param {string} path repository-relative, POSIX
 * @param {(path: string) => 'file' | 'directory' | undefined} isTracked what git tracks at `path`
 */
const repoHref = (path, isTracked) => {
  const kind = isTracked(path);
  if (kind === undefined) return null;
  try {
    return `${kind === 'directory' ? REPO_TREE_URL : REPO_BLOB_URL}${path.split('/').map(encodeURIComponent).join('/')}`;
  } catch (error) {
    if (error instanceof URIError) return null;
    throw error;
  }
};

/**
 * named_exceptions.py (_parse_evidence): a repository-relative POSIX path ending in `.json`, so never a URL (no `:`) or
 * an anchor (it must end in `.json`). Validation only; evidenceHref builds the link.
 */
function readEvidence(value, where) {
  if (typeof value !== 'string' || !value.endsWith('.json') || !isRepoRelativePosixPath(value)) {
    fail(`${where} must be a repository-relative POSIX path to a .json file`);
  }
  return { text: value };
}

/**
 * Where a validated evidence path links to: its GitHub blob when git tracks it, otherwise null and it is shown as text.
 * Any `#` or `?` is part of a file name and is percent-encoded in the link.
 * @param {string} path a path readEvidence accepted
 * @param {{ isTracked: (path: string) => 'file' | 'directory' | undefined }} tracking what git tracks, per repository-relative path
 * @returns {string | null}
 */
export const evidenceHref = (path, { isTracked }) => repoHref(path, isTracked);

// A URL reference must be the whole link: whitespace or a control character means a URL followed by a note, or a URL
// the parser would silently repair. Control is every Cc character: C0, DEL and C1, U+0085 (NEL) included, which JS `\s`
// misses although Python counts it as whitespace. Not applied to a repository path, which git alone decides.
const NOT_IN_URL = /[\s\x00-\x1f\x7f-\x9f]/;
const NOT_IN_FRAGMENT = /[\s\x00-\x1f\x7f-\x9f]/g;

/**
 * Where a named exception's reference links to, or null when it is shown as text. named_exceptions.py accepts any
 * non-blank reference; only two shapes become links:
 * - a repository path, decided by git and not by its shape: the whole reference, or else the part before its first
 *   `#anchor`, names a tracked file (GitHub blob) or a tracked directory (GitHub tree), each segment percent-encoded
 *   (a `#` in a tracked name as %23) and the `#anchor` kept, with any
 *   whitespace or control character (C1 included) in it encoded. A bare word such as `TBD` therefore stays text, `README.md` links
 *   because it is tracked, and so does a tracked name with spaces. Control characters are not excluded either: git can
 *   track such names, so only what git tracks decides;
 * - an http(s) URL with a host and no userinfo (not even an empty one), as the URL parser serializes it. The whole
 *   reference must be the URL: anything with whitespace, such as a URL followed by a note, or with a control character
 *   (C0, DEL or C1, U+0085 included) is text.
 * @param {string} reference a validated, non-blank reference
 * @param {{ isTracked: (path: string) => 'file' | 'directory' | undefined }} tracking what git tracks, per repository-relative path
 * @returns {string | null}
 */
export function referenceHref(reference, { isTracked }) {
  // A lone surrogate cannot be percent-encoded, and the URL parser would silently replace it, so the text is shown as is.
  if (!reference.isWellFormed()) return null;
  // Whatever its spelling (`https:///user@host/` too), a reference a browser reads as a URL with userinfo is never a link,
  // not even to a tracked path spelled so.
  if (hasUserinfo(reference)) return null;
  if (/^https?:\/\//i.test(reference)) {
    if (NOT_IN_URL.test(reference)) return null;
    const authority = reference.slice(reference.indexOf('//') + 2).split(/[/?#]/, 1)[0];
    if (authority === '' || reference.includes('\\') || !URL.canParse(reference)) return null;
    const url = new URL(reference);
    return url.hostname !== '' ? url.href : null;
  }
  // Git can track a name holding `#`, so the whole reference is looked up first (its `#` then encoded as %23); only when
  // git does not track it is the part after the first `#` read as an anchor.
  const whole = repoHref(reference, isTracked);
  const anchorAt = reference.indexOf('#');
  if (whole !== null || anchorAt === -1) return whole;
  const href = repoHref(reference.slice(0, anchorAt), isTracked);
  return href === null ? null : `${href}${reference.slice(anchorAt).replace(NOT_IN_FRAGMENT, encodeURIComponent)}`;
}

function readAdaptation(value, where) {
  requireObject(value, where);
  const counts = [
    ['removed', 'Removed'],
    ['leafFiles', 'Leaf files'],
    ['firstTenantId', 'First tenant id'],
  ]
    .filter(([key]) => value[key] !== undefined)
    .map(([key, label]) => ({ label, value: requireCount(value[key], `${where}.${key}`) }));
  return {
    id: requireString(value.id, `${where}.id`),
    description: requireString(value.description, `${where}.description`),
    counts,
    files: optional(value.files, requireStrings, `${where}.files`) ?? [],
    evidence: optional(value.evidence, requireString, `${where}.evidence`),
  };
}

/** adaptations.py (build_adaptations) always emits these, and RA-4 only when the layout shim is enabled. */
const REQUIRED_ADAPTATION_IDS = ['RA-1', 'RA-2', 'RA-3'];
const OPTIONAL_ADAPTATION_IDS = ['RA-4'];

/** The runner adaptations in report order: RA-1 to RA-3 exactly once each and RA-4 at most once, so none is lost unseen. */
function readAdaptations(value, where) {
  const adaptations = requireArray(value, where).map((a, i) => readAdaptation(a, `${where}[${i}]`));
  const count = (id) => adaptations.filter((a) => a.id === id).length;
  for (const id of REQUIRED_ADAPTATION_IDS) {
    if (count(id) !== 1) fail(`${where} must hold exactly one ${show(id)} adaptation (found ${count(id)})`);
  }
  for (const id of OPTIONAL_ADAPTATION_IDS) {
    if (count(id) > 1) fail(`${where} must hold at most one ${show(id)} adaptation (found ${count(id)})`);
  }
  return adaptations;
}

function readNamedException(value, index) {
  const where = `namedExceptions[${index}]`;
  requireObject(value, where);
  const id = requireText(value.id, `${where}.id`);
  const category = requireOneOf(value.category, CATEGORIES, `${where}.category`);
  const approval = requireOneOf(value.approval, APPROVALS, `${where}.approval`);
  // The runner marks exactly the proposed exceptions `"pending": true` and omits the key otherwise.
  const pending = optional(value.pending, requireBoolean, `${where}.pending`) ?? false;
  if (pending !== (approval === 'proposed')) {
    fail(`${where}.pending is ${pending} but approval is ${show(approval)}`);
  }
  const tests = requireStrings(value.tests, `${where}.tests`);
  if (tests.length === 0 && category !== 'sut-configuration') {
    fail(`${where}.tests must not be empty (only a sut-configuration exception applies to the whole run)`);
  }
  // named_exceptions.py (_parse_tests) requires exact ids.
  const wildcardAt = tests.findIndex((test) => test.includes('*') || test.includes('?'));
  if (wildcardAt !== -1) {
    fail(`${where}.tests[${wildcardAt}] must be an exact test id, without the wildcard * or ?`);
  }
  const staleTests = optional(value.staleTests, requireStrings, `${where}.staleTests`) ?? [];
  const notListed = staleTests.find((test) => !tests.includes(test));
  if (notListed !== undefined) {
    fail(`${where}.staleTests must only list tests that are in ${where}.tests`);
  }
  if (pending && staleTests.length > 0) {
    fail(`${where}: a pending exception has staleTests, but it classifies none of its tests`);
  }
  const reference = requireText(value.reference, `${where}.reference`);
  return {
    id,
    title: requireText(value.title, `${where}.title`),
    category,
    reason: requireText(value.reason, `${where}.reason`),
    reference: { text: reference },
    approval,
    pending,
    tests,
    staleTests,
    evidence: optional(value.evidence, readEvidence, `${where}.evidence`),
  };
}

const suiteOf = (testId) => testId.split('/', 1)[0];

/**
 * The suites test/conformance/conformance.json configures (profile CORE). The report does not carry this list, and
 * named_exceptions.py (check_tests_exist) rejects a listed test of any other suite even in a partial `--suite` run, so
 * this closed set is the only way to tell a suite that was left out of a run from one that does not exist. A unit test
 * asserts it equals conformance.json's suites, so the two cannot drift.
 */
export const CONFIGURED_SUITE_IDS = Object.freeze(['I_DEFINITION_ADL14', 'I_EHR_SERVICE', 'I_EHR_STATUS', 'I_EHR_COMPOSITION', 'I_EHR_CONTRIBUTION']);

/** Maps each listed test id to the exception that lists it; a test listed twice is an error (named_exceptions.py). */
function listOwners(namedExceptions) {
  const owners = new Map();
  namedExceptions.forEach((exception, index) => {
    for (const testId of exception.tests) {
      if (owners.has(testId)) {
        fail(`namedExceptions[${index}].tests lists a test already listed by namedExceptions[${namedExceptions.indexOf(owners.get(testId))}]`);
      }
      owners.set(testId, exception);
    }
  });
  return owners;
}

/** The exception that classifies the test: the approved one that lists it, never a pending one. */
const classifierOf = (owners, testId) => {
  const owner = owners.get(testId);
  return owner !== undefined && !owner.pending ? owner : null;
};

/**
 * Cross-checks the named exceptions against the executed tests with the runner's outcome rules (test/conformance,
 * report.py): each test is listed by at most one exception; only an approved exception classifies its tests, so a test
 * carries the id of the approved exception that lists it and otherwise null; an unclassified test is `pass` or `fail`;
 * a classified one is `named-exception` or `skip`, or `pass` exactly when it is in the exception's `staleTests`.
 * A listed test must belong to a configured suite, and must have run unless its suite did not run at all (a partial
 * `--suite` run).
 */
function checkNamedExceptions(namedExceptions, owners, suites) {
  const located = new Map(suites.flatMap((suite, si) => suite.tests.map((test, ti) => [test.id, { test, at: `suites[${si}].tests[${ti}]` }])));
  const suitesRun = new Set(suites.map((suite) => suite.id));
  const nameOf = (exception) => `namedExceptions[${namedExceptions.indexOf(exception)}]`;
  for (const [testId, exception] of owners) {
    if (!CONFIGURED_SUITE_IDS.includes(suiteOf(testId))) {
      fail(`${nameOf(exception)}.tests lists a test of a suite that is not configured`);
    }
    if (located.has(testId)) continue;
    if (exception.staleTests.includes(testId)) {
      fail(`${nameOf(exception)}.staleTests lists a test that did not run`);
    }
    if (suitesRun.has(suiteOf(testId))) {
      fail(`${nameOf(exception)}.tests lists a test that did not run although its suite ran`);
    }
  }
  for (const { test, at } of located.values()) {
    const owner = classifierOf(owners, test.id);
    const classifiedBy = owner === null ? null : owner.id;
    if (test.exceptionId !== classifiedBy) {
      fail(
        owner === null
          ? `${at}.exceptionId must be null: no approved named exception lists the test`
          : `${at}.exceptionId must be the id of ${nameOf(owner)}, the approved exception that lists the test`,
      );
    }
    const allowed = owner === null ? ['pass', 'fail'] : owner.staleTests.includes(test.id) ? ['pass'] : ['named-exception', 'skip'];
    if (!allowed.includes(test.outcome)) {
      const because = owner === null ? 'no approved named exception lists the test' : `${nameOf(owner)} lists the test${allowed[0] === 'pass' ? ' as stale' : ''}`;
      fail(`${at}.outcome must be one of ${allowed.map(show).join(', ')} because ${because}`);
    }
  }
}

/**
 * A suite with its summary checked against its tests' outcomes; each test id starts with the suite id. The suite must be
 * configured: runner.py (_select_suites) refuses any other, so a report with one was not written by the runner.
 */
function readSuite(value, index) {
  const where = `suites[${index}]`;
  requireObject(value, where);
  const id = requireOneOf(requireString(value.id, `${where}.id`), CONFIGURED_SUITE_IDS, `${where}.id`);
  const tests = requireArray(value.tests, `${where}.tests`).map((test, i) => {
    const at = `${where}.tests[${i}]`;
    requireObject(test, at);
    const testId = requireString(test.id, `${at}.id`);
    if (!testId.startsWith(`${id}/`)) {
      fail(`${at}.id must start with ${show(`${id}/`)}`);
    }
    const outcome = readTestOutcome(test, at);
    const exceptionId = test.exceptionId === null || test.exceptionId === undefined ? null : requireString(test.exceptionId, `${at}.exceptionId`);
    return { id: testId, name: requireString(test.name, `${at}.name`), outcome, exceptionId };
  });
  // runner.py (_collect_suites) stops on a suite with no test results, so every suite it reports ran at least one test.
  if (tests.length === 0) {
    fail(`${where}.tests must not be empty: the runner records at least one test for every suite it runs`);
  }
  const summary = readSummary(value.summary, `${where}.summary`);
  requireSameSummary(summary, countOutcomes(tests.map((t) => t.outcome)), `${where}.summary`, 'count over its tests');
  return { id, title: requireString(value.title, `${where}.title`), summary, tests };
}

/** What makes two runs comparable (report.py, variant_entry): the CNF suite that ran, beside the clean server commit. */
const CNF_IDENTITY = ['repository', 'commit', 'profile'];
const DIRTY_SUFFIX = '-dirty';

/**
 * A variant run, checked against the primary run as the runner builds it: its label the one derived from its storage
 * and AQL setting, both server builds clean and the same commit,
 * the same CNF repository, commit and profile, and `differingTests` a list of genuine, unique deltas whose `primary`
 * side is the primary run's outcome (null when the test did not run there) and whose `variant` outcome obeys the same
 * ownership rule as a primary test (only an approved exception classifies a test). The variant has no per-test list, so its
 * summary must equal the primary run's outcomes with every delta applied.
 */
function readVariant(value, index, primary) {
  const where = `variants[${index}]`;
  requireObject(value, where);
  const label = requireString(value.label, `${where}.label`);
  const server = readServer(value.server, `${where}.server`);
  // report.py (variant_entry) derives the label from these two settings; any other label misnames the run.
  const derivedLabel = `${server.storage}, AQL ${server.aqlEnabled ? 'on' : 'off'}`;
  if (label !== derivedLabel) {
    fail(`${where}.label must be "<server.storage>, AQL on" or "<server.storage>, AQL off" as the runner derives it from server.storage and server.aqlEnabled`);
  }
  const cnf = readCnf(value.cnf, `${where}.cnf`);
  if ([primary.server.commit, server.commit].some((commit) => commit.endsWith(DIRTY_SUFFIX))) {
    fail(`${where}: variant comparison requires clean server builds, but server.commit or ${where}.server.commit ends in ${show(DIRTY_SUFFIX)}`);
  }
  if (server.commit !== primary.server.commit) {
    fail(`${where}.server.commit does not match the primary run's server.commit`);
  }
  for (const key of CNF_IDENTITY) {
    if (cnf[key] !== primary.cnf[key]) {
      fail(`${where}.cnf.${key} does not match the primary run's cnf.${key}`);
    }
  }
  const identicalOutcomes = requireBoolean(value.identicalOutcomes, `${where}.identicalOutcomes`);
  const differingTests = requireArray(value.differingTests, `${where}.differingTests`).map((test, i) => {
    const at = `${where}.differingTests[${i}]`;
    requireObject(test, at);
    const side = (key) => (test[key] === null ? null : readOutcome(test[key], `${at}.${key}`));
    return { id: requireString(test.id, `${at}.id`), primary: side('primary'), variant: side('variant') };
  });
  if (identicalOutcomes !== (differingTests.length === 0)) {
    fail(`${where}.identicalOutcomes is ${identicalOutcomes} but differingTests lists ${differingTests.length} test(s)`);
  }
  requireUnique(differingTests.map((test, i) => [test.id, `${where}.differingTests[${i}].id`]), 'differing test id');
  const outcomes = new Map(primary.outcomes);
  differingTests.forEach((test, i) => {
    const at = `${where}.differingTests[${i}]`;
    if (!CONFIGURED_SUITE_IDS.includes(suiteOf(test.id))) {
      fail(`${at}.id is of a suite that is not configured`);
    }
    if (test.primary === test.variant) {
      fail(`${at} has the same outcome ${show(test.primary)} in both runs`);
    }
    const primaryOutcome = primary.outcomes.get(test.id) ?? null;
    if (test.primary !== primaryOutcome) {
      fail(`${at}.primary is ${show(test.primary)} but the primary run's outcome is ${show(primaryOutcome)}`);
    }
    if (test.variant !== null) {
      // The runner applies the same exception list to both runs: only an approved exception classifies a test. The
      // report records staleTests for the primary run only, so a listed test may also pass here (stale in this run).
      const owner = classifierOf(primary.owners, test.id);
      const allowed = owner === null ? ['pass', 'fail'] : ['pass', 'named-exception', 'skip'];
      if (!allowed.includes(test.variant)) {
        fail(`${at}.variant is ${show(test.variant)}, but ${owner === null ? 'no approved named exception lists the test' : 'an approved named exception lists the test'}, so it must be one of ${allowed.map(show).join(', ')}`);
      }
    }
    if (test.variant === null) outcomes.delete(test.id);
    else outcomes.set(test.id, test.variant);
  });
  const summary = readSummary(value.summary, `${where}.summary`);
  requireSameSummary(summary, countOutcomes([...outcomes.values()]), `${where}.summary`, 'primary outcomes with differingTests applied');
  return {
    label,
    differences: configurationDifferences(primary.configuration, configurationRows(cnf, server)),
    summary,
    runnerChecks: readRunnerChecks(value.runnerChecks, `${where}.runnerChecks`),
    identicalOutcomes,
    differingTests,
  };
}

/** What a reader must not miss: failed tests and failed runner checks. They are shown, not thrown. */
const runProblems = ({ summary, runnerChecks }, prefix = '') => [
  ...(summary.failed > 0 ? [`${prefix}${summary.failed} test${summary.failed === 1 ? '' : 's'} failed without a named exception`] : []),
  ...runnerChecks.filter((check) => check.status === 'FAIL').map((check) => `${prefix}runner check ${check.id} failed`),
];

/**
 * A pending (proposed) named exception fails the run like a failed test: runner.py (execute) exits 1 when report.py
 * (has_pending_exceptions) finds one, until it is approved or removed.
 */
const pendingProblems = (namedExceptions) => namedExceptions.filter((e) => e.pending).map((e) => `named exception ${e.id} is pending approval`);

/**
 * Validates a parsed conformance report and returns what the page renders.
 * @param {unknown} report the parsed `docs/conformance-report.json`
 * @returns the run configuration as rows, the totals and per-suite summaries, the runner checks (in a fixed order),
 *   the named exceptions grouped by category, the runner adaptations, the variants with their configuration
 *   differences from the primary run, and `problems`: failed tests or runner checks, and pending named exceptions (each
 *   fails the run, as runner.py exits 1), the page must make prominent
 * @throws {Error} naming the field, on an unsupported `schemaVersion`, a missing or mistyped field, an unknown outcome
 *   or Robot status, an outcome report.py cannot derive from the test's robotStatus (see OUTCOMES_BY_ROBOT_STATUS),
 *   category, approval, runner check or status, runner adaptations other than exactly one RA-1, RA-2 and RA-3 and at
 *   most one RA-4, no suites or a suite with no tests, a summary that does not add up or does not match the tests, a
 *   duplicate suite, test or named exception id, a suite (or a variant's differing test) of a suite that is not
 *   configured, a test id outside its suite, or named exceptions that disagree with
 *   the tests' outcomes and exceptionIds under the runner's rules (see checkNamedExceptions), or a variant that is not
 *   comparable with the primary run or whose outcomes do not follow from it (see readVariant)
 */
export function summarizeReport(report) {
  requireObject(report, 'report');
  if (report.schemaVersion !== SUPPORTED_SCHEMA_VERSION) {
    fail(`unsupported schemaVersion (this site supports ${show(SUPPORTED_SCHEMA_VERSION)})`);
  }
  const generatedAt = requireIsoDateTime(report.generatedAt, 'generatedAt');
  const cnf = readCnf(report.cnf, 'cnf');
  const server = readServer(report.server, 'server');
  const runner = requireObject(report.runner, 'runner');
  const python = requireString(runner.python, 'runner.python');
  const robotFramework = requireString(runner.robotFramework, 'runner.robotFramework');
  const adaptations = readAdaptations(runner.adaptations, 'runner.adaptations');

  const namedExceptions = requireArray(report.namedExceptions, 'namedExceptions').map(readNamedException);
  requireUnique(namedExceptions.map((e, i) => [e.id, `namedExceptions[${i}].id`]), 'named exception id');

  const suites = requireArray(report.suites, 'suites').map(readSuite);
  // runner.py runs at least one suite, and each suite at least one test (readSuite), so a report never totals 0 tests.
  if (suites.length === 0) {
    fail('suites must not be empty: the runner runs at least one suite');
  }
  requireUnique(suites.map((s, i) => [s.id, `suites[${i}].id`]), 'suite id');
  requireUnique(suites.flatMap((s, si) => s.tests.map((t, ti) => [t.id, `suites[${si}].tests[${ti}].id`])), 'test id');
  const summary = readSummary(report.summary, 'summary');
  requireSameSummary(summary, addSummaries(suites.map((s) => s.summary)), 'summary', 'sum over suites');
  const owners = listOwners(namedExceptions);
  checkNamedExceptions(namedExceptions, owners, suites);
  const runnerChecks = readRunnerChecks(report.runnerChecks, 'runnerChecks');

  const configuration = configurationRows(cnf, server);
  const primary = { cnf, server, configuration, owners, outcomes: new Map(suites.flatMap((s) => s.tests.map((t) => [t.id, t.outcome]))) };
  const variants = optional(report.variants, requireArray, 'variants')?.map((v, i) => readVariant(v, i, primary)) ?? [];

  return {
    generatedAt,
    configuration,
    python,
    robotFramework,
    summary,
    suites: suites.map(({ id, title, summary: s }) => ({ id, title, summary: s })),
    runnerChecks,
    exceptionGroups: CATEGORIES.map((category) => ({ category, exceptions: namedExceptions.filter((e) => e.category === category) })).filter(
      (group) => group.exceptions.length > 0,
    ),
    adaptations,
    variants,
    problems: [
      ...runProblems({ summary, runnerChecks }),
      ...pendingProblems(namedExceptions),
      ...variants.flatMap((v) => runProblems(v, `variant "${v.label}": `)),
    ],
  };
}

/**
 * Parses and summarizes the report text.
 * @param {string} text the contents of the report file
 * @param {string} source the report's path, for messages
 * @throws {Error} naming `source` if the text is not valid JSON, or as summarizeReport
 */
export function parseConformanceReport(text, source) {
  let report;
  try {
    report = JSON.parse(text);
  } catch {
    throw new Error(`Invalid conformance report: ${source} is not valid JSON`);
  }
  return summarizeReport(report);
}
