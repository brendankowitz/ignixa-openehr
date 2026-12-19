// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A tag to store (<c>UPDATE_ITEM_TAG</c>). The server supplies the target and owner, so only these three members exist.
/// The server decides which keys and values it accepts.
/// </summary>
public sealed class OpenEhrItemTagUpdate
{
    /// <param name="key">The tag's key.</param>
    /// <param name="value">The tag's value; omitted from the request when null.</param>
    /// <param name="targetPath">A path within the target; omitted from the request when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="ArgumentException">A string holds an unpaired surrogate, so it has no UTF-8 form. The string is not quoted.</exception>
    public OpenEhrItemTagUpdate(string key, string? value = null, string? targetPath = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = Utf8Text.RequireValid(key, nameof(key));
        Value = value is null ? null : Utf8Text.RequireValid(value, nameof(value));
        TargetPath = targetPath is null ? null : Utf8Text.RequireValid(targetPath, nameof(targetPath));
    }

    /// <summary>The tag's key.</summary>
    public string Key { get; }

    /// <summary>The tag's value, or null when the tag has none.</summary>
    public string? Value { get; }

    /// <summary>A path within the target, or null when the tag applies to the whole target.</summary>
    public string? TargetPath { get; }

    // The server refuses a null member, so an unset one is left out rather than written as null.
    internal void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("key", Key);
        if (Value is not null)
        {
            writer.WriteString("value", Value);
        }

        if (TargetPath is not null)
        {
            writer.WriteString("target_path", TargetPath);
        }

        writer.WriteEndObject();
    }
}
