// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Lets <see cref="JsonSerializer"/> read and write every registered RM CLR type (including enumerations)
/// as canonical JSON through <see cref="RmJsonWriter"/> and <see cref="RmJsonReader"/>.
/// </summary>
/// <remarks>
/// One <see cref="JsonConverter{T}"/> of <see cref="object"/> serves every RM type: <see cref="CanConvert"/>
/// claims registered types, and System.Text.Json adapts a converter of a supertype to the requested type
/// itself, so no per-type <c>JsonConverter&lt;T&gt;</c> has to be built with <c>MakeGenericType</c>. The
/// static type of the property or element being read is the static type of the canonical JSON value.
/// </remarks>
internal sealed class RmJsonConverter : JsonConverter<object>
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

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        RmJsonWriter.WriteRoot(writer, value);
}
