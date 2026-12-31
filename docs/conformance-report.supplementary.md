# M1 supplementary conformance evidence

The official [CORE](conformance-report.md) and [STANDARD](conformance-report.standard.md) reports use the pinned CNF inputs unchanged. All four Robot stages below ran from a clean server revision `c2d533b597505aec39dca14e2815d1732f7ef639307ad59a05fd246d0b00a6bc` against SQL Server 2022 (`16.0.4335.5`). Both tenant checks passed on every stage. Supplementary results are diagnostic and do not change either official count.

| Run | Stage | Pass | Named exception | Skip | Unexplained | Total |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Official CORE | `1231T104146` | 153 | 109 | 3 | 0 | 265 |
| Official STANDARD | `1231T104256` | 67 | 94 | 1 | 0 | 162 |
| Corrected CORE, `I_EHR_COMPOSITION` | `1231T104347` | 66 | 29 | 0 | 0 | 95 |
| Corrected STANDARD, `I_QUERY_SERVICE` | `1231T104548` | 65 | 43 | 1 | 0 | 109 |

See [Supplementary corrected-input runs](../test/conformance/README.md#supplementary-corrected-input-runs) for the input corrections, configs, exception registries, and replay commands. Corrected CORE passed `C.6__A`, test 6 (malformed versioned composition identifier). Corrected STANDARD ran the loaded and smoke query suites after replacing the invalid date seed values. The named exceptions still cover upstream failure assertions; for example, B-104 and B-105 put `LIMIT` before `ORDER BY` and correctly receive HTTP 400. B-106 is not executed by the pinned suite.

Corrected CORE used `TemplateUpload:Reupload=ReplaceUnreferenced` instead of the shipped `Reject` default so the duplicate-template preconditions behind NE-013 could complete and the composition assertions could run.

Every official CORE and STANDARD test has the same outcome and exception as in the previous published reports. An official CORE run on InMemory storage at the same revision gave the same result for every test.

An earlier diagnostic on the corrected STANDARD seed, not repeated at this revision, substituted two actual EHR IDs into C-100, C-102, and C-200. For each EHR the resulting 15, 15, and 10 `ENTRY` rows, respectively, exactly matched the canonical composition subtrees at any depth. C-102 was also in name order. The published CNF fixtures retain the unresolved ID placeholder; the diagnostic is not counted as a CNF pass.

The live Compose E2E suite passed all 60 tests with no skips at the same revision ([workflow run](https://github.com/brendankowitz/ignixa-openehr/actions/runs/52946673475)). No template authority loss was logged in the four Robot stages.
