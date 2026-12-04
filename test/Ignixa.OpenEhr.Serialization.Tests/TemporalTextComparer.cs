// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Checks that every temporal value the serializer wrote is the exact text the fixture held (ADR 2612
/// decision 2: temporal values are lexical strings, never reformatted).
/// </summary>
/// <remarks>
/// The output tree is walked, because the writer always emits <c>_type</c> and a fixture may have omitted it.
/// At every object typed <c>DV_DATE</c>, <c>DV_TIME</c>, <c>DV_DATE_TIME</c> or <c>DV_DURATION</c> (which
/// includes <c>time</c>, <c>origin</c>, <c>start_time</c>, <c>end_time</c> and the bounds of temporal
/// intervals, all of which are such objects) the raw token text of <c>value</c> in the input and in the output
/// must be identical, escapes included. Raw token text, not the decoded string, is compared so that an
/// escaping difference such as <c>+</c> written as <c>\u002B</c> shows up. Run it after
/// <see cref="SemanticJsonComparer"/> has established that the trees match.
/// </remarks>
internal static class TemporalTextComparer
{
    private static readonly HashSet<string> TemporalTypes = ["DV_DATE", "DV_TIME", "DV_DATE_TIME", "DV_DURATION"];

    public static TemporalTextComparison Compare(JsonElement input, JsonElement output)
    {
        var compared = 0;
        var difference = Walk(input, output, "$", ref compared);
        return new TemporalTextComparison(difference, compared);
    }

    private static string? Walk(JsonElement input, JsonElement output, string path, ref int compared)
    {
        switch (output.ValueKind)
        {
            case JsonValueKind.Object:
                return WalkObject(input, output, path, ref compared);
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in output.EnumerateArray())
                {
                    var difference = Walk(input[index], item, $"{path}[{index}]", ref compared);
                    if (difference is not null)
                    {
                        return difference;
                    }

                    index++;
                }

                return null;
            default:
                return null;
        }
    }

    private static string? WalkObject(JsonElement input, JsonElement output, string path, ref int compared)
    {
        if (output.TryGetProperty("_type", out var type)
            && type.ValueKind == JsonValueKind.String
            && TemporalTypes.Contains(type.GetString()!)
            && output.TryGetProperty("value", out var outputValue))
        {
            compared++;
            if (!input.TryGetProperty("value", out var inputValue) || inputValue.GetRawText() != outputValue.GetRawText())
            {
                return $"{path}.value: input text {(input.TryGetProperty("value", out var missing) ? missing.GetRawText() : "(none)")} but the output has {outputValue.GetRawText()}";
            }
        }

        foreach (var property in output.EnumerateObject())
        {
            if (!input.TryGetProperty(property.Name, out var inputProperty))
            {
                continue;
            }

            var difference = Walk(inputProperty, property.Value, $"{path}.{property.Name}", ref compared);
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }
}
