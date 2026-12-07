// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Deep copies of request content and audit parts. The server fills in parts of what it commits (the version uid, a
/// default subject), and it must do so on its own copy: the caller's object is never changed, whether the commit
/// succeeds or not, and one object passed for two versions (or as several audits) becomes independent ones.
/// </summary>
internal static partial class ContentSnapshot
{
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

    [GeneratedRegex(@"^\$(?:\.[A-Za-z_][A-Za-z0-9_]*|\[[0-9]+\])*", RegexOptions.CultureInvariant)]
    private static partial Regex SafeJsonPathPrefix();
}
