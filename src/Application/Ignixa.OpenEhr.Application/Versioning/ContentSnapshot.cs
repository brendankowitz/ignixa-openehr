// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Deep copies of request content and audit parts. The server fills in parts of what it commits (the version uid, a
/// default subject), and it must do so on its own copy: the caller's object is never changed, whether the commit
/// succeeds or not, and one object passed for two versions (or as several audits) becomes independent ones. Also the
/// reportable form of the paths at which copying or validating content fails, which must not carry the content's data.
/// </summary>
internal static partial class ContentSnapshot
{
    // The validator writes a Hash entry as the attribute followed by its key; these are the names that can precede one.
    private static readonly FrozenSet<string> HashAttributes = RmTypeRegistry.All
        .SelectMany(type => type.Attributes)
        .Where(attribute => attribute.ContainerType == "Hash")
        .Select(attribute => attribute.Name)
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Copies the RM object <paramref name="value"/> through its canonical JSON form.</summary>
    /// <exception cref="OpenEhrJsonException">The value has no canonical JSON form (it could not be stored either).</exception>
    public static T Of<T>(T value)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return OpenEhrJson.Deserialize<T>(OpenEhrJson.Serialize(value));
    }

    /// <summary>
    /// Returns the part of a serializer's JSON path that is safe to report: the leading run of attribute names and list
    /// indices. A Hash entry adds its key (<c>['key']</c>), which is data, so the path stops before it.
    /// </summary>
    public static string SafeJsonPath(string jsonPath)
    {
        ArgumentNullException.ThrowIfNull(jsonPath);
        Match names = SafeJsonPathPrefix().Match(jsonPath);
        return names.Success ? names.Value : "$";
    }

    /// <summary>
    /// Returns the part of an <see cref="RmValidator"/> issue path that is safe to report: the leading run of attribute
    /// names and list indices. The validator writes a Hash entry's key unquoted after the attribute (<c>/author[key]</c>),
    /// so a key cannot be told from an index, or from further segments, by its text; the path therefore stops before the
    /// bracket that follows any attribute named as a Hash in some RM type (an attribute of that name that is a list in
    /// another type loses its index, which is safe). Anything outside the names-and-indices grammar ends the path too, so
    /// an unexpected form is cut short rather than reported.
    /// </summary>
    public static string SafeRmPath(string rmPath)
    {
        ArgumentNullException.ThrowIfNull(rmPath);
        int end = 0;
        for (Match segment = RmPathSegment().Match(rmPath); segment.Success; segment = segment.NextMatch())
        {
            end = segment.Index + segment.Length;
            bool keyFollows = end < rmPath.Length && rmPath[end] == '[';
            if (keyFollows && segment.Groups["attribute"] is { Success: true } attribute && HashAttributes.Contains(attribute.Value))
            {
                break;
            }
        }

        return end == 0 ? "/" : rmPath[..end];
    }

    [GeneratedRegex(@"^\$(?:\.[A-Za-z_][A-Za-z0-9_]*|\[[0-9]+\])*", RegexOptions.CultureInvariant)]
    private static partial Regex SafeJsonPathPrefix();

    // \G keeps the segments contiguous from the start: matching stops at the first text that is not one.
    [GeneratedRegex(@"\G(?:/(?<attribute>[a-z_][a-z0-9_]*)|\[[0-9]+\])", RegexOptions.CultureInvariant)]
    private static partial Regex RmPathSegment();
}
