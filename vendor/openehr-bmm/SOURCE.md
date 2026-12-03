# openEHR BMM (Basic Meta-Model) schemas

Machine-readable definitions of the openEHR Reference Model, read by `codegen/Ignixa.OpenEhr.Rm.Generator` to produce
`src/Core/Ignixa.OpenEhr.Rm/Generated/`.

- Upstream repository: https://github.com/openEHR/specifications-ITS-BMM
- Pinned commit: `1c67840603911a4e8a3e5ec74cd1593b76ce0e3d` (2026-10-12)
- License: Apache-2.0 (see `LICENSE`, copied from the upstream repository root; upstream has no `NOTICE` file)

| File | Upstream path | License | Modifications |
|---|---|---|---|
| `openehr_rm_1.1.0.bmm.json` | `components/RM/json/openehr_rm_1.1.0.bmm.json` | Apache-2.0 | none |
| `openehr_base_1.2.0.bmm.json` | `components/BASE/json/openehr_base_1.2.0.bmm.json` | Apache-2.0 | none |
| `LICENSE` | `LICENSE` | Apache-2.0 | none |

## Why BASE 1.2.0

The RM 1.1.0 schema (`schema_revision` 1.1.0.2) declares `"includes": {"openehr_base_1.2.0": ...}`, so BASE 1.2.0 is
the schema the RM is defined against at this commit. The generator follows the declared include rather than pairing the
RM with `openehr_base_1.1.0.bmm.json`, which the RM schema does not reference.

`.gitattributes` in this folder disables line-ending normalization so the vendored bytes stay identical to upstream.
