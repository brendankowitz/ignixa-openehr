// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

public partial class HierObjectId
{
    /// <summary>Gets the root part of <see cref="ObjectId.Value"/>, a UID.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public string Root => ReadComponents().Root;

    /// <summary>Gets the extension part of <see cref="ObjectId.Value"/>, or null when the value has no <c>::</c>.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public string? Extension => ReadComponents().Extension;

    /// <summary>Parses <c>root[::extension]</c>; the root must be a UID and a present extension non-empty.</summary>
    /// <exception cref="FormatException"><paramref name="s"/> is malformed; the message names the input and failing part.</exception>
    public static HierObjectId Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryRead(s, out _, out string? error)
            ? new HierObjectId { Value = s }
            : throw new FormatException($"'{s}' is not a valid HIER_OBJECT_ID: {error}.");
    }

    /// <summary>Parses <paramref name="s"/> as <see cref="Parse(string)"/> does, returning false instead of throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, [NotNullWhen(true)] out HierObjectId? id)
    {
        id = TryRead(s, out _, out _) ? new HierObjectId { Value = s } : null;
        return id is not null;
    }

    /// <summary>Creates an id from <paramref name="root"/> and an optional <paramref name="extension"/>.</summary>
    /// <exception cref="FormatException"><paramref name="root"/> is not a UID, or <paramref name="extension"/> is empty.</exception>
    public static HierObjectId Create(string root, string? extension = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Parse(extension is null ? root : root + UidSyntax.Separator + extension);
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;

    private static bool TryRead(
        [NotNullWhen(true)] string? value,
        out Components components,
        [NotNullWhen(false)] out string? error)
    {
        components = default;
        if (value is null)
        {
            error = "the value is not set";
            return false;
        }

        string[] parts = value.Split(UidSyntax.Separator);
        if (parts.Length > 2)
        {
            error = "expected at most one '::' separator (root::extension)";
        }
        else if (!UidSyntax.IsValid(parts[0]))
        {
            error = $"root '{parts[0]}' is not a UID";
        }
        else if (parts.Length == 2 && parts[1].Length == 0)
        {
            error = "extension must not be empty when '::' is present";
        }
        else
        {
            components = new Components(parts[0], parts.Length == 2 ? parts[1] : null);
            error = null;
            return true;
        }

        return false;
    }

    private Components ReadComponents() =>
        TryRead(Value, out Components components, out string? error)
            ? components
            : throw new InvalidOperationException($"HIER_OBJECT_ID value is not valid: {error}.");

    private readonly record struct Components(string Root, string? Extension);
}
