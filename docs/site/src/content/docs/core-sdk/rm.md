---
title: Reference Model
description: The openEHR Reference Model 1.1.0 as generated C# classes, the RM type registry and the RM validator.
---

`Ignixa.OpenEhr.Rm` is the openEHR Reference Model (RM 1.1.0) as C# classes, with the BASE 1.2.0 identifier types it
uses, plus a reflection-free type registry and a validator. Everything is in the single namespace `Ignixa.OpenEhr.Rm`.
Contract: C-RM@1.

Full reference: [Ignixa.OpenEhr.Rm README](/ignixa-openehr/reference/rm/).

## Generated from the BMM

The classes under `Generated/` are generated from the openEHR BMM schemas vendored in `vendor/openehr-bmm`
(`openehr_rm_1.1.0.bmm.json`, which includes `openehr_base_1.2.0.bmm.json`) by `codegen/Ignixa.OpenEhr.Rm.Generator`.

- One `public partial class` per non-demographic RM class, plus the BASE classes they reach (`ObjectId`, `HierObjectId`,
  `ObjectVersionId`, `ArchetypeId`, `PartyRef`, ...).
- PascalCase names: `DV_QUANTITY` becomes `DvQuantity`, `archetype_node_id` becomes `ArchetypeNodeId`.
- CLR generics for BMM generics (`History<T>`, `Event<T>`, `OriginalVersion<T>`, `DvInterval<T>`, ...), with the BMM
  constraints as `where` clauses.
- Nullable properties for everything except value types the BMM declares mandatory. Containers are `List<T>?` or
  `Dictionary<K, V>?`, null when absent.
- C# enums for BMM enumerations (`ProportionKind`, `ViewStatus`).

RM objects are mutable classes, but they are meant to be mutated only inside builders and deserializers. Do not edit
`Generated/`; hand-written members live in partial classes outside it. To regenerate, run from the repository root and
commit the result:

```shell
dotnet run --project codegen/Ignixa.OpenEhr.Rm.Generator
```

A test compares the committed `Generated/` folder with the generator output, so a stale folder fails the tests.

## Entry points

| Type | What it does |
| --- | --- |
| `RmTypeRegistry` | `TryGet` / `Get` resolve RM type names, generic forms included (`DV_INTERVAL<DV_QUANTITY>`, `HISTORY<ITEM_TREE>`, or a bare `HISTORY` for its default closure). `TryGetByClrType` resolves a CLR type; `All` lists every registered type. |
| `RmTypeInfo` | RM name, CLR type, abstract flag and ancestors; `Attributes` and `FindAttribute`; `Create()`; `Conforms(rmTypeName)`; `TryResolveValueType`. |
| `RmAttributeInfo` | RM type, CLR type, container kind, mandatory flag and cardinality of an attribute; `Get` and `Set` through generated delegates; `CreateContainer()`. |
| `RmValidator` | `CheckMandatory(root)` and `Validate(root)`, both returning `RmValidationIssue` values. |
| `DvDate`, `DvTime`, `DvDateTime`, `DvDuration` | Keep the ISO 8601 text in `Value`; `ParseValue` / `TryParseValue` add openEHR partial precision. |
| `HierObjectId`, `ObjectVersionId` | Parse and format identifiers. |
| `RmRelease` | `RmRelease.Version` is `1.1.0`. |

## Validation

`RmValidator.CheckMandatory(root)` reports each missing mandatory attribute, container below its cardinality lower
bound and null container element. `RmValidator.Validate(root)` reports all of that plus the RM lexical forms and
primitive invariants. Use `Validate`, together with the template validator, as the gate before persisting.

Every `RmValidationIssue` has a stable `Rule` id (constants in `RmValidationRules`), the instance path of the offending
attribute (for example `/content[0]/data/events[1]/time`), the owning RM type and a message that never contains the
offending value. Rules cover, among others:

- ISO 8601 date, time, date-time and duration forms, including openEHR partial forms (`2020`, `2020-01`, `10:30`) and
  leap seconds, rejecting impossible calendar values;
- identifier syntax (`OBJECT_VERSION_ID`, `HIER_OBJECT_ID`, `ARCHETYPE_ID`, ...) and non-empty identifier and text values;
- `PARTY_REF.type`, `PARTY_IDENTIFIED` basic validity, `DV_URI` and `DV_EHR_URI` structure;
- `DV_PROPORTION`, `DV_QUANTITY.precision`, `DV_AMOUNT.accuracy` and `DV_MULTIMEDIA` invariants.

The [reference page](/ignixa-openehr/reference/rm/) lists every rule id.

:::note
Terminology and code-set membership, `DV_INTERVAL` limit ordering, `HISTORY`/`EVENT` temporal arithmetic, `ITEM_TABLE`
structure and template-owned constraints are out of scope for `RmValidator`. A template, a terminology service or a
later layer owns them.
:::

## Name collisions

`Ignixa.OpenEhr.Rm.Action` (the RM `ACTION` entry) collides with `System.Action`, and `Version<T>` sits beside
`System.Version`. Outside the `Ignixa.OpenEhr.Rm` namespace, use an alias:

```csharp
using RmAction = Ignixa.OpenEhr.Rm.Action;
using RmCompositionVersion = Ignixa.OpenEhr.Rm.Version<Ignixa.OpenEhr.Rm.Composition>;
```
