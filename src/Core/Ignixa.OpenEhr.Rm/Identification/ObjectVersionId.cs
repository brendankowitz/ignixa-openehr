// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ignixa.OpenEhr.Rm;

public partial class ObjectVersionId
{
    /// <summary>Gets the <c>object_id</c> part of <see cref="ObjectId.Value"/>, a UID.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public string ObjectIdPart => ReadComponents().ObjectId;

    /// <summary>Gets the <c>creating_system_id</c> part of <see cref="ObjectId.Value"/>.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public string CreatingSystemId => ReadComponents().CreatingSystemId;

    /// <summary>Gets the <c>version_tree_id</c> part of <see cref="ObjectId.Value"/> (<c>1</c> or <c>1.2.3</c>).</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public string VersionTreeId => ReadComponents().VersionTreeId;

    /// <summary>Gets the trunk version number, the first segment of <see cref="VersionTreeId"/>.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public int TrunkVersion => ReadComponents().TrunkVersion;

    /// <summary>Gets a value indicating whether the version lies on a branch (<c>trunk.branch.version</c>).</summary>
    /// <exception cref="InvalidOperationException"><see cref="ObjectId.Value"/> is null or malformed.</exception>
    public bool IsBranch => ReadComponents().IsBranch;

    /// <summary>
    /// Parses <c>object_id::creating_system_id::version_tree_id</c>. The object id must be a UID, the system id non-empty
    /// without whitespace, control characters, <c>/</c>, <c>?</c> or <c>#</c>, that neither contains <c>::</c> nor starts
    /// or ends with <c>:</c>, and the version tree id <c>trunk</c> or <c>trunk.branch.version</c> of positive integers
    /// without leading zeros. A valid id is not necessarily safe to place raw in a URI or header; encode it for that context.
    /// </summary>
    /// <remarks>
    /// This is the canonical form a server issues, stricter than the BASE lexical form <see cref="RmValidator.Validate"/>
    /// checks for a <c>VERSION_TREE_ID</c> (<see cref="RmValidationRules.VersionTreeIdValue"/>): version tree components here
    /// have no leading zeros and fit an <see cref="int"/>, so <c>2.01.1</c> or <c>2.2147483648.1</c> pass validation but not
    /// this parser.
    /// </remarks>
    /// <exception cref="FormatException"><paramref name="s"/> is malformed; the message names the input and failing part.</exception>
    public static ObjectVersionId Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryRead(s, out _, out string? error)
            ? new ObjectVersionId { Value = s }
            : throw new FormatException($"'{s}' is not a valid OBJECT_VERSION_ID: {error}.");
    }

    /// <summary>Parses <paramref name="s"/> as <see cref="Parse(string)"/> does, returning false instead of throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, [NotNullWhen(true)] out ObjectVersionId? id)
    {
        id = TryRead(s, out _, out _) ? new ObjectVersionId { Value = s } : null;
        return id is not null;
    }

    /// <summary>Creates the trunk version <paramref name="trunkVersion"/> of an object.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="trunkVersion"/> is less than 1.</exception>
    /// <exception cref="FormatException"><paramref name="objectId"/> or <paramref name="creatingSystemId"/> is invalid.</exception>
    public static ObjectVersionId Create(string objectId, string creatingSystemId, int trunkVersion)
    {
        ArgumentNullException.ThrowIfNull(objectId);
        ArgumentNullException.ThrowIfNull(creatingSystemId);
        ArgumentOutOfRangeException.ThrowIfLessThan(trunkVersion, 1);

        // Each part is checked on its own: joining first and reparsing would let a part containing '::' change the
        // components instead of failing.
        string? error = CheckObjectId(objectId) ?? CheckCreatingSystemId(creatingSystemId);
        return error is null
            ? new ObjectVersionId
            {
                Value = string.Join(
                    UidSyntax.Separator, objectId, creatingSystemId, trunkVersion.ToString(CultureInfo.InvariantCulture)),
            }
            : throw new FormatException($"Cannot create an OBJECT_VERSION_ID: {error}.");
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
        if (parts.Length != 3)
        {
            error = "expected exactly two '::' separators (object_id::creating_system_id::version_tree_id)";
            return false;
        }

        (string objectId, string system, string tree) = (parts[0], parts[1], parts[2]);
        error = CheckObjectId(objectId) ?? CheckCreatingSystemId(system);
        if (error is not null)
        {
            return false;
        }

        if (!TryReadVersionTree(tree, out int trunk, out bool isBranch))
        {
            error = $"version_tree_id '{tree}' must be trunk or trunk.branch.version of positive integers without leading zeros";
            return false;
        }

        components = new Components(objectId, system, tree, trunk, isBranch);
        error = null;
        return true;
    }

    private static string? CheckObjectId(string objectId) =>
        UidSyntax.IsValid(objectId) ? null : $"object_id '{objectId}' is not a UID";

    // A leading or trailing ':' would merge with the '::' separator and move the boundary on reparse, so it cannot round-trip.
    // Control characters and '/', '?' and '#' are rejected to rule out the most obvious path, query and header splitting.
    // That does not make a valid id safe to interpolate raw: other characters (for example '%', '"', non-ASCII) may still
    // need URI encoding or be invalid in a quoted ETag, so callers must format and encode the id for their HTTP context.
    private static string? CheckCreatingSystemId(string system) =>
        system.Length == 0
            || system.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '?' or '#')
            || system.Contains(UidSyntax.Separator, StringComparison.Ordinal)
            || system[0] == ':'
            || system[^1] == ':'
            ? $"creating_system_id '{system}' must be non-empty, without whitespace, control characters, '/', '?', '#' or '::', "
                + "and must not start or end with ':'"
            : null;

    private static bool TryReadVersionTree(string tree, out int trunk, out bool isBranch)
    {
        string[] segments = tree.Split('.');
        isBranch = segments.Length == 3;
        trunk = 0;
        return segments.Length is 1 or 3
            && segments.All(IsPositiveInteger)
            && int.TryParse(segments[0], NumberStyles.None, CultureInfo.InvariantCulture, out trunk);
    }

    // No sign, no leading zero, and small enough for an int, so every accepted segment reads back as an int.
    private static bool IsPositiveInteger(string segment) =>
        segment.Length > 0
        && segment[0] is >= '1' and <= '9'
        && segment.All(char.IsAsciiDigit)
        && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private Components ReadComponents() =>
        TryRead(Value, out Components components, out string? error)
            ? components
            : throw new InvalidOperationException($"OBJECT_VERSION_ID value is not valid: {error}.");

    private readonly record struct Components(
        string ObjectId,
        string CreatingSystemId,
        string VersionTreeId,
        int TrunkVersion,
        bool IsBranch);
}
