# M1 supplementary conformance evidence

The official [CORE](conformance-report.md) and [STANDARD](conformance-report.standard.md) reports use the pinned CNF inputs unchanged. All four Robot stages below ran from a clean server revision `4063862c5c48649ed5e2515e1d0c2095774425be1ced13bafe918110f7e284e2` against SQL Server 2022 (`16.0.4335.5`). Both tenant checks passed on every stage. Supplementary results are diagnostic and do not change either official count.

| Run | Stage | Pass | Named exception | Skip | Unexplained | Total |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Official CORE | `1227T232713` | 153 | 109 | 3 | 0 | 265 |
| Official STANDARD | `1227T233059` | 67 | 94 | 1 | 0 | 162 |
| Corrected CORE, `I_EHR_COMPOSITION` | `1227T233251` | 66 | 29 | 0 | 0 | 95 |
| Corrected STANDARD, `I_QUERY_SERVICE` | `1227T233541` | 65 | 43 | 1 | 0 | 109 |

See [Supplementary corrected-input runs](../test/conformance/README.md#supplementary-corrected-input-runs) for the input corrections, configs, exception registries, and replay commands. Corrected CORE passed `C.6__A`, test 6 (malformed versioned composition identifier). Corrected STANDARD ran the loaded and smoke query suites after replacing the invalid date seed values. The named exceptions still cover upstream failure assertions; for example, B-104 and B-105 put `LIMIT` before `ORDER BY` and correctly receive HTTP 400. B-106 is not executed by the pinned suite.

Corrected CORE used `TemplateUpload:Reupload=ReplaceUnreferenced` instead of the shipped `Reject` default so the duplicate-template preconditions behind NE-013 could complete and the composition assertions could run.

An earlier diagnostic on the corrected STANDARD seed substituted two actual EHR IDs into C-100, C-102, and C-200. For each EHR the resulting 15, 15, and 10 `ENTRY` rows, respectively, exactly matched the canonical composition subtrees at any depth. C-102 was also in name order. The published CNF fixtures retain the unresolved ID placeholder; the diagnostic is not counted as a CNF pass.

The live Compose E2E suite passed all 60 tests with no skips. Both openEHR services used the Linux image built from the same clean revision (`sha256:3055bdafecca950e64a9580a5cdb6c5043693a04b13e1d19c74ca535aaabc57f`). No template authority loss was logged in the four Robot stages or either Compose service. `down -v` left no containers, network, or volume for the E2E Compose project.
