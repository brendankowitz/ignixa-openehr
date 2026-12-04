// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Lets <see cref="JsonSerializer"/> read and write every registered RM CLR type (enumerations included) as
/// canonical JSON, by the rules of <see cref="OpenEhrJson"/>, so RM objects can be embedded in other models.
/// Add it to any <see cref="JsonSerializerOptions.Converters"/>, including options over a source-generated
/// <see cref="JsonSerializerContext"/>, or use <see cref="OpenEhrJson.CreateOptions"/>. It uses no reflection.
/// </summary>
/// <remarks>
/// <para>
/// The declared type of the property or element being read is the static type of the canonical JSON value.
/// Errors are <see cref="OpenEhrJsonException"/>s whose <see cref="OpenEhrJsonException.JsonPath"/> is relative
/// to the RM object; System.Text.Json sets <see cref="JsonException.Path"/> to its path in the document. The
/// options' <see cref="JsonSerializerOptions.MaxDepth"/> applies to the whole document, the embedding levels
/// included.
/// </para>
/// <para>
/// One <see cref="JsonConverter{T}"/> of <see cref="object"/> serves every RM type: <see cref="CanConvert"/>
/// claims registered types, and System.Text.Json adapts a converter of a supertype to the requested type
/// itself, so no per-type <c>JsonConverter&lt;T&gt;</c> has to be built with <c>MakeGenericType</c>. It is
/// stateless and thread-safe.
/// </para>
/// </remarks>
public sealed class OpenEhrJsonConverter : JsonConverter<object>
{
    public override bool CanConvert(Type typeToConvert) => RmTypeRegistry.TryGetByClrType(typeToConvert, out _);

    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (!RmTypeRegistry.TryGetByClrType(typeToConvert, out var staticType))
        {
            throw new InvalidOperationException($"{typeToConvert} is not a registered RM type.");
        }

        using var document = JsonDocument.ParseValue(ref reader);
        return RmJsonReader.Read(document.RootElement, staticType);
    }

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        RmJsonWriter.WriteRoot(writer, value);
    }
}