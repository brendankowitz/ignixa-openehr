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

    /// <summary>
    /// Parses <c>root[::extension]</c>; the root must be a UID. The extension is everything after the first <c>::</c>
    /// (so it may itself contain <c>::</c>) and must be non-empty when present.
    /// </summary>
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

        // The root is checked on its own: joining first and reparsing would let a root containing '::' be split into
        // a different root and extension instead of failing.
        string? error = CheckRoot(root) ?? (extension is null ? null : CheckExtension(extension));
        return error is null
            ? new HierObjectId { Value = extension is null ? root : root + IdentifierSyntax.Separator + extension }
            : throw new FormatException($"Cannot create a HIER_OBJECT_ID: {error}.");
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;

    // The root is everything before the first '::' and the extension everything after it, so an extension may itself
    // contain '::'.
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

        int separator = value.IndexOf(IdentifierSyntax.Separator, StringComparison.Ordinal);
        string root = separator < 0 ? value : value[..separator];
        string? extension = separator < 0 ? null : value[(separator + IdentifierSyntax.Separator.Length)..];
        error = CheckRoot(root) ?? (extension is null ? null : CheckExtension(extension));
        if (error is not null)
        {
            return false;
        }

        components = new Components(root, extension);
        return true;
    }

    private static string? CheckRoot(string root) =>
        IdentifierSyntax.IsUid(root) ? null : $"root '{root}' is not a UID";

    private static string? CheckExtension(string extension) =>
        extension.Length == 0 ? "extension must not be empty when '::' is present" : null;

    private Components ReadComponents() =>
        TryRead(Value, out Components components, out string? error)
            ? components
            : throw new InvalidOperationException($"HIER_OBJECT_ID value is not valid: {error}.");

    private readonly record struct Components(string Root, string? Extension);
}
