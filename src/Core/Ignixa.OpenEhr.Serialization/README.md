# Ignixa.OpenEhr.Serialization

openEHR canonical JSON for the RM types in `Ignixa.OpenEhr.Rm` (contract C-JSON@1). Reading and writing are driven by `RmTypeRegistry` metadata and its generated accessors; no reflection is involved.

```csharp
string json = OpenEhrJson.Serialize(composition);
Composition read = OpenEhrJson.Deserialize<Composition>(json);
object version = OpenEhrJson.Deserialize(json, "ORIGINAL_VERSION<COMPOSITION>");
```

## Writing

- Every RM object starts with `"_type"`, the bare RM type name (`DV_INTERVAL`, `HISTORY`, `POINT_EVENT`), followed by its attributes in RM order (root-most ancestor first).
- Null attributes and empty optional containers are omitted. The exception: an empty **mandatory** container (`CLUSTER.items`, `RESOURCE_DESCRIPTION.original_author`) is written as `[]` or `{}`, because omitting it would turn a valid empty value into a missing mandatory attribute when read back.
- Temporal values are written exactly as held (`"2020-01"` stays `"2020-01"`).
- Reals use the shortest form that round-trips (`120`, `0.1`); NaN and infinities are errors. In an `object`-typed slot (`Any`, or a Real declared on an `object` property such as `DV_AMOUNT.accuracy`) the JSON token alone decides the CLR type read back, so a Real there keeps a fraction (`1.0`, `-0.0`) and reads back as a `double`; integers in an `Any` slot read back as the narrowest integer type that holds them (`int`, else `long`), so a `long` that fits in an `int` reads back as `int`. A `byte[]` is valid only in a declared `Array<Octet>` attribute, which is written as base64. `Hash` is a JSON object, and enumerations are their RM value (`PROPORTION_KIND` an integer, `VIEW_STATUS` a string).
- Every value must conform to the RM type its attribute declares, checked through the same logical types the reader uses: a `DV_INTERVAL` in `DV_QUANTITY.normal_range` must have `DV_QUANTITY` bounds even though the CLR property is a `DvInterval<DvOrdered>`, and a Real in `DV_DATE_TIME.accuracy` (a `DV_DURATION`) is an error at its path. So whatever the writer emits, the reader accepts.
- A string, `Character` or hash key holding an unpaired UTF-16 surrogate is an error at its path, rather than being written as U+FFFD.
- Strings are escaped with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, so non-ASCII text and characters such as `+` and `<` are not turned into `\uXXXX`. The output is JSON, not HTML; encode it before embedding it in a page.

## Reading

Reading is strict, so a server can turn every error into a 400 or 422:

- `_type` may appear anywhere in an object. It must be a registered RM type that conforms to the slot, including nested generic constraints (a `DV_INTERVAL` under `DV_QUANTITY.normal_range` must have `DV_QUANTITY` bounds).
- A missing `_type` means the slot's static type, and is an error when that type is abstract.
- Unknown or duplicate properties, wrong JSON kinds, out-of-range integers, null container elements and unknown enumeration values are errors. A `null` property is treated as absent.
- Mandatory attributes are **not** checked; run `RmValidator.CheckMandatory` on the result. The one exception: an attribute held in a non-nullable value type (`DV_QUANTITY.magnitude`, `DV_BOOLEAN.value`, `DV_INTERVAL.lower_unbounded`) must be present and non-null, since its CLR default (0, `false`) could not be told apart from a real value afterwards. The error is at the attribute's path (`$.value.magnitude`).

Every input error is an `OpenEhrJsonException` whose `JsonPath` locates the value: `$.content[0].data.events[1].time`, `$.details['en']`. Malformed JSON text is one too, at `$`, with the parser's `LineNumber` and `BytePositionInLine` (0-based) in the exception and its message and the original System.Text.Json error as the inner exception, so an endpoint handles `OpenEhrJsonException` only. Nesting is limited to 256 levels.

## Embedding

`OpenEhrJson.Converter` (an `OpenEhrJsonConverter`) serializes registered RM types inside other models with the same rules. `OpenEhrJson.CreateOptions(resolver)` returns read-only options with the converter, the same encoder and a 256-level `MaxDepth`, around the resolver you give for the surrounding model. With a source-generated context the whole path is trimming- and native-AOT-safe:

```csharp
record CompositionEnvelope(string Id, Composition Composition);

[JsonSerializable(typeof(CompositionEnvelope))]
partial class EnvelopeContext : JsonSerializerContext;

var options = OpenEhrJson.CreateOptions(EnvelopeContext.Default);
var typeInfo = (JsonTypeInfo<CompositionEnvelope>)options.GetTypeInfo(typeof(CompositionEnvelope));
var json = JsonSerializer.Serialize(envelope, typeInfo);
var read = JsonSerializer.Deserialize(json, typeInfo);
```

Use the `JsonTypeInfo<T>` overloads with the type info resolved from these options (not `EnvelopeContext.Default.CompositionEnvelope`, which would bypass the RM converter). The `JsonSerializer.Serialize(value, options)` overloads are themselves annotated `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`, so they are not the AOT-safe call.

`OpenEhrJson.Options` is the same over System.Text.Json's reflection-based resolver, created on first use; it is annotated `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`. The standalone `Serialize` and `Deserialize` methods never use it. `MaxDepth` counts the whole document, so the envelope's own levels count toward it. Errors in an embedded RM object keep their RM-relative `JsonPath`; `JsonException.Path` is their path in the document. Syntax errors in the containing document are System.Text.Json's own, since `JsonSerializer` parses it.

The library is marked `IsAotCompatible`, so the trimming and AOT analyzers run on every build.