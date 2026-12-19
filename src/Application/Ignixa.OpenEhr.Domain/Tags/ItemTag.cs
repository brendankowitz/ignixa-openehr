// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tags;

/// <summary>
/// An RM <c>ITEM_TAG</c> as the server holds it, less the target and owner the store attaches (see
/// <see cref="ItemTagRecord"/>): a <see cref="Key"/>, an optional <see cref="Value"/> and an optional
/// <see cref="TargetPath"/> inside the tagged target. Text is kept character for character, so a store must keep
/// non-ASCII characters, surrogate pairs and punctuation (<c>;</c>, <c>,</c>, <c>"</c>, <c>=</c>) exactly.
/// </summary>
/// <remarks>
/// <para>
/// The constructor enforces the RM invariants (the key is not empty and has no leading or trailing whitespace; a value,
/// when set, is not empty) and the server's bounds (the <c>Max...Length</c> constants, in UTF-16 characters); no text may
/// contain a control character, which no header or log line could carry safely. An empty <see cref="TargetPath"/> is
/// refused here: it means "the whole target", which is a null path, and the Application makes that change before it
/// builds a tag.
/// </para>
/// <para>
/// Tags on one target are unique by the (<see cref="Key"/>, <see cref="TargetPath"/>) pair, both compared ordinally.
/// </para>
/// </remarks>
public sealed record ItemTag
{
    /// <summary>The longest <see cref="Key"/>, in characters.</summary>
    public const int MaxKeyLength = 256;

    /// <summary>The longest <see cref="Value"/>, in characters.</summary>
    public const int MaxValueLength = 4096;

    /// <summary>The longest <see cref="TargetPath"/>, in characters.</summary>
    public const int MaxTargetPathLength = 2048;

    /// <summary>Initializes a new instance of the <see cref="ItemTag"/> class.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A text is longer than its bound or contains a control character; <paramref name="key"/> is empty or has leading or
    /// trailing whitespace; or <paramref name="value"/> or <paramref name="targetPath"/> is empty.
    /// </exception>
    public ItemTag(string key, string? value, string? targetPath)
    {
        ArgumentNullException.ThrowIfNull(key);
        Check(key, nameof(key), MaxKeyLength);
        if (char.IsWhiteSpace(key[0]) || char.IsWhiteSpace(key[^1]))
        {
            throw new ArgumentException("The key has leading or trailing whitespace.", nameof(key));
        }

        if (value is not null)
        {
            Check(value, nameof(value), MaxValueLength);
        }

        if (targetPath is not null)
        {
            Check(targetPath, nameof(targetPath), MaxTargetPathLength);
        }

        Key = key;
        Value = value;
        TargetPath = targetPath;
    }

    /// <summary>Gets the key: not empty, no leading or trailing whitespace, at most <see cref="MaxKeyLength"/> characters.</summary>
    public string Key { get; }

    /// <summary>Gets the value, or null when the tag has none; when set, not empty and at most <see cref="MaxValueLength"/> characters.</summary>
    public string? Value { get; }

    /// <summary>
    /// Gets the archetype, AQL or RM path of the tagged item inside the target, or null when the tag is on the whole target;
    /// when set, not empty and at most <see cref="MaxTargetPathLength"/> characters. The store keeps it as text and does
    /// not read it.
    /// </summary>
    public string? TargetPath { get; }

    private static void Check(string text, string parameterName, int maxLength)
    {
        if (text.Length == 0)
        {
            throw new ArgumentException("The text is empty.", parameterName);
        }

        if (text.Length > maxLength)
        {
            throw new ArgumentException($"The text is longer than {maxLength} characters.", parameterName);
        }

        if (text.Any(char.IsControl))
        {
            throw new ArgumentException("The text contains a control character.", parameterName);
        }
    }
}
