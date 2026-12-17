# openEHR ITS-XML schemas (RM 1.1.0, BASE 1.2.0)

The openEHR XML Schemas (ITS-XML) for the Reference Model 1.1.0 and the BASE 1.2.0 types they include, vendored so the `Ignixa.OpenEhr.Serialization` tests can validate the canonical XML writer's output (ADR 2613, contract C-XML@1). They are read only by tests; the library never loads them at run time.

| | |
|---|---|
| Upstream repository | https://github.com/openEHR/specifications-ITS-XML |
| Pinned commit | `2ecff13aa3b62fd9f47758d47b6293ddf45ea65a` (upstream `master` on 2026-11-06). This is later than the `Release-2.0.0` tag (`a29b7c33de51fca465c81b433c4c5b61d1af8bbe`, 2021). The RM 1.1.0 schemas are the same, except that this commit rewrites the `archetypeNodeId` pattern in `BaseTypes.xsd` for XSD 1.0 regular expressions, which the .NET validator implements, and makes a small fix in `DataTypes.xsd`. |
| Upstream paths | `LICENSE`; `components/RM/Release-1.1.0/*.xsd`, `README.adoc` and `documents/*`; `components/BASE/Release-1.2.0/*` |
| Local layout | the upstream layout, unchanged. `components/RM/Release-1.1.0/DataTypes.xsd` includes `../../BASE/Release-1.2.0/BaseTypes.xsd`, so the relative paths matter. |
| Namespace | `http://schemas.openehr.org/v2`, which upstream says replaced `http://schemas.openehr.org/v1` to signal the breaking changes of the Release-2.0.0 schemas. The schemas are in TRIAL state upstream. |
| License | Apache-2.0. `LICENSE` is a verbatim copy of the upstream root `LICENSE`, the Apache License 2.0 text. Upstream has no `NOTICE` file. |
| Embedded notices | none. The vendored files were searched for `copyright`, `(c)`, `licence`/`license`, `creative commons` and `cc-by`/`cc by`; the only hits are the `copyright` and `licence` element names of `RESOURCE_DESCRIPTION` in `Resource.xsd`. |
| Modifications | none |
| Files | 16 upstream files + `SOURCE.md` + `.gitattributes` |

## Verification

Each file was downloaded from `raw.githubusercontent.com` at the pinned commit. Its git blob id (SHA-1 of `blob <size>\0<bytes>`) and size were then checked against the upstream tree listing at that commit. All 16 match. This repository uses SHA-256 object ids, so `git hash-object` here will not reproduce the SHA-1 ids below; recompute SHA-1 over `blob <size>\0<bytes>` instead. `.gitattributes` sets `-text`, so Git stores the bytes unchanged on every platform, and `-whitespace` for the upstream files, so their verbatim trailing whitespace (in `Demographic.xsd`, `Ehr.xsd` and the RM `README.adoc`) is not reported by `git diff --check`; `SOURCE.md` and `.gitattributes` themselves keep the default whitespace checks and use LF line endings. The repository root `.gitignore` was checked with `git check-ignore --no-index -v` over every file here, and it ignores none of them.

## Files

| File | Upstream blob (SHA-1) | Size |
|---|---|---|
| `LICENSE` | `8dada3edaf50dbc082c9a125058f25def75e625a` | 11357 |
| `components/BASE/Release-1.2.0/BaseTypes.xsd` | `e0e10dcf3d83d8f3eb7adfdb99116c72d9d0ac50` | 8782 |
| `components/BASE/Release-1.2.0/README.adoc` | `6493254f951f9b74057e1ead6844730a955b578d` | 215 |
| `components/BASE/Release-1.2.0/Resource.xsd` | `ca5da85530b103afd80960384b75bfa3ff7c5b9d` | 4536 |
| `components/RM/Release-1.1.0/Common.xsd` | `9f22938a0f31e46d8ef4771eb1866d4db8a2bfce` | 8501 |
| `components/RM/Release-1.1.0/DataStructures.xsd` | `b36107c162f1980435a02d64f202a5a5c79b5bd5` | 3988 |
| `components/RM/Release-1.1.0/DataTypes.xsd` | `4ea87ae7230094f5d58aada8ee157a34b5e99481` | 11291 |
| `components/RM/Release-1.1.0/Demographic.xsd` | `7fbfb1a35519a2a68630bc83ec3808971e5784a3` | 4038 |
| `components/RM/Release-1.1.0/Ehr.xsd` | `c51ad339fb5baf03aab1af507ebbc301b3942de8` | 7786 |
| `components/RM/Release-1.1.0/EhrExtract.xsd` | `11bd3d16ba44593583c89e48cb865077ad4d64de` | 10489 |
| `components/RM/Release-1.1.0/README.adoc` | `58637fb26623ae606536715a41248f1657a9e91c` | 3489 |
| `components/RM/Release-1.1.0/documents/Composition.xsd` | `0ef6cd64175846b8b7ff04a379312dfffc011c22` | 407 |
| `components/RM/Release-1.1.0/documents/Extract.xsd` | `482829368b9d8b70f6d39357665d4bd8cd85c634` | 532 |
| `components/RM/Release-1.1.0/documents/README.adoc` | `df27a40f5e2ecb20bc4c970fcc8d92f33a1623a0` | 374 |
| `components/RM/Release-1.1.0/documents/Structure.xsd` | `ac8b7bd279e532ac07652b28be85b610a11eb60a` | 410 |
| `components/RM/Release-1.1.0/documents/Version.xsd` | `064c72de5d61f082762b707b2a54ff0b814fa7c7` | 395 |
