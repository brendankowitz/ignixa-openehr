// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A tag to store (<c>UPDATE_ITEM_TAG</c>). The server supplies the target and owner, so only these three members exist.
/// The server decides which keys and values it accepts.
/// </summary>
public sealed class OpenEhrItemTagUpdate
{
    // Utf8JsonWriter would quietly turn an unpaired surrogate into U+FFFD and store a different tag than the caller named.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <param name="key">The tag's key.</param>
    /// <param name="value">The tag's value; omitted from the request when null.</param>
    /// <param name="targetPath">A path within the target; omitted from the request when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="ArgumentException">A string holds an unpaired surrogate, so it has no UTF-8 form. The string is not quoted.</exception>
    public OpenEhrItemTagUpdate(string key, string? value = null, string? targetPath = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = ValidUnicode(key, nameof(key));
        Value = value is null ? null : ValidUnicode(value, nameof(value));
        TargetPath = targetPath is null ? null : ValidUnicode(targetPath, nameof(targetPath));
    }

    public string Key { get; }

    public string? Value { get; }

    public string? TargetPath { get; }

    private static string ValidUnicode(string text, string paramName)
    {
        try
        {
            StrictUtf8.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("The text is not valid Unicode: it holds an unpaired surrogate.", paramName);
        }

        return text;
    }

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
