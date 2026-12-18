// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The values the oracle corpus writes as placeholders (<c>{{EHR:EHR01}}</c>, <c>{{COMPOSITION:EHR01/x}}</c>,
/// <c>{{CONTRIBUTION:EHR01/x:v3}}</c>, <c>{{CONTRIBUTION:EHR01:ehr_status:v1}}</c>, <c>{{EHR_STATUS:EHR01}}</c>, <c>{{TIME:...}}</c>, <c>{{SYSTEM_ID}}</c>) because
/// EHRbase generates them, here as the identifiers and times the seeder chose for Ignixa. Expanding a placeholder is the
/// only identity normalization the differential test performs; an unregistered placeholder throws, so a capture that
/// relies on one the seeder does not define fails loudly.
/// </summary>
public sealed partial class OracleIdentities
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal) { ["SYSTEM_ID"] = OracleSeeder.SystemId };

    internal void Register(string placeholder, string value) => _values.Add(placeholder, value);

    /// <summary>Replaces every placeholder in <paramref name="text"/>.</summary>
    /// <exception cref="InvalidOperationException">A placeholder the seeder did not register.</exception>
    public string Expand(string text) =>
        PlaceholderPattern().Replace(
            text,
            match => _values.TryGetValue(match.Groups["name"].Value, out string? value)
                ? value
                : throw new InvalidOperationException($"The oracle placeholder {match.Value} has no seeded value."));

    /// <summary>Replaces every placeholder in the strings of <paramref name="value"/>; placeholders never contain JSON syntax.</summary>
    internal JsonElement Expand(JsonElement value)
    {
        using JsonDocument expanded = JsonDocument.Parse(Expand(value.GetRawText()));
        return expanded.RootElement.Clone();
    }

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}")]
    private static partial Regex PlaceholderPattern();
}
