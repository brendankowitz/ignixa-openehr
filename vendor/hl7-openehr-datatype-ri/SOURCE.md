# Vendored source: HL7 openEHR-FHIR data type mapping reference implementation fixtures

- Upstream repository: https://github.com/openehr-fhir/data-type-mapping-ri
- Pinned commit: `048cb618445eeaf1a4956554389fa5e578920cf3` (2026-10-08, "initial commit")
- Upstream path: `reference/fixtures/` (vendored here as `fixtures/`, same relative layout)
- Licence: CC0-1.0 (see `LICENSE`, verbatim from upstream; upstream has no `NOTICE` at this commit)
- Mapping authority: the data type mapping IG, https://github.com/openehr-fhir/data-type-mapping-ig, at commit
  `f2e891a38982466b2142f223017418a7223636a2` (2026-11-17). The RI fixtures were written against IG commit
  `361566d`, which is an ancestor of `f2e891a`; where the two disagree, the IG at `f2e891a` wins (see below).

## Integrity

All 174 fixture files and `LICENSE` are byte-for-byte the upstream blobs: no content, line ending or encoding
change. Each file's Git blob id was recomputed from the bytes on disk with a SHA-1 repository
(`git hash-object --no-filters`) and matched the blob id of the upstream path at the pinned commit (table
below). This repository uses SHA-256 object ids, so compare with a SHA-1 clone of upstream, not with this
repository's `git hash-object`.

`.gitattributes` in this folder is local, not upstream. Upstream declares `* text=auto`; the local `* -text`
stops Git normalising line endings on checkout or commit so the bytes stay identical to upstream (they are
all LF already). It applies only inside `vendor/hl7-openehr-datatype-ri/`.

Counts (measured, 174 fixture files, 32,147 bytes): 25 mapping folders, 71 fixture stems each with a
`.fhir.json` and an `.openehr.json` file (142 files), and 32 `.pairing.json` sidecars. A sidecar holds
only `directions` (the directions the RI claims reproduce the partner file), `reason` and sometimes
`covered_by`; it states no fidelity and no issue paths. They are not 87 pairs.

## How the fixtures are used

`test/Ignixa.OpenEhr.Fhir.DataTypes.Tests/RiFixtures/` runs every stem in both directions (openEHR to FHIR
and FHIR to openEHR): 142 data-driven cases, one inventory fact, four meta-tests of the comparison itself,
and one typed-construction test (see the reader rejections below). Nothing is skipped; every exception below
is an explicit assertion. Each in-scope case asserts:

- **Fidelity.** The RI's fidelity for that direction (`RiCatalog.RiFidelity`, read from the RI converters at
  `048cb61`, since the sidecars do not state it), or the IG's where a supersession overrides it (below).
- **Issue shape, not issue paths.** Lossless: no issues. Lossy: at least one issue, all warnings. Unmapped:
  no value and at least one fatal. Exact issue paths are asserted only where a supersession names the paths
  the IG requires, and where a declared value difference names the issue its drop must report
  (`TERM_MAPPING.match`, `DV_CODED_TEXT.defining_code[with-mappings]` and
  `Quantity.extension[quantity-accuracy][percent-unit]`). The RI's own issue paths are otherwise not compared.
- **The whole value.** The produced JSON is compared with the whole partner file, or with the supersession's
  IG value. Comparison is JSON-semantic: numbers compare by decimal value and member order is ignored.
  Nothing is masked. A missing member, an added member and a changed value are all differences, and a
  difference is accepted only when `RiCatalog.ExpectedDifferences` declares it for that exact case: its path,
  kind, fixture value and produced value, together with its basis. A declaration that does not occur fails, as
  does one whose named issue is not reported. The meta-tests show that each of these fails: an unexpected
  member, an altered value in a lossless case, a wrong value in an unclaimed direction, and a stale
  declaration.
- **Unclaimed directions.** When a sidecar's `directions` omits a direction, the RI does not claim that the
  pair reproduces, but the direction is compared exactly like a claimed one: "differs from the partner" is
  never enough. 27 unclaimed directions yield a value (`RiCatalog.UnclaimedValueDirections`; the rest are
  Unmapped or reader rejections), and each declares its exact differences from the partner, derived from the
  IG row and the sidecar's own account of the reading, not from captured output. For example, 18 `mo` must
  read back as `P18M` (the sidecar's words), so `P18D` fails. The inventory fact fails if the count drifts or
  any such direction has no declaration.
- **One admitted equivalence.** From FHIR to openEHR, the writer states `"_type":"TERMINOLOGY_ID"` where the
  fixtures leave it implied; TERMINOLOGY_ID has no subtypes. Only that exact addition is accepted; a missing
  or different `_type` is a difference.
- **Out of scope.** For these the converter returns Unmapped, and the tests assert exactly that, so the
  mapping is not silently claimed: `dv-state-to-codeable-concept`, `integer64-to-integer64`,
  `link-to-reference`, `real-to-decimal` (8 stems, 16 cases). Reasons are recorded in `RiCatalog.OutOfScope`.

### Declared value differences

Most of the RI pairs were written for one direction, so a partner file can hold members that the other
direction's source has no field to produce. For those the RI's own output omits the member too, and its pair
gate drops the path mapping-wide. Here each such member is declared for its one case only, citing the IG
`f2e891a` row that leaves it unproduced and the RI drop (`RiCatalog.PartnerOnly`).

| Case | Difference | Basis |
| --- | --- | --- |
| `code-phrase-to-coding/02-versioned-system` openEHR to FHIR | `version` missing | row `fhir-coding-version`; RI drop `Coding.version` |
| `dv-date-time-to-date-time/02-with-accuracy` FHIR to openEHR | `accuracy` missing | row `dv-temporal-accuracy`; RI drop `DV_DATE_TIME.accuracy` |
| `dv-identifier-to-identifier/01-medical-record-number` openEHR to FHIR | `use`, `period` missing | rows `fhir-identifier-use`, `fhir-identifier-period`; RI drops of the same names |
| `dv-multimedia-to-attachment/02-gaps` FHIR to openEHR | `compression_algorithm`, `charset`, `thumbnail` missing | rows `dv-multimedia-compression-algorithm`, `-charset`, `-thumbnail` (the FHIR file has no charset parameter or thumbnail extension); RI drops of the same names |
| `dv-multimedia-to-attachment/04-media-details` openEHR to FHIR | `creation`, `height`, `width`, `frames`, `duration`, `pages` missing | FHIR-only rows `fhir-attachment-*`; RI drops `Attachment.*` |
| `dv-quantity-to-simple-quantity/02-modelling-error` FHIR to openEHR | `magnitude_status` missing | row `dv-quantity-simple-magnitude-status`; RI drop `DV_QUANTITY.magnitude_status` |
| `dv-text-to-string/06-rendering-xhtml` openEHR to FHIR | `extension` (rendering-xhtml) missing | row `dv-text-formatting-xhtml` ("nothing produces one"); RI drop `string.extension[rendering-xhtml]` |
| `term-mapping-to-coding/02-with-purpose` FHIR to openEHR | `purpose` missing | row `term-mapping-purpose`; RI drop `TERM_MAPPING.purpose` |
| `term-mapping-to-coding/01`, `02`, `03` FHIR to openEHR | `match` changed `=` to `?`, issue `TERM_MAPPING.match` required | row `term-mapping-match` (unmapped/lossy); the RI writes `?` too |

In two cases the output also differs from the RI's own output, on the IG's or the RM's authority:

- `dv-interval-to-range/02-upper-unbounded` FHIR to openEHR adds `lower_included: true` and
  `upper_included: false`. Row `dv-interval-lower-included` sets an incoming bound to the FHIR default,
  inclusive. For the unbounded upper side, the RM invariant `Upper_included_valid` leaves `false` as the only
  value. The RI writes neither flag.
- `dv-multimedia-to-attachment/02-gaps` FHIR to openEHR writes `integrity_check_algorithm` `SHA-1` where the
  file states `SHA-256`. Row `dv-multimedia-integrity-check-algorithm` (lossless/lossless) carries SHA-1 in
  `Attachment.hash`, which FHIR defines as SHA-1. The file's 20-byte digest is SHA-1 sized, and the RI's
  output states no algorithm.

### Where IG `f2e891a` supersedes the RI's expected output

For these 10 cases the tests assert the IG-defined fidelity, together with the issue paths the IG requires
and the IG-defined value wherever the supersession states one (`RiCatalog.IgSupersessions`, each citing its
IG row). A supersession that changes only the fidelity still compares the partner file in each direction the
sidecar claims.

| Case | RI expectation | IG `f2e891a` decision |
| --- | --- | --- |
| `dv-duration-to-duration/01-six-months` FHIR to openEHR | Lossy, cites the removed `dv-duration-units` row | Lossless (row `dv-duration-value-designator`) |
| `dv-duration-to-duration/02-multi-component` FHIR to openEHR | as above | Lossless (same row) |
| `dv-duration-to-duration/03-negative` FHIR to openEHR | as above | Lossless (same row) |
| `dv-multimedia-to-attachment/02-gaps` openEHR to FHIR | Lossy | Unmapped, issue `DV_MULTIMEDIA.compression_algorithm[not-decompressible]` (row `dv-multimedia-compression-algorithm-not-decompressible`); the fixture's data `iVBORw0KGgo=` is a PNG signature, not a gzip stream |
| `dv-quantity-to-money/01-consultation-fee` openEHR to FHIR | Lossy, warns that the ISO 4217 `units_system` is not carried | Lossless for the fixture's explicit ISO 4217 system (row `dv-quantity-money-units-system`, lossless/lossless): currency's required binding entails ISO 4217, and reading Money supplies the same constant back |
| `dv-uri-to-uri/01-web-address` FHIR to openEHR | Lossy via the `361566d` DV_EHR_URI/`Reference.reference` row | Lossless (row `dv-uri-value`); `f2e891a` retargeted the row to `uri` |
| `null-flavour-to-data-absent-reason/01-masked` both directions | Lossy via the ELEMENT.null_flavour/iso21090 row | Lossless (row `fhir-iso21090-nullflavor`, now a FHIR-only inventory row; the fixtures carry no v3 extension) |
| `null-flavour-to-data-absent-reason/02-no-information` FHIR to openEHR | as above | Lossless (same row) |
| `null-flavour-to-data-absent-reason/03-asked-unknown` openEHR to FHIR | as above | Lossless (same row) |

The fixtures do not exercise Money's other `f2e891a` rows; the unit tests in
`DataTypeConverterSimpleQuantityAndMoneyTests` do. The converter carries `units_display_name` in the
`Money.currency` rendered-value extension in both directions (row `dv-quantity.money.units_display_name`,
lossless/lossless), and a round-trip test covers this for both R4 and R5. It refuses a `units_system` other
than ISO 4217 (row `dv-quantity.money.units_system.not-iso-4217`). For `magnitude_status`, `accuracy`,
`normal_range`, `other_reference_ranges` and `normal_status`, it reports the drop at the matching
`dv-quantity.money.*` row. The not-iso-4217 row accepts only an explicit ISO 4217 `units_system`; it also
refuses an absent system because openEHR defaults that absence to UCUM.

### Fidelity choices the IG leaves open

The IG rows for `DV_INTERVAL.lower_included`/`upper_included` and for `Count.system`/`Count.code` are
unmapped in both directions and settled. Their prose could be read as nothing lost when the flag is inclusive,
or when Count states its cnt-3 constants (UCUM, `1`). The converter follows the RI instead and reports each of
them whenever present:
- An interval with a bounded side is lossy toward FHIR even when every bound is inclusive. The RM always
  carries the flag, so a stated inclusive bound cannot be told apart from a defaulted one.
- Reading a Count that states the constants is lossy.

The RI fidelity for these fixtures is therefore asserted unchanged. The choice is documented on the converter
(`DataTypeConverter.Interval.cs`, `DataTypeConverter.Count.cs`).

### Fixtures this repository's openEHR reader rejects

Two openEHR inputs are not valid against the RM this repository generates, and the tests assert that the
reader rejects them (`RiCatalog.ReaderRejections`). The opposite direction of both stems is tested normally.

- `dv-date-time-to-date-time/02-with-accuracy.openehr.json`: `accuracy` is the string `"PT5M"`, but RM
  `DV_DATE_TIME.accuracy` is a `DV_DURATION` object. The string is exactly a `DV_DURATION.value`, so a
  separate test builds that typed RM from the file's members, after asserting the file holds no others. It
  then holds the conversion to the RI's fidelity, an issue at `DV_DATE_TIME.accuracy`, and the whole FHIR
  partner value.
- `dv-interval-to-range/02-upper-unbounded.openehr.json`: `lower_included` and `upper_included` are absent,
  but the RM makes them mandatory. The RI's lossless openEHR to FHIR result here is **not verified**. It rests
  on the flags being absent, which the typed RM cannot represent: `upper_included` is forced to `false`, but
  `lower_included` would have to be invented, and this converter reports any stated flag. Building the value
  would therefore change the case rather than test it.
## Unmodified files

| Local path | Upstream path | Upstream blob (SHA-1) | Bytes | Licence | Modifications |
| --- | --- | --- | --- | --- | --- |
| `LICENSE` | `LICENSE` | `0e259d42c996742e9e3cba14c677129b2c1b6311` | 7048 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/01-snomed-concept.fhir.json` | `reference/fixtures/code-phrase-to-coding/01-snomed-concept.fhir.json` | `d9c50eb8ddd7a98b01c30e38a509eecec63aea0e` | 87 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/01-snomed-concept.openehr.json` | `reference/fixtures/code-phrase-to-coding/01-snomed-concept.openehr.json` | `742b6a01e2ed6e9ebc056b9528abb781acc109f8` | 154 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/02-versioned-system.fhir.json` | `reference/fixtures/code-phrase-to-coding/02-versioned-system.fhir.json` | `ea942314549bcbdd2a046dd42081314882d17e0e` | 125 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/02-versioned-system.openehr.json` | `reference/fixtures/code-phrase-to-coding/02-versioned-system.openehr.json` | `6208dba8484390f45e801b58d53ad7276b9ef8f4` | 171 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/03-no-system.fhir.json` | `reference/fixtures/code-phrase-to-coding/03-no-system.fhir.json` | `ae4c253735600269a7221415797c8c8b33560a87` | 60 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/03-no-system.openehr.json` | `reference/fixtures/code-phrase-to-coding/03-no-system.openehr.json` | `6933289d74df443687510e183d182b9e4d39f120` | 150 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/03-no-system.pairing.json` | `reference/fixtures/code-phrase-to-coding/03-no-system.pairing.json` | `28d95d6124188004c6e8c50c4d7adda7a9baee97` | 231 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/04-whitespace-code.fhir.json` | `reference/fixtures/code-phrase-to-coding/04-whitespace-code.fhir.json` | `2522f497d9ff46a19f9d94fce04b0a7cc171ebd4` | 131 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/04-whitespace-code.openehr.json` | `reference/fixtures/code-phrase-to-coding/04-whitespace-code.openehr.json` | `c10a2e97b35a890d831b77188c14c4e3598c2535` | 201 | CC0-1.0 | none |
| `fixtures/code-phrase-to-coding/04-whitespace-code.pairing.json` | `reference/fixtures/code-phrase-to-coding/04-whitespace-code.pairing.json` | `6ff2ac91d64275f316f422dc94f5974d7e74a6a8` | 482 | CC0-1.0 | none |
| `fixtures/dv-boolean-to-boolean/01-smoker.fhir.json` | `reference/fixtures/dv-boolean-to-boolean/01-smoker.fhir.json` | `27ba77ddaf61532f217964734769a42cdabc17dc` | 5 | CC0-1.0 | none |
| `fixtures/dv-boolean-to-boolean/01-smoker.openehr.json` | `reference/fixtures/dv-boolean-to-boolean/01-smoker.openehr.json` | `d1bc70dbcba652c19d22f81a47ae6953aca9b523` | 45 | CC0-1.0 | none |
| `fixtures/dv-boolean-to-boolean/02-false.fhir.json` | `reference/fixtures/dv-boolean-to-boolean/02-false.fhir.json` | `c508d5366f70bba37fcc09d128b6537c4adb2c79` | 6 | CC0-1.0 | none |
| `fixtures/dv-boolean-to-boolean/02-false.openehr.json` | `reference/fixtures/dv-boolean-to-boolean/02-false.openehr.json` | `b40ba5423651dc72479c3f4d13fad0c12aa05446` | 46 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/01-simple-concept.fhir.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/01-simple-concept.fhir.json` | `1fddcac0dd396f2f2590e7dfe68697991fa81deb` | 149 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/01-simple-concept.openehr.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/01-simple-concept.openehr.json` | `5b4927fe416c267f24e9754c7a3c0b18e8037ab2` | 240 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.fhir.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.fhir.json` | `1c5eec7c920cd134800c29dee9fe0099b22f00ff` | 288 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.openehr.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.openehr.json` | `5c3a85a22c3eafd84b20e40e324fba0555e7b480` | 839 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.pairing.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/02-with-term-mappings.pairing.json` | `e2657d56737e04c316b71a3f7097db7f806e70ac` | 214 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/03-user-selected.fhir.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/03-user-selected.fhir.json` | `c67b378dccf574806d59b9d8992363d9b14ad579` | 317 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/03-user-selected.openehr.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/03-user-selected.openehr.json` | `49af800bb3f19d3ff524716b1581d6679db79359` | 568 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/03-user-selected.pairing.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/03-user-selected.pairing.json` | `80e0ea815f4ac52bf374c41a51f1f29e08416624` | 437 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.fhir.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.fhir.json` | `04d6526908c19142d1ae2ea9ccc23de1a0c4257b` | 223 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.openehr.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.openehr.json` | `73a82dface4c6fa6d551cd6a7e304ac2419d74d4` | 261 | CC0-1.0 | none |
| `fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.pairing.json` | `reference/fixtures/dv-coded-text-to-codeable-concept/04-versioned-coding.pairing.json` | `889ad05594a8a5e6215f8ce84ec002911b97f6f3` | 385 | CC0-1.0 | none |
| `fixtures/dv-count-to-count/01-pregnancies.fhir.json` | `reference/fixtures/dv-count-to-count/01-pregnancies.fhir.json` | `61018b33ee6ea673a38ff9a52a068d889c8034e7` | 73 | CC0-1.0 | none |
| `fixtures/dv-count-to-count/01-pregnancies.openehr.json` | `reference/fixtures/dv-count-to-count/01-pregnancies.openehr.json` | `9da52aeff19a32100753f2741acb0350521742d1` | 44 | CC0-1.0 | none |
| `fixtures/dv-count-to-count/02-with-comparator.fhir.json` | `reference/fixtures/dv-count-to-count/02-with-comparator.fhir.json` | `0f05fb7e0ee17950df55983a964b6ac1c201111f` | 96 | CC0-1.0 | none |
| `fixtures/dv-count-to-count/02-with-comparator.openehr.json` | `reference/fixtures/dv-count-to-count/02-with-comparator.openehr.json` | `cdba59e4032721f215d9c9160118c467b5411bf0` | 73 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/01-observation-time.fhir.json` | `reference/fixtures/dv-date-time-to-date-time/01-observation-time.fhir.json` | `98cf6135863fa2091913e04966cdd81e3efc8fc3` | 23 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/01-observation-time.openehr.json` | `reference/fixtures/dv-date-time-to-date-time/01-observation-time.openehr.json` | `04affd1e9f08db037901d7be1841123903f62ff8` | 65 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/02-with-accuracy.fhir.json` | `reference/fixtures/dv-date-time-to-date-time/02-with-accuracy.fhir.json` | `98cf6135863fa2091913e04966cdd81e3efc8fc3` | 23 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/02-with-accuracy.openehr.json` | `reference/fixtures/dv-date-time-to-date-time/02-with-accuracy.openehr.json` | `c59e34d952e5b25af69ecff601ad32d11d41273c` | 87 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/03-minute-precision.fhir.json` | `reference/fixtures/dv-date-time-to-date-time/03-minute-precision.fhir.json` | `223770ad50f4c1ab4b0646147f58eba183830e3c` | 28 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/03-minute-precision.openehr.json` | `reference/fixtures/dv-date-time-to-date-time/03-minute-precision.openehr.json` | `62fc044286c38240fa9553fd22b7d4c7151d4765` | 67 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/03-minute-precision.pairing.json` | `reference/fixtures/dv-date-time-to-date-time/03-minute-precision.pairing.json` | `700e35907e801521f7f65219ea4a779f025759cb` | 232 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/04-no-offset.fhir.json` | `reference/fixtures/dv-date-time-to-date-time/04-no-offset.fhir.json` | `223770ad50f4c1ab4b0646147f58eba183830e3c` | 28 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/04-no-offset.openehr.json` | `reference/fixtures/dv-date-time-to-date-time/04-no-offset.openehr.json` | `be082c60a0042b46482798c9dae414b7ceb92955` | 64 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/04-no-offset.pairing.json` | `reference/fixtures/dv-date-time-to-date-time/04-no-offset.pairing.json` | `2416306c3e851f4bab7d089146219648553b114a` | 432 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/05-hour-precision.fhir.json` | `reference/fixtures/dv-date-time-to-date-time/05-hour-precision.fhir.json` | `77b7733b71ea784421379b5f16dd2224cc803ca7` | 28 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/05-hour-precision.openehr.json` | `reference/fixtures/dv-date-time-to-date-time/05-hour-precision.openehr.json` | `abc5a76e8c7ce1623a394b3501eeb728301c7c16` | 58 | CC0-1.0 | none |
| `fixtures/dv-date-time-to-date-time/05-hour-precision.pairing.json` | `reference/fixtures/dv-date-time-to-date-time/05-hour-precision.pairing.json` | `ede26886444aac6d744b90537ab1f349e77554e6` | 682 | CC0-1.0 | none |
| `fixtures/dv-date-to-date/01-birth-date.fhir.json` | `reference/fixtures/dv-date-to-date/01-birth-date.fhir.json` | `4147d2c273c773455bf657ca5ff148007e074a0f` | 13 | CC0-1.0 | none |
| `fixtures/dv-date-to-date/01-birth-date.openehr.json` | `reference/fixtures/dv-date-to-date/01-birth-date.openehr.json` | `7b14c090433baa6db35bfaaad3e75f2fc1d5ebd2` | 50 | CC0-1.0 | none |
| `fixtures/dv-date-to-date/02-partial-date.fhir.json` | `reference/fixtures/dv-date-to-date/02-partial-date.fhir.json` | `e3ec135e1edfacb9f97fc06d36484cf3c61ec3f3` | 10 | CC0-1.0 | none |
| `fixtures/dv-date-to-date/02-partial-date.openehr.json` | `reference/fixtures/dv-date-to-date/02-partial-date.openehr.json` | `04cd64a415cea64ae077c7f14aa890e35e1473f3` | 47 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/01-six-months.fhir.json` | `reference/fixtures/dv-duration-to-duration/01-six-months.fhir.json` | `ebb7d6eb068bf6047834fb701309b7f040dacf8a` | 74 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/01-six-months.openehr.json` | `reference/fixtures/dv-duration-to-duration/01-six-months.openehr.json` | `2d472550b45e9ed18f8e492b046b66c230f0bc86` | 47 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/02-multi-component.fhir.json` | `reference/fixtures/dv-duration-to-duration/02-multi-component.fhir.json` | `d4189f15b09736d7fd638c967fb44e124426bd96` | 75 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/02-multi-component.openehr.json` | `reference/fixtures/dv-duration-to-duration/02-multi-component.openehr.json` | `1a0082b1def97ed666cbc3b7d82f292f3e5b429c` | 49 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/02-multi-component.pairing.json` | `reference/fixtures/dv-duration-to-duration/02-multi-component.pairing.json` | `38652b25c7605f25cb2dac923514acca0ef0b1a1` | 375 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/03-negative.fhir.json` | `reference/fixtures/dv-duration-to-duration/03-negative.fhir.json` | `333884db9f6826f5a09b4b8ac3dc3f6c5a8a3d44` | 75 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/03-negative.openehr.json` | `reference/fixtures/dv-duration-to-duration/03-negative.openehr.json` | `51052878d4afdd302cbdfe9a460b0548b65a3603` | 48 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/04-milliseconds.fhir.json` | `reference/fixtures/dv-duration-to-duration/04-milliseconds.fhir.json` | `fe0772196c8f3ec34c8c614b4c78ca18b431b8ce` | 74 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/04-milliseconds.openehr.json` | `reference/fixtures/dv-duration-to-duration/04-milliseconds.openehr.json` | `4da4026e4d37f1092b980761de6b9217e844c38b` | 52 | CC0-1.0 | none |
| `fixtures/dv-duration-to-duration/04-milliseconds.pairing.json` | `reference/fixtures/dv-duration-to-duration/04-milliseconds.pairing.json` | `d063438fb9050af469b66434288922bda46f01e6` | 355 | CC0-1.0 | none |
| `fixtures/dv-identifier-to-identifier/01-medical-record-number.fhir.json` | `reference/fixtures/dv-identifier-to-identifier/01-medical-record-number.fhir.json` | `190dc64074ee9a8df7debfd506b4c71891df6e16` | 388 | CC0-1.0 | none |
| `fixtures/dv-identifier-to-identifier/01-medical-record-number.openehr.json` | `reference/fixtures/dv-identifier-to-identifier/01-medical-record-number.openehr.json` | `6b7e712cbc73cc0bfaf2401f0b949f0f0d69047c` | 205 | CC0-1.0 | none |
| `fixtures/dv-identifier-to-identifier/02-plain-issuer.fhir.json` | `reference/fixtures/dv-identifier-to-identifier/02-plain-issuer.fhir.json` | `40d1e8df950b5bd5df0f3f105a43a383e327efe4` | 60 | CC0-1.0 | none |
| `fixtures/dv-identifier-to-identifier/02-plain-issuer.openehr.json` | `reference/fixtures/dv-identifier-to-identifier/02-plain-issuer.openehr.json` | `de5ed88a600d28d2b51b63c140032745197ba509` | 85 | CC0-1.0 | none |
| `fixtures/dv-interval-to-range/01-reference-range.fhir.json` | `reference/fixtures/dv-interval-to-range/01-reference-range.fhir.json` | `28e398aaf049cc024c3799a8759bcebcb5ce3d8e` | 244 | CC0-1.0 | none |
| `fixtures/dv-interval-to-range/01-reference-range.openehr.json` | `reference/fixtures/dv-interval-to-range/01-reference-range.openehr.json` | `db7c6887cee85a99dabb3b3dfd238972aef23e16` | 487 | CC0-1.0 | none |
| `fixtures/dv-interval-to-range/02-upper-unbounded.fhir.json` | `reference/fixtures/dv-interval-to-range/02-upper-unbounded.fhir.json` | `4a40aa89ae0b5c808fdd5dbba2ca611cd6d16120` | 123 | CC0-1.0 | none |
| `fixtures/dv-interval-to-range/02-upper-unbounded.openehr.json` | `reference/fixtures/dv-interval-to-range/02-upper-unbounded.openehr.json` | `5a1fc5fa89989410d681c99534ab9cfce9020e0b` | 259 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/01-chest-xray.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/01-chest-xray.fhir.json` | `2a8b3c4b83bcf880b819146de914eb369ba32bf8` | 141 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/01-chest-xray.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/01-chest-xray.openehr.json` | `8077504f4afbaf35af64eaef2c34f4e1d8f573e9` | 335 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/02-gaps.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/02-gaps.fhir.json` | `674af5386b0e08a3f101aaab83e664de596de8d3` | 158 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/02-gaps.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/02-gaps.openehr.json` | `e83af47d15a89f9c30741481b064539bb9722549` | 941 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/03-oversize.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/03-oversize.fhir.json` | `a03a62ae029992fddb97ca4a99f1705aa9434c54` | 116 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/03-oversize.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/03-oversize.openehr.json` | `2bdb4b830aee300a4f1d0846621e2ebe21a3fa2a` | 301 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/03-oversize.pairing.json` | `reference/fixtures/dv-multimedia-to-attachment/03-oversize.pairing.json` | `6b0a6dc5d352a3314e232629e122dfbc65d2a30e` | 458 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/04-media-details.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/04-media-details.fhir.json` | `c04426280cfa42f44efa57a0d60197eef61f8276` | 255 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/04-media-details.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/04-media-details.openehr.json` | `7f44e8884187f4470c45205f5ff712e75b6028a5` | 427 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/05-language-region-subtag.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/05-language-region-subtag.fhir.json` | `109f900683c3c41eadc6e798bdaefc302b19738e` | 76 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/05-language-region-subtag.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/05-language-region-subtag.openehr.json` | `d33bf7dce8cab2840a8cca44549f9be84221b92e` | 327 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/05-language-region-subtag.pairing.json` | `reference/fixtures/dv-multimedia-to-attachment/05-language-region-subtag.pairing.json` | `b6c6243bf54d11c4cba2179399840e8a672673f4` | 406 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.fhir.json` | `reference/fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.fhir.json` | `2157427f10f09b886a9b7fb11a0840624b63ec2d` | 74 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.openehr.json` | `reference/fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.openehr.json` | `76a82ba21eba8d2e3d8a851a81312a550dffc1cf` | 196 | CC0-1.0 | none |
| `fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.pairing.json` | `reference/fixtures/dv-multimedia-to-attachment/06-language-outside-code-set.pairing.json` | `a35f901a82b258fe49dd083766baaac0172c2ff7` | 503 | CC0-1.0 | none |
| `fixtures/dv-parsable-to-string/01-hgvs.fhir.json` | `reference/fixtures/dv-parsable-to-string/01-hgvs.fhir.json` | `37031d1e7c67170491101cc3fee7cbb26a7bb50f` | 38 | CC0-1.0 | none |
| `fixtures/dv-parsable-to-string/01-hgvs.openehr.json` | `reference/fixtures/dv-parsable-to-string/01-hgvs.openehr.json` | `5f206f0d8c5713c4ee80c0013721a8aae6fe33cd` | 94 | CC0-1.0 | none |
| `fixtures/dv-parsable-to-string/01-hgvs.pairing.json` | `reference/fixtures/dv-parsable-to-string/01-hgvs.pairing.json` | `8fbc0618c37c2eb81a32a082cb2eac6d2211e0da` | 238 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/01-percent.fhir.json` | `reference/fixtures/dv-proportion-to-ratio/01-percent.fhir.json` | `b3687795c68826785add95bac37c3808669157e7` | 227 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/01-percent.openehr.json` | `reference/fixtures/dv-proportion-to-ratio/01-percent.openehr.json` | `b6862cd91f2cfa72fabbe2555f9de6d2a1ac8086` | 103 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/01-percent.pairing.json` | `reference/fixtures/dv-proportion-to-ratio/01-percent.pairing.json` | `f251421f796c1e49daeddca6e7ebcc560bb0b68b` | 366 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/02-with-units.fhir.json` | `reference/fixtures/dv-proportion-to-ratio/02-with-units.fhir.json` | `d546a089675455e072a4e4721c38610a45a6d29e` | 203 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/02-with-units.openehr.json` | `reference/fixtures/dv-proportion-to-ratio/02-with-units.openehr.json` | `07c8dabf766ac67f4bf6302abd3c970dfc4cdfd3` | 84 | CC0-1.0 | none |
| `fixtures/dv-proportion-to-ratio/02-with-units.pairing.json` | `reference/fixtures/dv-proportion-to-ratio/02-with-units.pairing.json` | `4fbc5ec0c706cb7b6c0a54256fd15616832353f6` | 464 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-money/01-consultation-fee.fhir.json` | `reference/fixtures/dv-quantity-to-money/01-consultation-fee.fhir.json` | `6b207a03b2dfe86951f57f029263e494b16cbab0` | 42 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-money/01-consultation-fee.openehr.json` | `reference/fixtures/dv-quantity-to-money/01-consultation-fee.openehr.json` | `59678492ab29b3124fc2409a8c92ce7983e668d5` | 111 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/01-body-weight.fhir.json` | `reference/fixtures/dv-quantity-to-quantity/01-body-weight.fhir.json` | `a27a1ba4f8650a47a4f44725825783d77bcbedf2` | 226 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/01-body-weight.openehr.json` | `reference/fixtures/dv-quantity-to-quantity/01-body-weight.openehr.json` | `a5b2a14d9f725fc82c25f4d5e9d4aaffc4f51b92` | 162 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/02-comparator-and-accuracy.fhir.json` | `reference/fixtures/dv-quantity-to-quantity/02-comparator-and-accuracy.fhir.json` | `72be40d6972542f99cae40c83921c128b9578c0e` | 345 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/02-comparator-and-accuracy.openehr.json` | `reference/fixtures/dv-quantity-to-quantity/02-comparator-and-accuracy.openehr.json` | `980e4f704e85bfafb041b10cc085e78cd27696bf` | 222 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.fhir.json` | `reference/fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.fhir.json` | `c6ce6d4f8c58cfbad65ced8b4fc4f3db088a439c` | 327 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.openehr.json` | `reference/fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.openehr.json` | `7f482f657b2931445aaf794c68eb2e198f07ea5a` | 225 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.pairing.json` | `reference/fixtures/dv-quantity-to-quantity/03-approximate-and-percent-accuracy.pairing.json` | `a0076e98f3aca525d8c7326ce78e9722dd6e4cc3` | 247 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/04-comparator-ad.fhir.json` | `reference/fixtures/dv-quantity-to-quantity/04-comparator-ad.fhir.json` | `c9fbd6a39d5bc716d50298ccb4f870af5a922617` | 114 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/04-comparator-ad.openehr.json` | `reference/fixtures/dv-quantity-to-quantity/04-comparator-ad.openehr.json` | `36f71144d610c233cc6320f4037fa5602d83d81f` | 143 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/04-comparator-ad.pairing.json` | `reference/fixtures/dv-quantity-to-quantity/04-comparator-ad.pairing.json` | `e727ec2450449703b17408cbe62e7010b50d3772` | 229 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.fhir.json` | `reference/fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.fhir.json` | `bc32a4f8c1aacf03637058247c4d434272180fa2` | 317 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.openehr.json` | `reference/fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.openehr.json` | `6715f67d18d99f059df839c43d6a6f856d90cb4f` | 189 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.pairing.json` | `reference/fixtures/dv-quantity-to-quantity/05-percent-unit-accuracy.pairing.json` | `f2915e8a1857d2dcbb9ceb88b1ad09bd42903d07` | 478 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-simple-quantity/01-dose.fhir.json` | `reference/fixtures/dv-quantity-to-simple-quantity/01-dose.fhir.json` | `2dd6dd6184b0f67c21379d1670462e5fbf807971` | 92 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-simple-quantity/01-dose.openehr.json` | `reference/fixtures/dv-quantity-to-simple-quantity/01-dose.openehr.json` | `39a8c3ad575609f394684f17528a4dd77c860420` | 143 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-simple-quantity/02-modelling-error.fhir.json` | `reference/fixtures/dv-quantity-to-simple-quantity/02-modelling-error.fhir.json` | `2dd6dd6184b0f67c21379d1670462e5fbf807971` | 92 | CC0-1.0 | none |
| `fixtures/dv-quantity-to-simple-quantity/02-modelling-error.openehr.json` | `reference/fixtures/dv-quantity-to-simple-quantity/02-modelling-error.openehr.json` | `680411c0e5f9e18c9b648897cdf8a5eb2dee2022` | 170 | CC0-1.0 | none |
| `fixtures/dv-state-to-codeable-concept/01-completed.fhir.json` | `reference/fixtures/dv-state-to-codeable-concept/01-completed.fhir.json` | `0fa4d134a68c2d7c0f7f0837cdeb7b725ac9b0bf` | 104 | CC0-1.0 | none |
| `fixtures/dv-state-to-codeable-concept/01-completed.openehr.json` | `reference/fixtures/dv-state-to-codeable-concept/01-completed.openehr.json` | `533bb89fa85997137ede1fcc04e350b52f7a5bb8` | 271 | CC0-1.0 | none |
| `fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.fhir.json` | `reference/fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.fhir.json` | `5fb969913ddbe01c8ae29494b919d6142961e133` | 158 | CC0-1.0 | none |
| `fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.openehr.json` | `reference/fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.openehr.json` | `c2fe684ea17f7b30039c4fd94a88b182be7c69b6` | 272 | CC0-1.0 | none |
| `fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.pairing.json` | `reference/fixtures/dv-state-to-codeable-concept/02-versioned-and-user-selected.pairing.json` | `84b4a7a2ad637a0d8429e021497f55e58c4980c6` | 366 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/01-plain-note.fhir.json` | `reference/fixtures/dv-text-to-string/01-plain-note.fhir.json` | `feeb3f42f54e6087c17b27d6b5e81649d27d9343` | 56 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/01-plain-note.openehr.json` | `reference/fixtures/dv-text-to-string/01-plain-note.openehr.json` | `a417a596b3770990e498780f7f6831b219ae0966` | 78 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/02-markdown-with-language.fhir.json` | `reference/fixtures/dv-text-to-string/02-markdown-with-language.fhir.json` | `10101f0bec7f9bbd944811328c15de23f2279729` | 301 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/02-markdown-with-language.openehr.json` | `reference/fixtures/dv-text-to-string/02-markdown-with-language.openehr.json` | `9b7873af8cff93c00977a982f22c0d700dfab167` | 222 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/03-encoded-and-linked.fhir.json` | `reference/fixtures/dv-text-to-string/03-encoded-and-linked.fhir.json` | `4e15b82f9270c6e0f433a6da23d1ab96af0895ae` | 34 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/03-encoded-and-linked.openehr.json` | `reference/fixtures/dv-text-to-string/03-encoded-and-linked.openehr.json` | `e66f12b9270a8d0e47003e337797e1b1ea662df5` | 586 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/03-encoded-and-linked.pairing.json` | `reference/fixtures/dv-text-to-string/03-encoded-and-linked.pairing.json` | `66d8dbd942381a3ee677a5d3c1e470a38a2ebc6d` | 212 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/04-language-region-subtag.fhir.json` | `reference/fixtures/dv-text-to-string/04-language-region-subtag.fhir.json` | `032fb0c258efe4898f3087fc2bb97b6a9b6c1f3c` | 177 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/04-language-region-subtag.openehr.json` | `reference/fixtures/dv-text-to-string/04-language-region-subtag.openehr.json` | `f74afa3f12d4cb1aae32dce71380db63f924ca25` | 204 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/04-language-region-subtag.pairing.json` | `reference/fixtures/dv-text-to-string/04-language-region-subtag.pairing.json` | `1e86ac9238f2afa2a6ce6da604290cebe03adc5c` | 386 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/05-language-outside-code-set.fhir.json` | `reference/fixtures/dv-text-to-string/05-language-outside-code-set.fhir.json` | `46878af0323b5db57c70862ac1c782407b8c66c2` | 174 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/05-language-outside-code-set.openehr.json` | `reference/fixtures/dv-text-to-string/05-language-outside-code-set.openehr.json` | `0ef6d472e6200cc9f6b962c0e09fdeaeded47b30` | 72 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/05-language-outside-code-set.pairing.json` | `reference/fixtures/dv-text-to-string/05-language-outside-code-set.pairing.json` | `70d7f995fddb4b081593e2e118a3445986ce9765` | 486 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/06-rendering-xhtml.fhir.json` | `reference/fixtures/dv-text-to-string/06-rendering-xhtml.fhir.json` | `bc4c9b6ec92743bda9e48e10f553d69969b20bb6` | 200 | CC0-1.0 | none |
| `fixtures/dv-text-to-string/06-rendering-xhtml.openehr.json` | `reference/fixtures/dv-text-to-string/06-rendering-xhtml.openehr.json` | `d9fa898519480f75c0f238e3dbebe3d9e1733914` | 59 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/01-collection-time.fhir.json` | `reference/fixtures/dv-time-to-time/01-collection-time.fhir.json` | `c0749f8650ab0e41dd6284ae7dc4eca6996192ff` | 26 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/01-collection-time.openehr.json` | `reference/fixtures/dv-time-to-time/01-collection-time.openehr.json` | `32421f9bf6774a5b726d01e63c5ccd64c886075f` | 54 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/01-collection-time.pairing.json` | `reference/fixtures/dv-time-to-time/01-collection-time.pairing.json` | `440965a778492e7fd86eab1a14c43ac54d67290a` | 401 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/02-high-precision.fhir.json` | `reference/fixtures/dv-time-to-time/02-high-precision.fhir.json` | `0eaa79804d2d64a3249ef7785438f411c7281f16` | 36 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/02-high-precision.openehr.json` | `reference/fixtures/dv-time-to-time/02-high-precision.openehr.json` | `79c4c77a9d19c061012e84e85026dd5f1ddbdab9` | 52 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/02-high-precision.pairing.json` | `reference/fixtures/dv-time-to-time/02-high-precision.pairing.json` | `e5caa7873cceb929531942189d4c91bf0f4520bd` | 238 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/03-minute-precision.fhir.json` | `reference/fixtures/dv-time-to-time/03-minute-precision.fhir.json` | `c0749f8650ab0e41dd6284ae7dc4eca6996192ff` | 26 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/03-minute-precision.openehr.json` | `reference/fixtures/dv-time-to-time/03-minute-precision.openehr.json` | `999d0831ff9d4eefc3db53f91df1e40ccbe516fb` | 45 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/03-minute-precision.pairing.json` | `reference/fixtures/dv-time-to-time/03-minute-precision.pairing.json` | `d89d280e8d71822b46f7ae7a7c34874d63f6212a` | 362 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/04-hour-precision.fhir.json` | `reference/fixtures/dv-time-to-time/04-hour-precision.fhir.json` | `7633cc209d5ca5aaf7c643fa9e3b5b29f3b11cca` | 26 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/04-hour-precision.openehr.json` | `reference/fixtures/dv-time-to-time/04-hour-precision.openehr.json` | `d06ed4460769d576d87d5455eb8275ca8912fda9` | 42 | CC0-1.0 | none |
| `fixtures/dv-time-to-time/04-hour-precision.pairing.json` | `reference/fixtures/dv-time-to-time/04-hour-precision.pairing.json` | `8e9b0bd8f48bc3f038e18fea5f309ed3e9e4d8b4` | 424 | CC0-1.0 | none |
| `fixtures/dv-uri-to-uri/01-web-address.fhir.json` | `reference/fixtures/dv-uri-to-uri/01-web-address.fhir.json` | `82208890035ec41692558fcf32bfa462b1e027e6` | 40 | CC0-1.0 | none |
| `fixtures/dv-uri-to-uri/01-web-address.openehr.json` | `reference/fixtures/dv-uri-to-uri/01-web-address.openehr.json` | `157234cef5a36a50105e0cd0f3a7f3d82df8fc32` | 76 | CC0-1.0 | none |
| `fixtures/dv-uri-to-uri/02-ehr-uri.fhir.json` | `reference/fixtures/dv-uri-to-uri/02-ehr-uri.fhir.json` | `748f5a2237987e64965f9441f7c802b657bc57c9` | 60 | CC0-1.0 | none |
| `fixtures/dv-uri-to-uri/02-ehr-uri.openehr.json` | `reference/fixtures/dv-uri-to-uri/02-ehr-uri.openehr.json` | `449f6a2d4259e712dd3a34ab0ee4482fc065791f` | 100 | CC0-1.0 | none |
| `fixtures/integer-to-integer/01-count.fhir.json` | `reference/fixtures/integer-to-integer/01-count.fhir.json` | `d81cc0710eb6cf9efd5b920a8453e1e07157b6cd` | 3 | CC0-1.0 | none |
| `fixtures/integer-to-integer/01-count.openehr.json` | `reference/fixtures/integer-to-integer/01-count.openehr.json` | `d81cc0710eb6cf9efd5b920a8453e1e07157b6cd` | 3 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/01-in-range.fhir.json` | `reference/fixtures/integer64-to-integer64/01-in-range.fhir.json` | `35a9e7962a04e8803a63914b4d38e4d3c4602d74` | 13 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/01-in-range.openehr.json` | `reference/fixtures/integer64-to-integer64/01-in-range.openehr.json` | `04b2646e30b0383d7bab169b05c1edc80feed7b0` | 11 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/02-beyond-32-bit.fhir.json` | `reference/fixtures/integer64-to-integer64/02-beyond-32-bit.fhir.json` | `05903eb86c55341a8f5568c8bef7d17ee47a41c2` | 13 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/02-beyond-32-bit.openehr.json` | `reference/fixtures/integer64-to-integer64/02-beyond-32-bit.openehr.json` | `7df3e1354a31ce1bb7cbc90bbf528b7b6b15d21f` | 11 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/02-beyond-32-bit.pairing.json` | `reference/fixtures/integer64-to-integer64/02-beyond-32-bit.pairing.json` | `f973632b2fd43f66fb0435192093121ccd75cc18` | 302 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/03-int32-max.fhir.json` | `reference/fixtures/integer64-to-integer64/03-int32-max.fhir.json` | `60161590a27b863526b0f46b8276421b2de5c5c3` | 13 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/03-int32-max.openehr.json` | `reference/fixtures/integer64-to-integer64/03-int32-max.openehr.json` | `a51fa7d1efef69aed6609d501159f7b16c21d7ab` | 11 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/04-int32-min.fhir.json` | `reference/fixtures/integer64-to-integer64/04-int32-min.fhir.json` | `197c463a6a51ccbd902d9faffab12bf5ce5a0c4e` | 14 | CC0-1.0 | none |
| `fixtures/integer64-to-integer64/04-int32-min.openehr.json` | `reference/fixtures/integer64-to-integer64/04-int32-min.openehr.json` | `f4886090f8404b4ce90713fa4c76edea9a1fc1d5` | 12 | CC0-1.0 | none |
| `fixtures/link-to-reference/01-problem-link.fhir.json` | `reference/fixtures/link-to-reference/01-problem-link.fhir.json` | `2189f9373f282523547a4c352437b747860b656b` | 111 | CC0-1.0 | none |
| `fixtures/link-to-reference/01-problem-link.openehr.json` | `reference/fixtures/link-to-reference/01-problem-link.openehr.json` | `ca9a945b4147348bcad3f18d4fa559caee5297df` | 280 | CC0-1.0 | none |
| `fixtures/link-to-reference/01-problem-link.pairing.json` | `reference/fixtures/link-to-reference/01-problem-link.pairing.json` | `9d6eb9387f8c9c5e0ec7827abefefae65361c8ed` | 277 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/01-masked.fhir.json` | `reference/fixtures/null-flavour-to-data-absent-reason/01-masked.fhir.json` | `4a472e603466f4e97a3d85cf4cdc7670f56a3122` | 153 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/01-masked.openehr.json` | `reference/fixtures/null-flavour-to-data-absent-reason/01-masked.openehr.json` | `cb0813217253b2804aa915373398a4b4ed6c0a8b` | 187 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/02-no-information.fhir.json` | `reference/fixtures/null-flavour-to-data-absent-reason/02-no-information.fhir.json` | `97736f891df029c4fc6fcc6ca4092f68874f6b1f` | 162 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/02-no-information.openehr.json` | `reference/fixtures/null-flavour-to-data-absent-reason/02-no-information.openehr.json` | `0261503ea996e2553fff5adbb744c07113be2dc2` | 195 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/02-no-information.pairing.json` | `reference/fixtures/null-flavour-to-data-absent-reason/02-no-information.pairing.json` | `bc4b739086272d6f22027f05ff6c7fec89432b59` | 231 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.fhir.json` | `reference/fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.fhir.json` | `354fefb87aad324f4121e57f7b469ec0a87a6666` | 171 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.openehr.json` | `reference/fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.openehr.json` | `e42d0ef635a016b7f23c9ddc744a03a9c67a5987` | 198 | CC0-1.0 | none |
| `fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.pairing.json` | `reference/fixtures/null-flavour-to-data-absent-reason/03-asked-unknown.pairing.json` | `dca81ce22373ea8561fbf0ff67f5742bf090c266` | 255 | CC0-1.0 | none |
| `fixtures/real-to-decimal/01-magnitude.fhir.json` | `reference/fixtures/real-to-decimal/01-magnitude.fhir.json` | `d5105653683d1c796a37cf227811bf65c461808e` | 5 | CC0-1.0 | none |
| `fixtures/real-to-decimal/01-magnitude.openehr.json` | `reference/fixtures/real-to-decimal/01-magnitude.openehr.json` | `d5105653683d1c796a37cf227811bf65c461808e` | 5 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/01-icd10-equivalent.fhir.json` | `reference/fixtures/term-mapping-to-coding/01-icd10-equivalent.fhir.json` | `83f98e851bc8c504dda1fd6edfc143165d7afcff` | 105 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/01-icd10-equivalent.openehr.json` | `reference/fixtures/term-mapping-to-coding/01-icd10-equivalent.openehr.json` | `f6cccaa32c9c2dd9c1eccfa5b9d72cc0c1f0aec9` | 245 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/02-with-purpose.fhir.json` | `reference/fixtures/term-mapping-to-coding/02-with-purpose.fhir.json` | `83f98e851bc8c504dda1fd6edfc143165d7afcff` | 105 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/02-with-purpose.openehr.json` | `reference/fixtures/term-mapping-to-coding/02-with-purpose.openehr.json` | `d7824863eda8080742bf2dbe9d0f671c1384724b` | 473 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/03-versioned-target.fhir.json` | `reference/fixtures/term-mapping-to-coding/03-versioned-target.fhir.json` | `ea942314549bcbdd2a046dd42081314882d17e0e` | 125 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/03-versioned-target.openehr.json` | `reference/fixtures/term-mapping-to-coding/03-versioned-target.openehr.json` | `48406fb9be66796a20eab432601b92f281b2d993` | 244 | CC0-1.0 | none |
| `fixtures/term-mapping-to-coding/03-versioned-target.pairing.json` | `reference/fixtures/term-mapping-to-coding/03-versioned-target.pairing.json` | `e11e01dad552aedc708dc85d9cdb32e14f6f11cc` | 270 | CC0-1.0 | none |
