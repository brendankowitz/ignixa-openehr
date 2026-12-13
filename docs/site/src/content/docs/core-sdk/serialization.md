---
title: Serialization
description: openEHR canonical JSON for the Ignixa openEHR Reference Model.
---

`Ignixa.OpenEhr.Serialization` reads and writes openEHR canonical JSON for the RM types in `Ignixa.OpenEhr.Rm`. It is
driven by `RmTypeRegistry` metadata and its generated accessors, with no reflection. Contract: C-JSON@1.

Full reference: [Ignixa.OpenEhr.Serialization README](/ignixa-openehr/reference/serialization/).

```csharp
string json = OpenEhrJson.Serialize(composition);
Composition read = OpenEhrJson.Deserialize<Composition>(json);
object version = OpenEhrJson.Deserialize(json, "ORIGINAL_VERSION<COMPOSITION>");
```

## Writing

- Every RM object starts with `"_type"` (the bare RM type name), followed by its attributes in RM order, root-most
  ancestor first.
- Null attributes and empty optional containers are omitted. An empty **mandatory** container is written as `[]` or
  `{}`, so it reads back as present.
- Temporal values are written exactly as held: `"2020-01"` stays `"2020-01"`.
- Reals use the shortest form that round-trips. NaN and infinities are errors.
- Every value must conform to the RM type its attribute declares, so whatever the writer emits, the reader accepts.
- Strings use relaxed JSON escaping: non-ASCII text and characters such as `+` and `<` are not escaped. The output is
  JSON, not HTML; encode it before embedding it in a page.

## Reading

Reading is strict, so a server can turn every input error into a 400 or 422:

- `_type` may appear anywhere in an object. It must be a registered RM type that conforms to the slot, including nested
  generic constraints.
- A missing `_type` means the slot's static type, and is an error when that type is abstract.
- Unknown or duplicate properties, wrong JSON kinds, out-of-range integers, null container elements and unknown
  enumeration values are errors. A `null` property is treated as absent.
- Nesting is limited to 256 levels.

:::caution
Reading does not check mandatory attributes. Run `RmValidator.CheckMandatory` (or `RmValidator.Validate`) on the result.
The exception is an attribute held in a non-nullable value type, such as `DV_QUANTITY.magnitude`, which must be present.
:::

Every input error, malformed JSON text included, is an `OpenEhrJsonException`. Its `JsonPath` locates the value, for
example `$.content[0].data.events[1].time`. For malformed text the exception also carries `LineNumber` and
`BytePositionInLine`, with the System.Text.Json error as the inner exception, so a caller handles one exception type.

## Embedding RM objects in other models

`OpenEhrJson.Converter` (an `OpenEhrJsonConverter`) serializes registered RM types inside other models with the same
rules. `OpenEhrJson.CreateOptions(resolver)` returns read-only options with the converter around the resolver you give.
With a source-generated `JsonSerializerContext` the whole path is trimming- and native-AOT-safe:

```csharp
record CompositionEnvelope(string Id, Composition Composition);

[JsonSerializable(typeof(CompositionEnvelope))]
partial class EnvelopeContext : JsonSerializerContext;

var options = OpenEhrJson.CreateOptions(EnvelopeContext.Default);
var typeInfo = (JsonTypeInfo<CompositionEnvelope>)options.GetTypeInfo(typeof(CompositionEnvelope));
var json = JsonSerializer.Serialize(envelope, typeInfo);
```

Use the `JsonTypeInfo<T>` resolved from these options, not `EnvelopeContext.Default.CompositionEnvelope`, which would
bypass the RM converter. `OpenEhrJson.Options` is the same over the reflection-based resolver and is not AOT-safe.

## Evidence

The openEHR CNF canonical JSON fixtures (vendored in `vendor/openehr-cnf-compositions`) are the golden fixtures. The
tests round-trip every composition and EHR_STATUS fixture, and the RM objects in each contribution payload, with
semantic JSON equality and byte-identical temporal strings, and check that the listed invalid fixtures are rejected.
