// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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
/// (root-most ancestor first). Null attributes and empty containers are omitted. Temporal values are the
/// lexical strings the objects hold. Reals use the shortest form that round-trips; NaN and infinities are
/// rejected. <c>Array&lt;Octet&gt;</c> is base64; <c>Hash</c> is a JSON object; enumerations are written as
/// their RM value (<c>PROPORTION_KIND</c> as an integer, <c>VIEW_STATUS</c> as a string). An
/// <c>Any</c>-typed attribute is written according to its runtime value.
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
/// JSON <c>null</c> for a property means absent. Mandatory attributes are not enforced; use
/// <c>RmValidator.CheckMandatory</c> on the result. Every error is an <see cref="OpenEhrJsonException"/> whose
/// <see cref="OpenEhrJsonException.JsonPath"/> locates the value; malformed JSON text is reported by
/// System.Text.Json's <see cref="JsonException"/>. Nesting is limited to 256 levels on read and write.
/// </para>
/// <para>All members are thread-safe; no reflection is used except as documented on <see cref="Options"/>.</para>
/// </remarks>
public static class OpenEhrJson
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = RmJson.MaxDepth };

    /// <summary>
    /// Read-only <see cref="JsonSerializerOptions"/> for embedding RM objects in other models (a DTO with a
    /// <c>Composition</c> property): every registered RM CLR type, enumerations included, is written and read
    /// as canonical JSON by the same rules as <see cref="Serialize(object)"/> and <see cref="Deserialize{T}(string)"/>,
    /// with the declared property or element type as the static type. Strings use the same relaxed encoder.
    /// </summary>
    /// <remarks>
    /// The RM objects themselves are handled without reflection. The surrounding model is handled by
    /// System.Text.Json's default reflection-based <see cref="DefaultJsonTypeInfoResolver"/>; to use a source-generated
    /// context or another naming policy, copy the options (<c>new JsonSerializerOptions(OpenEhrJson.Options)</c>)
    /// and change the copy, which keeps the RM converter. Errors in an embedded RM object are
    /// <see cref="OpenEhrJsonException"/>s whose <see cref="OpenEhrJsonException.JsonPath"/> is relative to that
    /// object and whose <see cref="JsonException.Path"/> is the object's path in the containing document.
    /// <see cref="JsonSerializerOptions.MaxDepth"/> is 256, the limit of the standalone methods, and applies to
    /// the whole document: the levels of the containing model count toward it, so an RM object embedded
    /// <c>n</c> levels deep may nest <c>256 - n</c> levels itself.
    /// </remarks>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Writes <paramref name="value"/>, a registered RM object or enumeration value, as canonical JSON.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered in <c>RmTypeRegistry</c>.</exception>
    /// <exception cref="OpenEhrJsonException">A nested value cannot be written (a non-finite Real, a null container element, an unregistered type, or nesting beyond 256 levels).</exception>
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
    /// the writer's own encoder; use <see cref="Options"/>' <see cref="JsonSerializerOptions.Encoder"/> to match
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
    /// <exception cref="OpenEhrJsonException">The JSON does not describe a <typeparamref name="T"/>, or its text is not valid Unicode; the path locates the value (<c>$</c> for a raw unpaired surrogate in a .NET string).</exception>
    /// <exception cref="JsonException">The text is not well-formed JSON, or nests deeper than 256 levels.</exception>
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
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = RmJson.MaxDepth });
        using var document = JsonDocument.ParseValue(ref reader);

        // ParseValue stops after one value; reading on throws for trailing tokens and returns false at the end.
        if (reader.Read())
        {
            throw new JsonException("Unexpected content after the JSON value.");
        }

        return (T)RmJsonReader.Read(document.RootElement, staticType);
    }

    /// <summary>
    /// Reads canonical JSON whose static type is the RM type <paramref name="rmTypeName"/> (<c>COMPOSITION</c>,
    /// <c>ORIGINAL_VERSION</c>, <c>ORIGINAL_VERSION&lt;COMPOSITION&gt;</c>, or an enumeration such as
    /// <c>PROPORTION_KIND</c>); a bare generic name means its default closure.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> or <paramref name="rmTypeName"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="rmTypeName"/> is not registered.</exception>
    /// <exception cref="OpenEhrJsonException">The JSON does not describe a value of that type, or its text is not valid Unicode; the path locates the value (<c>$</c> for a raw unpaired surrogate in <paramref name="json"/>).</exception>
    /// <exception cref="JsonException">The text is not well-formed JSON, or nests deeper than 256 levels.</exception>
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
    /// on a raw unpaired surrogate; that is reported like the reader's own text errors, at the root.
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
    }

    private static RmTypeInfo RegisteredType(Type clrType) =>        RmTypeRegistry.TryGetByClrType(clrType, out var info)
            ? info
            : throw new ArgumentException($"{clrType} is not a registered RM type.", nameof(clrType));

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            MaxDepth = RmJson.MaxDepth,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            Converters = { new RmJsonConverter() },
        };
        options.MakeReadOnly();
        return options;
    }
}
