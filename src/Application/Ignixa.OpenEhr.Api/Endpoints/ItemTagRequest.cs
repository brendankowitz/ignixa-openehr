// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Reads the wire shape of UPDATE_ITEM_TAG[]; the Application validates the tag values.</summary>
internal static class ItemTagRequest
{
    private static readonly OpenEhrProblem.Invalid InvalidShape = new(["The request body must be an array of UPDATE_ITEM_TAG objects."]);
    private static readonly OpenEhrProblem.Invalid TooMany = new([$"tags: A target has at most {IItemTagStore.MaxTagsPerTarget} tags."]);

    public static OpenEhrResult<IReadOnlyList<ItemTagInput>> Parse(ReadOnlySpan<byte> body)
    {
        var reader = new Utf8JsonReader(body);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            {
                return InvalidShape;
            }

            // Count with a copy of the reader before allocating a row or decoding a value.
            int count = 0;
            Utf8JsonReader counter = reader;
            while (counter.Read() && counter.TokenType != JsonTokenType.EndArray)
            {
                if (++count > IItemTagStore.MaxTagsPerTarget)
                {
                    return TooMany;
                }

                counter.Skip();
            }

            if (counter.TokenType != JsonTokenType.EndArray || counter.Read())
            {
                return InvalidShape;
            }

            var tags = new ItemTagInput[count];
            for (int i = 0; i < tags.Length; i++)
            {
                reader.Read();
                if (ReadTag(ref reader) is not { } tag)
                {
                    return InvalidShape;
                }

                tags[i] = tag;
            }

            return new OpenEhrResult<IReadOnlyList<ItemTagInput>>(tags);
        }
        catch (JsonException)
        {
            return InvalidShape;
        }
    }

    private static ItemTagInput? ReadTag(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return null;
        }

        string? key = null;
        string? value = null;
        string? path = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            try
            {
                string? field = reader.GetString();
                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                {
                    return null;
                }

                switch (field)
                {
                    case "key" when key is null:
                        key = reader.GetString();
                        break;
                    case "value" when value is null:
                        value = reader.GetString();
                        break;
                    case "target_path" when path is null:
                        path = reader.GetString();
                        break;
                    default:
                        return null;
                }
            }
            catch (InvalidOperationException)
            {
                // GetString can fail when an escaped surrogate or UTF-8 byte sequence cannot be decoded.
                return null;
            }
        }

        return key is not null && reader.TokenType == JsonTokenType.EndObject ? new ItemTagInput(key, value, path) : null;
    }
}
