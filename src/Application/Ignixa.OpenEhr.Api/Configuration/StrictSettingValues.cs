// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Configuration;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Strict readers for the settings the Api reads setting by setting.</summary>
internal static class StrictSettingValues
{
    /// <summary>The setting's value, or null when it has child keys: a single-valued setting with them has the wrong shape.</summary>
    public static string? ScalarValue(IConfigurationSection setting) => setting.GetChildren().Any() ? null : setting.Value;

    /// <summary>
    /// Reads exactly <c>true</c> or <c>false</c> in any case: <see cref="bool.TryParse(string?, out bool)"/> also accepts
    /// surrounding whitespace and trailing NULs.
    /// </summary>
    public static bool TryParseBoolean(string? text, out bool value)
    {
        value = string.Equals(text, bool.TrueString, StringComparison.OrdinalIgnoreCase);

        return value || string.Equals(text, bool.FalseString, StringComparison.OrdinalIgnoreCase);
    }
}
