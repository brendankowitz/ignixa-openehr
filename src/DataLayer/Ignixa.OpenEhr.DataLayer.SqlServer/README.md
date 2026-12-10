# SQL Server data layer

## AQL execution

`SqlServerAqlExecutor` implements the Domain `IAqlExecutor` port. It queries only the given tenant's queryable EHRs and latest live compositions. Named containment binds node occurrences; anonymous containment and `OR` qualify the parent without adding rows. Variables declared inside an `OR` cannot be used outside it.

Repeated steps shared by projected paths bind the same occurrence. Missing optional values are returned as `null`. The executor reports unsupported shapes rather than guessing how to pair independent repeated paths or compare incompatible scalar types.

`SqlServerAqlOptions` controls the result row cap (1,000 by default), result byte cap (8 MiB by default), and command timeout (30 seconds by default). REST paging slices the AQL `LIMIT`/`OFFSET` window. Exceeding a cap returns `NotSupported` rather than silently truncating the result. Cancellation and SQL failures propagate to the caller.

## Migration notes

- **Padded template IDs (F75).** The OPT parser rejects a `template_id` with leading or trailing whitespace. An OPT persisted by an earlier parser with a padded ID will fail to reload from SQL after a cache miss or restart. If a populated store predates this parser change, re-upload affected templates with trimmed IDs. The SQL store does not rewrite persisted OPT XML or rename existing template keys.
- **Node index format changes.** An index-only migration does not rebuild node rows. A migration that changes how rows are derived must rebuild them from the canonical JSON of every data-bearing composition version, including historical versions, using the same derivation as new writes. EHR status versions and tombstones do not have node rows. Quiesce store writers during such a migration: the schema deployment lock coordinates deployers, not store writers. Advance the migration ledger only after the rebuild succeeds. Migration `0003` is index-only: it adds `IX_Node_Parent` on `dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, ParentOrdinal)` for the AQL compiler's parent-to-child step and leaves every existing node row, and migrations `0001` and `0002`, unchanged. The other columns the compiler compares are `max` types, which cannot be index keys, so no further index is possible without a column or format change.

## Write-side node safety

The node index is derived from each composition version's canonical JSON at write time.

- **Node ids are validated.** A nonempty `archetype_node_id` must be one valid node id of the path grammar (for example `at0001`, `id5`, or `openEHR-EHR-OBSERVATION.test.v1`); a value that is not, such as one containing `]`, `/` or a predicate, is rejected rather than rewritten, because it would otherwise be stored in a path that reads as a different path. A missing `archetype_node_id` is stored as the empty no-ID value. The write fails with `InvalidOperationException`, and the commit transaction rolls back, so no version, node or other row of that commit is kept.
- **Encoded size is bounded.** Each node row stores its own JSON fragment, so deeply nested data is encoded once per level. The node index rejects input larger than 32 MiB, and any encoded rows that would pass 32 MiB in total, with `InvalidOperationException` before any row is sent to SQL Server. The limit is fixed, not configurable. Cancellation is observed while the rows are built, also before any SQL runs.
