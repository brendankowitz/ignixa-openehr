# SQL Server data layer

## Migration notes

- **Padded template IDs (F75).** The OPT parser rejects a `template_id` with leading or trailing whitespace. An OPT persisted by an earlier parser with a padded ID will fail to reload from SQL after a cache miss or restart. If a populated store predates this parser change, re-upload affected templates with trimmed IDs. The SQL store does not rewrite persisted OPT XML or rename existing template keys.
- **Node index format changes.** An index-only migration does not rebuild node rows. A migration that changes how rows are derived must rebuild them from the canonical JSON of every data-bearing composition version, including historical versions, using the same derivation as new writes. EHR status versions and tombstones do not have node rows. Quiesce store writers during such a migration: the schema deployment lock coordinates deployers, not store writers. Advance the migration ledger only after the rebuild succeeds.
