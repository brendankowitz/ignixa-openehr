# Conformance report input

The [Conformance](../../content/docs/conformance.mdx) page renders a report produced by the openEHR conformance runner. This folder holds only this README and a `.gitkeep`. CI drops the report in as `report.json` at build time. `report.json` is gitignored.

Without `report.json` the page shows a "Not yet published" note. With a malformed or unsupported report the build fails (see `summarizeReport` in `src/lib/conformance.mjs`), so wrong numbers are never published.

## Schema (version 1, stub)

This is a stub. The conformance runner (task 26) defines the real format; update `src/lib/conformance.mjs` and this file together when it does.

```json
{
  "schemaVersion": 1,
  "generatedAt": "2026-12-09T00:00:00Z",
  "server": { "name": "Ignixa openEHR", "version": "0.1.0", "commit": "abc1234" },
  "suite": { "name": "openEHR CNF", "commit": "def5678" },
  "profiles": [
    {
      "name": "CORE",
      "suites": [
        {
          "name": "COMPOSITION",
          "passed": 0,
          "failed": 0,
          "skipped": 0,
          "exceptions": [{ "test": "Test name", "reason": "Why it is a documented exception" }]
        }
      ]
    }
  ]
}
```

- `schemaVersion` must be `1`; any other value is an error.
- Every name and provenance field is a non-empty string; `passed`, `failed` and `skipped` are non-negative integers.
- `exceptions` is required on each suite (use `[]`); each entry needs `test` and `reason`.
