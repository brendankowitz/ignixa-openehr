// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Unicode;

namespace Ignixa.OpenEhr.Domain.Aql;

/// <summary>
/// A result cell that is a whole canonical JSON object, kept as its UTF-8 text and never as a parsed document: number
/// lexemes, string escapes, whitespace, member order and duplicate names are returned exactly as given.
/// </summary>
/// <remarks>
/// An instance is immutable and holds a private copy of its text, which it only ever writes out. The text is known to be
/// one JSON object of at most <see cref="MaxDepth"/> levels in valid UTF-8. An escape of an unpaired surrogate, such as
/// <c>"\ud800"</c>, is legal JSON text and is kept, although a reader cannot decode that string.
/// </remarks>
public sealed class AqlJsonObject
{
    /// <summary>The deepest nesting of objects and arrays, the object itself included, as in canonical storage.</summary>
    public const int MaxDepth = 256;

    private readonly byte[] _utf8;

    private AqlJsonObject(byte[] utf8) => _utf8 = utf8;

    /// <summary>The size of the text in bytes.</summary>
    public int Utf8Length => _utf8.Length;

    /// <summary>Copies and validates <paramref name="utf8Json"/>, allocating its size and nothing per token.</summary>
    /// <exception cref="InvalidDataException">The text is not one such object. The message holds none of it.</exception>
    public static AqlJsonObject Create(ReadOnlySpan<byte> utf8Json)
    {
        // The copy is validated, not the caller's buffer, which another thread could change in between.
        byte[] utf8 = utf8Json.ToArray();

        return IsObject(utf8)
            ? new AqlJsonObject(utf8)
            : throw new InvalidDataException("The value is not one JSON object in UTF-8 with at most 256 levels.");
    }

    /// <summary>Writes the object as the writer's next value, with its text unchanged whatever the writer's options are.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteRawValue(_utf8, skipInputValidation: true);
    }

    private static bool IsObject(byte[] utf8)
    {
        // The JSON reader does not check the encoding of the strings it passes over.
        if (!Utf8.IsValid(utf8))
        {
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = MaxDepth });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read())
            {
            }

            return true;
        }
        catch (JsonException)
        {
            // Not kept as the inner exception: its message can quote the text.
            return false;
        }
    }
}
