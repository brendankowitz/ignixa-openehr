// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Reads single-valued settings for the options setups that bind setting by setting.</summary>
internal static class ConfigurationSectionExtensions
{
    /// <summary>
    /// Gets the value of a single-valued setting, or <see langword="null"/> when it has none or also has child keys:
    /// configuration keeps a value and children side by side under one key, and binding only the value would silently
    /// drop the children.
    /// </summary>
    public static string? ScalarValue(this IConfigurationSection setting) =>
        setting.GetChildren().Any() ? null : setting.Value;
}
