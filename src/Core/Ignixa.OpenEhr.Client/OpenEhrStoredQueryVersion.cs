// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The version a stored-query PUT assigned, as named by the response's <c>Location</c>. Both properties are null when the
/// response had no <c>Location</c>, or its <c>Location</c> is not this client's own
/// <c>{address}definition/query/{name}/{version}</c> (see <see cref="OpenEhrClient.StoreQueryAsync"/>); the raw
/// <see cref="OpenEhrResponse.Location"/> is still available then.
/// </summary>
public sealed class OpenEhrStoredQueryVersion
{
    private OpenEhrStoredQueryVersion(string? name, string? version)
    {
        Name = name;
        Version = version;
    }

    /// <summary>The qualified query name from <c>Location</c>, or null.</summary>
    public string? Name { get; }

    /// <summary>The concrete version the server assigned, from <c>Location</c>, or null.</summary>
    public string? Version { get; }

    /// <summary>
    /// Reads <paramref name="location"/> as <c>{baseUri}definition/query/{requestedName}/{version}</c>: the same scheme, host and port
    /// and, segment by segment after unescaping, the same path, with nothing but one nonempty version after it and no query or
    /// fragment. A server that put the version somewhere else, or addressed another host, is not this client's own.
    /// </summary>
    internal static OpenEhrStoredQueryVersion FromLocation(Uri? location, Uri baseUri, string requestedName)
    {
        var none = new OpenEhrStoredQueryVersion(null, null);
        if (location is null
            || location.UserInfo.Length > 0
            || location.Query.Length > 0
            || location.Fragment.Length > 0
            || Uri.Compare(location, baseUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return none;
        }

        string[] expected = [.. Unescaped(baseUri.AbsolutePath.TrimEnd('/')), "definition", "query", requestedName];
        string[] actual = Unescaped(location.AbsolutePath);
        if (actual.Length != expected.Length + 1 || !actual.AsSpan(0, expected.Length).SequenceEqual(expected))
        {
            return none;
        }

        string version = actual[^1];
        return version.Length == 0 || version is "." or ".." ? none : new OpenEhrStoredQueryVersion(requestedName, version);
    }

    private static string[] Unescaped(string path) => [.. path.Split('/').Select(Uri.UnescapeDataString)];
}
