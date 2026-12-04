// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// openEHR canonical JSON (contract C-JSON@1) for the RM types in <c>Ignixa.OpenEhr.Rm</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Writing.</b> Every RM object is a JSON object whose first property is <c>_type</c>, the bare RM type
/// name (<c>DV_INTERVAL</c>, <c>HISTORY</c>, <c>POINT_EVENT</c>), followed by its attributes in RM order
/// (root-most ancestor first). Null attributes and empty optional containers are omitted; an empty mandatory
/// container (<c>CLUSTER.items</c>, <c>RESOURCE_DESCRIPTION.original_author</c>) is written as <c>[]</c> or <c>{}</c>, since
/// omitting it would turn a valid value into a missing mandatory attribute on read-back. Temporal values are the
/// lexical strings the objects hold. Reals use the shortest form that round-trips (in an <c>object</c>-typed slot an
/// integral Real keeps a fraction, <c>1.0</c>, so it reads back as a <see cref="double"/>); NaN and infinities are
/// rejected. <c>Array&lt;Octet&gt;</c> is base64; <c>Hash</c> is a JSON object; enumerations are written as
/// their RM value (<c>PROPORTION_KIND</c> as an integer, <c>VIEW_STATUS</c> as a string). An
/// <c>Any</c>-typed attribute is written according to its runtime value. Every value must conform to the RM type its
/// attribute declares, read through the same logical types as the reader (the bounds of <c>DV_QUANTITY.normal_range</c>
/// must be <c>DV_QUANTITY</c>, though the CLR property is a <c>DvInterval&lt;DvOrdered&gt;</c>), so whatever is written,
/// the reader accepts.
/// </para>
/// <para>
/// Strings are escaped with <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/>: only what JSON
/// itself requires (quotes, backslashes, control characters) is escaped, so non-ASCII text and characters
/// such as <c>+</c>, <c>&lt;</c> or <c>&amp;</c> are written as they are held. The default encoder would
/// write <c>+05:30</c> as <c>\u002B05:30</c> and <c>é</c> as <c>\u00E9</c>; that is equivalent JSON but not
/// what other openEHR systems emit. The output is a JSON document, not HTML: embed it in HTML or script
/// only after encoding it for that context.
/// </para>
/// <para>
/// <b>Reading</b> is strict. <c>_type</c> may appear anywhere in an object and must name a registered RM
/// type that conforms to the slot it fills; bare generic names are closed from the slot (a
/// <c>DV_INTERVAL</c> under <c>DV_QUANTITY.normal_range</c> is <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>). A missing
/// <c>_type</c> means the slot's static type, and is an error when that type is abstract. Unknown properties,
/// duplicate properties, wrong JSON kinds, out-of-range numbers, null container elements and unknown
/// enumeration values are errors.
/// JSON <c>null</c> for a property means absent. Mandatory attributes are not enforced (use
/// <c>RmValidator.CheckMandatory</c> on the result), with one exception: an attribute whose CLR property cannot
/// represent absence (a non-nullable value type such as <c>DV_QUANTITY.magnitude</c> or <c>DV_BOOLEAN.value</c>) must be
/// present and non-null, because the CLR default (0, false) would be indistinguishable from a real value. Every input error, malformed JSON text included, is an
/// <see cref="OpenEhrJsonException"/> whose <see cref="OpenEhrJsonException.JsonPath"/> locates the value
/// (<c>$</c> for a syntax error, which also carries its line and byte position), so callers such as REST
/// endpoints handle that one type. Nesting is limited to 256 levels on read and write.
/// </para>
/// <para>
/// All members are thread-safe. Reading and writing use no reflection; only the <see cref="Options"/>
/// convenience serializes the surrounding model by reflection, and is annotated accordingly.
/// </para>
/// </remarks>
public static class OpenEhrJson
{
    private const string ReflectionOptionsMessage =
        "OpenEhrJson.Options serializes the model around RM objects with the reflection-based DefaultJsonTypeInfoResolver. "
        + "In trimmed or native AOT applications use OpenEhrJson.CreateOptions with a source-generated JsonSerializerContext, "
        + "or add OpenEhrJson.Converter to your own options.";

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = RmJson.MaxDepth };
    private static JsonSerializerOptions? _options;

    /// <summary>
    /// The converter that embeds RM objects in other models: add it to any <see cref="JsonSerializerOptions"/>,
    /// including options over a source-generated <see cref="JsonSerializerContext"/>. See <see cref="OpenEhrJsonConverter"/>.
    /// </summary>
    public static OpenEhrJsonConverter Converter { get; } = new();

    /// <summary>
    /// Convenience read-only <see cref="JsonSerializerOptions"/> for embedding RM objects in models serialized by
    /// reflection: <see cref="CreateOptions"/> over System.Text.Json's <see cref="DefaultJsonTypeInfoResolver"/>,
    /// created on first use. Copy it (<c>new JsonSerializerOptions(OpenEhrJson.Options)</c>) to change the naming
    /// policy; the copy keeps the RM converter.
    /// </summary>
    /// <remarks>
    /// The RM objects themselves are handled without reflection; only the surrounding model is not, hence the
    /// trimming and AOT annotations. The standalone <c>Serialize</c> and <c>Deserialize</c> methods never touch it.
    /// </remarks>
    public static JsonSerializerOptions Options
    {
        [RequiresUnreferencedCode(ReflectionOptionsMessage)]
        [RequiresDynamicCode(ReflectionOptionsMessage)]
        get
        {
            if (_options is null)
            {
                // Racing threads may each build one; CompareExchange publishes exactly one, so every caller sees the same instance.
                Interlocked.CompareExchange(ref _options, CreateOptions(new DefaultJsonTypeInfoResolver()), null);
            }

            return _options;
        }
    }

    /// <summary>
    /// Creates read-only <see cref="JsonSerializerOptions"/> for embedding RM objects (a DTO with a <c>Composition</c>
    /// property): <paramref name="typeInfoResolver"/> describes the surrounding model (a source-generated
    /// <see cref="JsonSerializerContext"/> keeps the whole path trimming- and AOT-safe) and <see cref="Converter"/>
    /// reads and writes every registered RM CLR type by the rules of <see cref="Serialize(object)"/> and
    /// <see cref="Deserialize{T}(string)"/>, with the declared property or element type as the static type.
    /// </summary>
    /// <remarks>
    /// Strings use the same relaxed encoder. <see cref="JsonSerializerOptions.MaxDepth"/> is 256, the limit of the
    /// standalone methods, and applies to the whole document: the levels of the containing model count toward it,
    /// so an RM object embedded <c>n</c> levels deep may nest <c>256 - n</c> levels itself. Errors in an embedded RM
    /// object are <see cref="OpenEhrJsonException"/>s whose <see cref="OpenEhrJsonException.JsonPath"/> is relative to
    /// that object and whose <see cref="JsonException.Path"/> is the object's path in the containing document.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfoResolver"/> is null.</exception>
    public static JsonSerializerOptions CreateOptions(IJsonTypeInfoResolver typeInfoResolver)
    {
        ArgumentNullException.ThrowIfNull(typeInfoResolver);
        var options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            MaxDepth = RmJson.MaxDepth,
            TypeInfoResolver = typeInfoResolver,
            Converters = { Converter },
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>Writes <paramref name="value"/>, a registered RM object or enumeration value, as canonical JSON.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered in <c>RmTypeRegistry</c>.</exception>
    /// <exception cref="OpenEhrJsonException">A nested value cannot be written (a value that does not conform to the RM type its attribute declares, a non-finite Real, a string, Character or hash key with an unpaired surrogate, a null container element, an unregistered type, or nesting beyond 256 levels).</exception>
    public static string Serialize(object value) => Encoding.UTF8.GetString(SerializeToUtf8Bytes(value));

    /// <inheritdoc cref="Serialize(object)"/>
    public static byte[] SerializeToUtf8Bytes(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            RmJsonWriter.WriteRoot(writer, value);
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Writes <paramref name="value"/> to <paramref name="writer"/> as one JSON value. String escaping follows
    /// the writer's own encoder; use <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/> to match
    /// <see cref="Serialize(object)"/>. The 256-level limit counts from the writer's current depth.
    /// </summary>
    /// <inheritdoc cref="Serialize(object)"/>
    public static void Serialize(Utf8JsonWriter writer, object value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        RmJsonWriter.WriteRoot(writer, value);
    }

    /// <summary>
    /// Reads canonical JSON whose static type is <typeparamref name="T"/>: the root <c>_type</c>, if present,
    /// must conform to it, and is required when <typeparamref name="T"/> is abstract.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not a registered RM type.</exception>
    /// <exception cref="OpenEhrJsonException">
    /// The input is not canonical JSON for a <typeparamref name="T"/>: the path locates the value. Malformed JSON text,
    /// nesting deeper than 256 levels and text that is not valid Unicode are reported at <c>$</c> (or the parser's
    /// path), with <see cref="JsonException.LineNumber"/> and <see cref="JsonException.BytePositionInLine"/> where known.
    /// </exception>
    public static T Deserialize<T>(string json)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(json);
        var staticType = RegisteredType(typeof(T));
        using var document = ParseDocument(json);
        return (T)RmJsonReader.Read(document.RootElement, staticType);
    }

    /// <inheritdoc cref="Deserialize{T}(string)"/>
    public static T Deserialize<T>(ReadOnlySpan<byte> utf8Json)
        where T : class
    {
        var staticType = RegisteredType(typeof(T));
        using var document = ParseDocument(utf8Json);
        return (T)RmJsonReader.Read(document.RootElement, staticType);
    }

    /// <summary>
    /// Reads canonical JSON whose static type is the RM type <paramref name="rmTypeName"/> (<c>COMPOSITION</c>,
    /// <c>ORIGINAL_VERSION</c>, <c>ORIGINAL_VERSION&lt;COMPOSITION&gt;</c>, or an enumeration such as
    /// <c>PROPORTION_KIND</c>); a bare generic name means its default closure.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> or <paramref name="rmTypeName"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="rmTypeName"/> is not registered.</exception>
    /// <exception cref="OpenEhrJsonException">
    /// The input is not canonical JSON for that type: the path locates the value. Malformed JSON text, nesting deeper
    /// than 256 levels and text that is not valid Unicode are reported at <c>$</c> (or the parser's path), with
    /// <see cref="JsonException.LineNumber"/> and <see cref="JsonException.BytePositionInLine"/> where known.
    /// </exception>
    public static object Deserialize(string json, string rmTypeName)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(rmTypeName);
        if (!RmTypeRegistry.TryGet(rmTypeName, out var staticType))
        {
            throw new ArgumentException($"RM type '{rmTypeName}' is not registered.", nameof(rmTypeName));
        }

        using var document = ParseDocument(json);
        return RmJsonReader.Read(document.RootElement, staticType);
    }

    /// <summary>
    /// Parses a .NET string. It is transcoded to UTF-8 first, which fails with <see cref="ArgumentException"/>
    /// on a raw unpaired surrogate; that is reported like the reader's own text errors, at the root. Syntax
    /// errors are reported by <see cref="Malformed"/>.
    /// </summary>
    private static JsonDocument ParseDocument(string json)
    {
        try
        {
            return JsonDocument.Parse(json, DocumentOptions);
        }
        catch (ArgumentException ex)
        {
            throw new OpenEhrJsonException("The JSON text is not valid Unicode (an unpaired surrogate)", RmJsonPath.Root.ToString(), ex);
        }
        catch (JsonException ex)
        {
            throw Malformed(ex);
        }
    }

    /// <summary>Parses exactly one UTF-8 JSON value; trailing content and syntax errors are reported by <see cref="Malformed"/>.</summary>
    private static JsonDocument ParseDocument(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = RmJson.MaxDepth });
        JsonDocument? document = null;
        try
        {
            document = JsonDocument.ParseValue(ref reader);

            // ParseValue stops after one value; reading on throws for trailing tokens and returns false at the end.
            return !reader.Read()
                ? document
                : throw new OpenEhrJsonException("Unexpected content after the JSON value", RmJsonPath.Root.ToString());
        }
        catch (JsonException ex)
        {
            document?.Dispose();
            throw ex as OpenEhrJsonException ?? Malformed(ex);
        }
    }

    /// <summary>
    /// A System.Text.Json syntax (or depth) error as an <see cref="OpenEhrJsonException"/>, so the standalone APIs
    /// report every input error as one type: at the parser's path (<c>$</c> when it has none), keeping its line,
    /// byte position and the original as the inner exception.
    /// </summary>
    private static OpenEhrJsonException Malformed(JsonException syntaxError)
    {
        // System.Text.Json appends " LineNumber: n | BytePositionInLine: m." itself; the new message re-appends it.
        var detail = syntaxError.Message;
        var location = detail.IndexOf(" LineNumber:", StringComparison.Ordinal);
        detail = (location >= 0 ? detail[..location] : detail).TrimEnd(' ', '.');
        return new OpenEhrJsonException(
            $"Malformed JSON: {detail}",
            syntaxError.Path ?? RmJsonPath.Root.ToString(),
            syntaxError.LineNumber,
            syntaxError.BytePositionInLine,
            syntaxError);
    }

    private static RmTypeInfo RegisteredType(Type clrType) =>
        RmTypeRegistry.TryGetByClrType(clrType, out var info)
            ? info
            : throw new ArgumentException($"{clrType} is not a registered RM type.", nameof(clrType));
}
