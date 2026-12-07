# Ignixa.OpenEhr.Rm

The openEHR Reference Model (RM 1.1.0) as C# classes, with the BASE 1.2.0 identifier types it uses, plus a reflection-free type registry and a validator for structure, lexical forms and primitive invariants. Everything lives in the single namespace `Ignixa.OpenEhr.Rm`. The library is marked `IsAotCompatible`, so the trimming and AOT analyzers run on every build.

## What is generated

The classes under `Generated/` are produced from the openEHR BMM schemas vendored in `vendor/openehr-bmm` (`openehr_rm_1.1.0.bmm.json`, which includes `openehr_base_1.2.0.bmm.json`):

- one `public partial class` per non-demographic RM class, plus the BASE classes they reach (`ObjectId`, `HierObjectId`, `ObjectVersionId`, `ArchetypeId`, `PartyRef`, ...);
- PascalCase names (`DV_QUANTITY` becomes `DvQuantity`, `archetype_node_id` becomes `ArchetypeNodeId`);
- CLR generics for BMM generics (`History<T>`, `Event<T>`, `OriginalVersion<T>`, `DvInterval<T>`, ...), with the BMM constraints as `where` clauses;
- nullable properties for everything except value types the BMM declares mandatory, and `List<T>?` / `Dictionary<K, V>?` for containers (null when absent);
- C# enums for BMM enumerations (`ProportionKind` with the BMM integer values, `ViewStatus` in BMM order), registered with `RmTypeInfo.IsEnumeration` and `EnumerationItems` (each item's RM value and enum member).

Do not edit `Generated/`. Hand-written members go in partial classes outside it (for example `DataTypes/DvDateTime.cs`). To regenerate after changing the generator or the vendored BMM, run this from the repository root and commit the result:

```shell
dotnet run --project codegen/Ignixa.OpenEhr.Rm.Generator
```

A test byte-compares the committed `Generated/` folder with the generator output, so a stale folder fails the build's tests.

## Entry points

- `RmTypeRegistry`: `TryGet` / `Get` resolve RM type names, generic forms included (`DV_INTERVAL<DV_QUANTITY>`, `HISTORY<ITEM_TREE>`, or a bare `HISTORY`, which means its default closure); `TryGetByClrType` resolves a CLR type; `All` lists every registered type and closure.
- `RmTypeInfo`: the RM name, CLR type, abstract flag and ancestors of a type; `Attributes` and `FindAttribute`; `Create()`; `Conforms(rmTypeName)`; `TryResolveValueType(rmTypeName, out info)`, which resolves the RM type of a value whose static type is this type (a document root) by the same rules as the attribute version.
- `RmAttributeInfo`: the RM type, CLR type, container kind, mandatory flag and cardinality of an attribute; `Get` and `Set` through generated delegates; `CreateContainer()`, which creates the empty `List<T>` or `Dictionary<string, V>` of a List, Set or Hash attribute through a generated delegate; `TryResolveValueType(rmTypeName, out info)`, which maps a value's RM type (such as a JSON `_type`) to a registered type this attribute's CLR property can store.
- `RmValidator.CheckMandatory(root)`: returns an `RmValidationIssue` with an instance path (`/content[0]/data/events[1]/time`) for each missing mandatory attribute or container below its cardinality lower bound.
- `RmValidator.Validate(root)`: everything `CheckMandatory` reports plus the RM lexical forms and primitive invariants below, in one traversal order. Use it (with the template validator) as the persistence gate.
- Temporal values keep their ISO 8601 text in `Value`. `DvDate`, `DvTime`, `DvDateTime` and `DvDuration` add `ParseValue` / `TryParseValue` for openEHR partial precision. `HierObjectId` and `ObjectVersionId` parse and format.

## Validation rules

Every `RmValidationIssue` carries a stable `Rule` id (constants in `RmValidationRules`), the instance path of the offending attribute, the RM type that owns it, and a message that never contains the offending value. A rule on a value runs only when the value is non-null, so a missing mandatory value is reported once, as `mandatory`. Object-level rules (`party_identified.basic_validity`, `dv_multimedia.not_empty`) are reported at the object's path with an empty attribute name. "Empty" means `""` or white space only. Values are only read, never normalised.

| Rule id | Checked |
|---|---|
| `mandatory`, `cardinality`, `null_element` | Missing mandatory attribute; container below its BMM lower bound; null container element. The only ids `CheckMandatory` reports. |
| `iso8601_date`, `iso8601_time`, `iso8601_date_time`, `iso8601_duration` | `DV_DATE` / `DV_TIME` / `DV_DATE_TIME` / `DV_DURATION` `value` and every `Iso8601_*` attribute (`GENERIC_CONTENT_ITEM.creation_time` and `authorisation_time`, `SERVICE_USE.start_time` and `duration`) parse with `Iso8601Date` / `Iso8601Time` / `Iso8601DateTime` / `Iso8601Duration`: openEHR partial forms (`2020`, `2020-01`, compact `202001`, `2020-01-01T10`, `10:30`), year `0000` and a leap second (`23:59:60`) are valid; impossible calendar values (`2021-02-30`, `2023-02-29`, month 13, hour 24 or 25, minute 60, second 61) and malformed zones are not. Path e.g. `/context/start_time/value`. |
| `object_version_id.value`, `hier_object_id.value`, `version_tree_id.value`, `uuid.value`, `iso_oid.value`, `internet_id.value`, `archetype_id.value` | Identifier syntax; `ARCHETYPE_ID` is `[namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier[.N]]` (the regular expression is in the `RmValidationRules.ArchetypeIdValue` documentation). |
| `terminology_id.value`, `template_id.value`, `generic_id.value`, `generic_id.scheme`, `object_ref.namespace`, `object_ref.type`, `locatable.archetype_node_id`, `archetyped.rm_version`, `audit_details.system_id`, `feeder_audit_details.system_id`, `party_identified.name`, `activity.action_archetype_id`, `instruction_details.activity_id` | Not empty. |
| `party_ref.type` | One of `PERSON`, `ORGANISATION`, `GROUP`, `AGENT`, `ROLE`, `PARTY`, `ACTOR`. |
| `party_identified.basic_validity` | A `PARTY_IDENTIFIED` has a `name`, `identifiers` or an `external_ref`. |
| `dv_text.value`, `code_phrase.code_string`, `dv_identifier.id`, `dv_parsable.formalism` | Not empty (`DV_PARSABLE.size` is derived in RM 1.1.0, so it has no rule). |
| `dv_uri.value`, `dv_ehr_uri.scheme` | An absolute URI with RFC 3986 structure (scheme; when `//` follows, an authority with a registered-name, IPv4 or bracketed IPv6 / IPvFuture host and a numeric port). The path, query and fragment may hold plain text (spaces, non-ASCII) and a host name may be internationalized (`例え.jp`, `例え。jp`, `paral·lel.cat`; letters, marks and digits plus the UTS #46 full stops and the IDNA2008 middle-dot rule, an approximation of IDNA that gives the same answer on every host), as the BMM permits; control characters and relative references are rejected. A `DV_EHR_URI` uses the `ehr` scheme. |
| `dv_multimedia.size`, `dv_multimedia.not_empty` | `size >= 0`; `data` or `uri` is present. |
| `dv_proportion.type`, `dv_proportion.denominator`, `dv_proportion.unitary`, `dv_proportion.percent`, `dv_proportion.fraction_integral`, `dv_proportion.precision_integral` | `type` in 0..4; `denominator != 0`; `pk_unitary` needs denominator 1 and `pk_percent` 100; `pk_fraction` / `pk_integer_fraction` and `precision = 0` need integral numerator and denominator (each reported at its own path). |
| `dv_quantity.precision` | `precision >= -1`. |
| `dv_amount.accuracy`, `dv_amount.accuracy_is_percent` | A non-null accuracy is a Real the canonical writer can emit (finite `double`, `int`, or a `long` a double holds exactly) and, as a percent, lies in 0..100; an accuracy of 0 is not a percent. Applies to every `DV_AMOUNT`. |
| `dv_periodic_time_specification.formalism` | The `value.formalism` is `HL7:PIVL` or `HL7:EIVL`; reported at `.../value/formalism`. |

Out of scope, because a template, a terminology service or a later layer owns them: code-set and terminology membership (languages, territories, setting, category, null_flavour, change_type, ...), container non-emptiness invariants (`identifiers` / `items` empty lists), `DV_INTERVAL` limit ordering, `HISTORY` / `EVENT` / `INTERVAL_EVENT` temporal arithmetic, `ITEM_TABLE` structure, `ELEMENT` null-flavour coupling, and template-owned constraints such as unit lists.

## Name collisions

Some RM class names match types that implicit usings bring in. Inside the `Ignixa.OpenEhr.Rm` namespace the RM type wins; elsewhere, use an alias or qualify the name:

```csharp
using RmAction = Ignixa.OpenEhr.Rm.Action;                                  // vs System.Action
using RmCompositionVersion = Ignixa.OpenEhr.Rm.Version<Ignixa.OpenEhr.Rm.Composition>; // vs System.Version
```

`Ignixa.OpenEhr.Rm.Action` (the RM `ACTION` entry) and `System.Action` both resolve as `Action`. `Version<T>` differs from `System.Version` only by generic arity, so a bare `Version` always means `System.Version`.
