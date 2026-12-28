# M1 supplementary conformance evidence

The official [CORE](conformance-report.md) and [STANDARD](conformance-report.standard.md) reports use the pinned CNF inputs unchanged. All four Robot stages below ran from a clean server revision `3a0412d34ea139bbf17c9472990f213d622085a1d36486790e9d8e5e1c48bbc8` against SQL Server 2022 (`16.0.4335.5`). Both tenant checks passed on every stage. Supplementary results are diagnostic and do not change either official count.

| Run | Stage | Pass | Named exception | Skip | Unexplained | Total |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Official CORE | `1228T174203` | 153 | 109 | 3 | 0 | 265 |
| Official STANDARD | `1228T174507` | 67 | 94 | 1 | 0 | 162 |
| Corrected CORE, `I_EHR_COMPOSITION` | `1228T174936` | 66 | 29 | 0 | 0 | 95 |
| Corrected STANDARD, `I_QUERY_SERVICE` | `1228T181510` | 65 | 43 | 1 | 0 | 109 |

See [Supplementary corrected-input runs](../test/conformance/README.md#supplementary-corrected-input-runs) for the input corrections, configs, exception registries, and replay commands. Corrected CORE passed `C.6__A`, test 6 (malformed versioned composition identifier). Corrected STANDARD ran the loaded and smoke query suites after replacing the invalid date seed values. The named exceptions still cover upstream failure assertions; for example, B-104 and B-105 put `LIMIT` before `ORDER BY` and correctly receive HTTP 400. B-106 is not executed by the pinned suite.

Corrected CORE used `TemplateUpload:Reupload=ReplaceUnreferenced` instead of the shipped `Reject` default so the duplicate-template preconditions behind NE-013 could complete and the composition assertions could run.

The first corrected STANDARD stage (`1228T175455`) received HTTP 400 for B-104 but could not prove the named exception: Robot truncated the response log before the syntax error position. The rerun used runner revision `948adb3d7bc9e9048f44f70ea5bd37f4299fbff7b2d0dbd4f104a5eb53bfe8ad` with a higher assigned-value log limit, the same server revision, and the unchanged exception signature. All four reportable stages matched the previous outcomes and failure signatures test by test, excluding generated identifiers in raw logs.

An earlier diagnostic on the corrected STANDARD seed substituted two actual EHR IDs into C-100, C-102, and C-200. For each EHR the resulting 15, 15, and 10 `ENTRY` rows, respectively, exactly matched the canonical composition subtrees at any depth. C-102 was also in name order. The published CNF fixtures retain the unresolved ID placeholder; the diagnostic is not counted as a CNF pass.

The live Compose E2E suite passed all 60 tests with no skips. Both openEHR services used the Linux image built from the same clean server revision (`sha256:961770e011246028135cbd944607a76fb1227341a9f342c89f91e25211de92c0`). No template authority loss was logged in the four Robot stages or either Compose service. `down -v` left no containers, network, or volume for the E2E Compose project.
