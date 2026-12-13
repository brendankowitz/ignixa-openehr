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
/// Only the serializer traverses caller-owned containers, locating a failure by declared attribute names and list indices; the
/// validator is run on the copy alone (see <see cref="SafeRmPath"/>).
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
    /// <remarks>
    /// The serializer writes an attribute as a JSON object only when the RM declares it a Hash, so a caller's list that
    /// also implements <see cref="System.Collections.IDictionary"/> is written, and located, as a list; the copy holds
    /// only the reader's own <see cref="List{T}"/> and <see cref="Dictionary{TKey, TValue}"/> containers.
    /// </remarks>
    /// <exception cref="OpenEhrJsonException">The value has no canonical JSON form (it could not be stored either).</exception>
    public static T Of<T>(T value)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return OpenEhrJson.Deserialize<T>(OpenEhrJson.Serialize(value));
    }

    /// <summary>
    /// Returns the part of a serializer's JSON path that is safe to report, in the form of the validator's paths
    /// (<c>$.content[0].name</c> becomes <c>/content[0]/name</c>, and <c>$</c> becomes <c>/</c>): the leading run of
    /// attribute names and list indices. A Hash entry adds its key (<c>['key']</c>), which is data, so the path stops
    /// before it.
    /// </summary>
    public static string SafeJsonPath(string jsonPath)
    {
        ArgumentNullException.ThrowIfNull(jsonPath);
        string names = SafeJsonPathPrefix().Match(jsonPath).Value;
        return names.Length <= 1 ? "/" : names[1..].Replace('.', '/');
    }

    /// <summary>
    /// Returns the part of an <see cref="RmValidator"/> issue path that is safe to report: the leading run of attribute
    /// names and list indices. The validator writes a dictionary entry's key unquoted after the attribute
    /// (<c>/author[key]</c>), so a key cannot be told from an index, or from further segments, by its text. It decides
    /// by the runtime container, so it must only be given objects whose containers are the reader's own, as in a copy
    /// made by <see cref="Of{T}"/>, where exactly the attributes the RM declares as a Hash hold dictionaries; the path
    /// therefore stops before the bracket that follows any attribute named as a Hash in some RM type (an attribute of
    /// that name that is a list in another type loses its index, which is safe). Anything outside the names-and-indices
    /// grammar ends the path too, so an unexpected form is cut short rather than reported.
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
