# Ignixa.OpenEhr.Rm

The openEHR Reference Model (RM 1.1.0) as C# classes, with the BASE 1.2.0 identifier types it uses, plus a reflection-free type registry and a structural validator. Everything lives in the single namespace `Ignixa.OpenEhr.Rm`. The library is marked `IsAotCompatible`, so the trimming and AOT analyzers run on every build.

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
- Temporal values keep their ISO 8601 text in `Value`. `DvDate`, `DvTime`, `DvDateTime` and `DvDuration` add `ParseValue` / `TryParseValue` for openEHR partial precision. `HierObjectId` and `ObjectVersionId` parse and format.

## Name collisions

Some RM class names match types that implicit usings bring in. Inside the `Ignixa.OpenEhr.Rm` namespace the RM type wins; elsewhere, use an alias or qualify the name:

```csharp
using RmAction = Ignixa.OpenEhr.Rm.Action;                                  // vs System.Action
using RmCompositionVersion = Ignixa.OpenEhr.Rm.Version<Ignixa.OpenEhr.Rm.Composition>; // vs System.Version
```

`Ignixa.OpenEhr.Rm.Action` (the RM `ACTION` entry) and `System.Action` both resolve as `Action`. `Version<T>` differs from `System.Version` only by generic arity, so a bare `Version` always means `System.Version`.
