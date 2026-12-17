# Ignixa.OpenEhr.Serialization

openEHR canonical JSON (contract C-JSON@1) and canonical XML (contract C-XML@1; see [Canonical XML](#canonical-xml)) for the RM types in `Ignixa.OpenEhr.Rm`. Reading and writing are driven by `RmTypeRegistry` metadata and its generated accessors; no reflection is involved.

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

## Canonical XML

`OpenEhrXml` reads and writes openEHR canonical XML (contract C-XML@1, openEHR ITS-XML) for the same RM types, with the same rules as the JSON reader and writer wherever XML allows.

```csharp
string xml = OpenEhrXml.Serialize(composition);                                     // http://schemas.openehr.org/v2
byte[] utf8 = OpenEhrXml.SerializeToUtf8Bytes(composition, OpenEhrXmlNamespace.V1); // http://schemas.openehr.org/v1
Composition read = OpenEhrXml.Deserialize<Composition>(xml);                        // either namespace
object version = OpenEhrXml.Deserialize(stream, "ORIGINAL_VERSION<COMPOSITION>", new OpenEhrXmlReaderOptions { MaxDocumentSize = 1_000_000 });
```

### Namespace profiles

Two first-class profiles, chosen per write call with `OpenEhrXmlNamespace`:

- `V2` (`OpenEhrXml.V2NamespaceUri`, `http://schemas.openehr.org/v2`): the namespace of the ITS-XML Release-2.0.0 schemas for RM 1.1.0, vendored in `vendor/openehr-its-xml`. The default.
- `V1` (`OpenEhrXml.V1NamespaceUri`, `http://schemas.openehr.org/v1`): the namespace EHRbase, Archie and the openEHR conformance (CNF) fixtures use.

Both carry exactly the same elements (RM 1.1.0 attributes included); only the namespace URI differs. The reader accepts either: the root element's namespace must be one of the two, and every RM element of the document must be in that same namespace.

### Writing

- **Element order follows the XSD sequence**, not RM order (LOCATABLE writes `name`, `uid`, `links`, `archetype_details`, `feeder_audit`; OBJECT_REF writes `id` first; ELEMENT writes `value`, `null_flavour`, `null_reason`). The order is a hand-written table (`RmXmlLayout`) that a test compares with the compiled schemas. Attributes a type's XSD lacks follow in RM order, and types with no XSD complexType (`ITEM_TAG`, `RESOURCE_DESCRIPTION`, `TRANSLATION_DETAILS`) are written in RM order; nothing is dropped. Three elements are renamed as the XSD names them: `EXTRACT_SPEC.includes_multimedia`, `EXTRACT_VERSION_SPEC.includes_revision_history` and `includes_data`.
- `archetype_node_id` is an XML attribute on every LOCATABLE's element. Containers repeat their element per item without a wrapper; null and empty containers, mandatory ones included, write nothing. A `Hash` repeats its element per entry with the key in an `id` attribute.
- **Root element**: the global element `documents/*.xsd` declare for the type: `composition`, `version` (any VERSION), `items` (any ITEM_STRUCTURE), `extract`, `extract_request` or `versioned_object` (X_VERSIONED_OBJECT and its subtypes); otherwise the bare RM type name in lower case (`ehr_status`, `folder`). The root element always carries `xsi:type`, even where its global element already declares the type, for interoperability: EHRbase and the openEHR conformance fixtures write `<composition ... xsi:type="COMPOSITION">`.
- **xsi:type** is on the root always, and on a nested RM object exactly when its bare type name differs from the type the element declares: the XSD's type where the XSD has the element (so a `DV_QUANTITY` bound of a `DV_INTERVAL`, declared `DV_ORDERED`, carries it, and `ORIGINAL_VERSION.data`, declared `xs:anyType`, always does), else the RM's. A primitive in an `Any` slot carries an XSD built-in type: `xs:string` (also a Character or a string enumeration value), `xs:boolean`, `xs:int` (also an integer enumeration value), `xs:long` or `xs:double`.
- **Values.** Strings are written as held, whitespace included; a carriage return is written as `&#xD;` (and line ends in XML attributes as character references) so XML line-end and attribute normalisation cannot change it. A string, Character, hash key or `archetype_node_id` holding a character XML 1.0 cannot carry (a C0 control other than tab, line feed and carriage return, U+FFFE, U+FFFF or an unpaired surrogate) is an error at its path, never replaced. Temporal values are written exactly as held; Reals use the shortest form that round-trips (NaN and infinities are errors); `Array<Octet>` is base64; enumerations are their RM value. Every value must conform to the RM type its attribute declares, as in JSON.
- The output is UTF-8 without a byte order mark, with an XML declaration and no indentation. Nesting is limited to 256 elements (the root is level 1; every element counts).

### Reading

Reading is strict, so a server can turn every error into a 400 or 422:

- The static type is `T` or the named RM type: the root's `xsi:type`, if present, must conform to it, and is required when it is abstract. The root element's local name is not checked.
- **xsi:type** is a QName resolved against the element's in-scope namespaces. An unprefixed name, or one whose prefix maps to the document's openEHR namespace, names an RM type, resolved exactly like a JSON `_type` (bare generic names close over the slot). A prefix mapping to the XML Schema namespace names a primitive, and only in an `Any` slot (`xs:string`, `xs:boolean`, `xs:int`, `xs:long`, `xs:double`). Anything else is an error.
- **Without xsi:type** an element has the type it declares: the XSD's type where the layout has the element and that type is a concrete RM type the slot accepts (the type the writer omits `xsi:type` for, so reading what was written is exact), otherwise the RM attribute's declared type, which is an error when abstract (so a `DV_QUANTITY.normal_range` bound without `xsi:type` reads as `DV_QUANTITY`). `Any` slots require `xsi:type`.
- **Allowed XML attributes**: namespace declarations and `xsi:type` anywhere, `archetype_node_id` on LOCATABLE elements, `id` on hash entries, and on the root only `xsi:schemaLocation` and `xsi:noNamespaceSchemaLocation`, which are ignored metadata and never resolved.
- Element order is not enforced (JSON ignores property order too); the elements of a container may be interleaved with others and are appended in document order.
- Unknown elements (XSD-only ones such as `DV_PARSABLE.size` and `VERSIONED_OBJECT.versions` included) and unknown XML attributes, elements outside the document's openEHR namespace, a repeated element for a single-valued attribute, non-whitespace text (or CDATA) inside an RM object, child elements inside a primitive, `xsi:nil`, a hash entry without `id` or with a duplicate one, wrong lexical forms, out-of-range numbers, non-finite Reals and unknown enumeration values are errors.
- **Primitives**: strings are the element's text and CDATA concatenated exactly (no trimming); Booleans accept `true`, `false`, `1` and `0`; integers are `[+-]digits`, range-checked for Integer and Integer64; Reals use the invariant culture and must be finite (`INF`, `NaN` and `Infinity` are errors); a Character is exactly one character; base64 ignores XML whitespace. Booleans, numbers and integer enumeration values ignore surrounding XML whitespace, as XSD collapses it; strings, Characters and string enumeration values are taken exactly.
- **Absent attributes**: an absent mandatory container (`CLUSTER.items`, `RESOURCE_DESCRIPTION.original_author`) is read as an empty one, since XML cannot write an empty container; an absent optional container stays null. This keeps JSON -> XML -> JSON byte-equal. An attribute whose CLR property cannot represent absence (`DV_QUANTITY.magnitude`, `DV_INTERVAL.lower_unbounded`) must be present. Other mandatory attributes are not enforced; run `RmValidator.CheckMandatory` on the result.

### Security limits

XML is untrusted input:

- `DtdProcessing.Prohibit` and no `XmlResolver`: a DTD (`<!DOCTYPE`) is refused outright, so no entity can be declared or expanded (no external entities, no billion laughs), and nothing is ever fetched. An undeclared entity reference is malformed. There is no XInclude processing; an `xi:include` element is an element outside the openEHR namespace and is rejected. Comments and processing instructions are skipped.
- **Budgets** (`OpenEhrXmlReaderOptions`), all enforced before the reader builds the node concerned, so the defaults admit every real composition (and the whole CNF corpus) while bounding what a hostile document can make the reader allocate:
  - `MaxDocumentSize` (default 50 MiB): characters for `string` input, checked before parsing; for `Stream` input both the bytes read (counted as the stream is read, so an oversized stream is never buffered) and the decoded characters (the parser's `MaxCharactersInDocument`).
  - `MaxElements` (default 1,000,000): every element, in any namespace.
  - `MaxAttributes` (default 1,000,000): every XML attribute in the document, namespace declarations included. A canonical XML element carries one or two on average.
  - `MaxTextNodes` (default 2,000,000): text, CDATA and whitespace nodes as the parser reports them (an indented document has about one whitespace node per element besides its text).
  - Fixed, not configurable: nesting of 256 elements (the root is level 1) and 64 XML attributes on one element (canonical XML needs at most a handful).
  - Depth, element and attribute counts are checked at each start element, before its attributes are read into the tree; text nodes as they are reached.
- **No global name interning.** The reader builds no LINQ to XML tree and interns no names globally: names are plain strings from a name table of its own per parse (`XmlReaderSettings.NameTable` stays null), so documents with ever-new element, attribute or `xmlns` prefix names cannot grow process memory.
- **Errors quote nothing.** Every error is an `OpenEhrXmlException` (an `XmlException`) whose message is a fixed reason, the `XmlPath` and, where known, the 1-based line and position. Reasons may name registered RM vocabulary (type names, matched attribute names, declared types) but never input text: no unmatched element or attribute names, no values, no unregistered `xsi:type` values, no hash keys. A malformed document, a DTD or an undeclared entity is reported with the one reason "The XML is not well-formed, or uses a DTD or entity reference, which is not allowed" and the parser's line and position (.NET gives none for a prohibited DTD), never with the parser's exception, whose message quotes the input.
- `XmlPath` is `/` for document-level errors (malformed text, budgets), otherwise the element name the writer would use for the static type followed by matched attribute names and 0-based indices: `/composition/content[0]/data/events[1]/time`, `/composition/@archetype_node_id`; hash entries by index, never by key.

The library uses no XML schemas at run time; `System.Xml.Schema` appears only in the tests, which validate the writer's output for every CNF fixture against the vendored XSDs.

### Known divergences from the XSDs

- `EXTRACT.participations` is `PARTICIPATION` in the XSD but `EXTRACT_PARTICIPATION` in RM 1.1.0, which is not an XSD subtype of it. The writer writes `xsi:type="EXTRACT_PARTICIPATION"`, so an EXTRACT with participations cannot validate against the XSD. The reader reads such elements, with or without `xsi:type`, as `EXTRACT_PARTICIPATION`.
- XSD-only elements (`DV_PARSABLE.size`, `VERSIONED_OBJECT.versions` and its subtypes') are not RM attributes: never written, and rejected on read like any unknown element.
- The XSD declares `DV_INTERVAL.lower_included` and `upper_included` optional; the RM holds them as non-nullable Booleans, so the reader requires them, as the JSON reader does.
- **XSD constraints are not checked, and RM validation is not XSD validation.** The reader enforces only the rules listed under [Reading](#reading); it applies no XSD occurrence constraint, facet or pattern. `RmValidator` checks RM rules: `CheckMandatory` reports missing mandatory attributes, containers with fewer elements than their BMM lower bound and null container elements, and `Validate` adds the RM invariants in its catalogue (ISO 8601 lexical forms, identifier syntax, non-empty `DV_TEXT.value`, `CODE_PHRASE.code_string` and similar strings, the `DV_PROPORTION` and `DV_AMOUNT` rules, and so on). Neither the reader nor `RmValidator` checks:
  - ELEMENT's choice of `value` or `null_flavour` (the XSD `xs:choice`, and the RM invariant that `null_flavour` is present exactly when `value` is absent): an ELEMENT with both, or with neither, reads and validates;
  - upper bounds: the XSD's `maxOccurs` and BMM cardinality upper bounds;
  - XSD facets and patterns that no RM invariant duplicates, such as `archetypeNodeId` on `archetype_node_id`, `magnitudeStatus`, `matchString` on `TERM_MAPPING.match`, and `NonEmptyToken` or `NonEmptyString` on values other than those listed above.

  Where XSD conformance itself matters, validate the XML against the vendored schemas; the tests do this for every CNF fixture the writer emits.
- The BASE `Resource.xsd` models the AOM 2 resource types, not RM 1.1.0's `AUTHORED_RESOURCE`, `RESOURCE_DESCRIPTION` or `TRANSLATION_DETAILS`; those are written in RM order with no XSD to validate against.
