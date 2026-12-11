// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The reference namespace of one Bundle's entries (a nested Bundle has its own). It knows each entry by what it
/// claims, with the writer's identity rules so both directions agree on what a fullUrl means:
/// <list type="bullet">
/// <item>A fullUrl, by its <see cref="ReferenceIdentity.Key"/> (the <see cref="UriIdentity"/> canonical form, a
/// <c>urn:uuid</c> GUID in lower case), when it is valid by <see cref="BundleFullUrl.IsValid"/> and a RESTful one names
/// the entry's own type and id. Otherwise it is reported, and the entry is read but is never a reference target.</item>
/// <item>The entry's <c>Type/id</c> when it has no REST base (no fullUrl, or a URN).</item>
/// </list>
/// An entry whose resource was not read keeps its claims, so a reference meant for it is unresolved rather than
/// answered by another entry; one whose type or id cannot be read could be anything, so nothing in the namespace
/// resolves. Two entries with one canonical identity (and version) are ambiguous, whichever spelling is referenced.
/// </summary>
internal sealed partial class BundleSourceIndex
{
    private const string InvalidFullUrlMessage = "the fullUrl is not a valid, version-independent absolute URI naming the entry's resource, so the entry is never a reference target";

    private readonly Dictionary<string, List<Claim>> _byIdentity = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Claim>> _withoutBase = new(StringComparer.Ordinal);
    private bool _identityUnknown;

    /// <summary>Indexes the entries of <paramref name="bundle"/> and sets each readable entry's REST base.</summary>
    public static BundleSourceIndex Build(SourceResource bundle, SourceDiagnostics diagnostics, string? bareType)
    {
        var index = new BundleSourceIndex();
        foreach (var entry in bundle.EntryRecords)
        {
            if (entry.IdentityUnknown)
            {
                index._identityUnknown = true;
                continue;
            }

            var resource = entry.Resource;
            var (type, id) = resource is null ? (entry.ClaimedType, entry.ClaimedId) : (resource.ResourceType, resource.Id);
            var target = !entry.FullUrlUnreadable;
            string? serviceBase = null;
            if (entry.FullUrl is { } fullUrl)
            {
                var rest = RestParts(fullUrl);
                if (!BundleFullUrl.IsValid(fullUrl) || (rest is { } parts && parts.Relative != $"{type}/{id}"))
                {
                    target = false;
                    if (resource is not null)
                    {
                        diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InvalidValue, InvalidFullUrlMessage,
                            SourcePath.ForDiagnostics(SourcePath.Child(SourcePath.Parent(resource.ViewPath), "fullUrl"), bareType), Fidelity.Unmapped);
                    }
                }
                else
                {
                    serviceBase = rest?.Base;
                }

                index.Add(index._byIdentity, ReferenceIdentity.Key(fullUrl), new Claim(target ? resource : null, resource?.VersionId));
            }

            if (type is not null && id is not null && serviceBase is null)
            {
                index.Add(index._withoutBase, $"{type}/{id}", new Claim(target ? resource : null, resource?.VersionId));
            }

            if (resource is not null && target)
            {
                resource.ServiceBase = serviceBase;
                resource.FullUrl = entry.FullUrl;
            }
        }

        return index;
    }

    /// <summary>
    /// Finds the entry a non-local reference names, from an origin with REST base <paramref name="originBase"/>: an absolute
    /// reference by its canonical identity, or within the origin's own base by its <c>Type/id</c>; a relative
    /// <c>Type/id</c> in the origin's base, then among entries without a base. A version-specific reference must match
    /// <c>meta.versionId</c>.
    /// </summary>
    public ReferenceLookup Find(string text, string? originBase)
    {
        if (_identityUnknown)
        {
            return ReferenceLookup.Fail(ReferenceFailure.IdentityUnknown);
        }

        var versionless = ReferenceIdentity.WithoutHistory(text, out var version);
        List<Claim>? candidates;
        if (UriIdentity.HasScheme(versionless))
        {
            candidates = _byIdentity.GetValueOrDefault(ReferenceIdentity.Key(versionless));
            if (candidates is null && originBase is not null && RestParts(versionless) is { } rest && rest.Base == originBase)
            {
                candidates = _withoutBase.GetValueOrDefault(rest.Relative);
            }
        }
        else if (RelativeType(versionless) is not null)
        {
            candidates = originBase is null ? null : _byIdentity.GetValueOrDefault(ReferenceIdentity.Key(originBase + versionless));
            candidates ??= _withoutBase.GetValueOrDefault(versionless);
        }
        else
        {
            return ReferenceLookup.Fail(ReferenceFailure.UnsupportedForm);
        }

        if (candidates is null)
        {
            return ReferenceLookup.Fail(ReferenceFailure.NotFound);
        }

        // An entry that was not read has no known version, so it may be the one meant.
        var matching = version is null ? candidates : [.. candidates.Where(claim => claim.Resource is null || claim.VersionId == version)];
        return matching switch
        {
            [] => ReferenceLookup.Fail(ReferenceFailure.WrongVersion),
            [{ Resource: { } resource }] => ReferenceLookup.Hit(resource),
            [_] => ReferenceLookup.Fail(ReferenceFailure.NotRead),
            _ => ReferenceLookup.Fail(ReferenceFailure.Ambiguous),
        };
    }

    /// <summary>Returns the resource type a relative <c>Type/id</c> reference names, or null when the text is not one.</summary>
    public static string? RelativeType(string text) =>
        RelativePattern().Match(text) is { Success: true } match && R4Schema.IsConcreteResource(match.Groups["type"].Value) ? match.Groups["type"].Value : null;

    /// <summary>Returns the REST base and <c>Type/id</c> of an HTTP(S) URL without query or fragment (the writer's rule), or null.</summary>
    public static (string Base, string Relative)? RestParts(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) ? BundleFullUrl.RestParts(uri) : null;

    private void Add(Dictionary<string, List<Claim>> claims, string key, Claim claim)
    {
        if (!claims.TryGetValue(key, out var list))
        {
            claims[key] = list = [];
        }

        list.Add(claim);
    }

    [GeneratedRegex(@"\A(?<type>[A-Z][A-Za-z]+)/[A-Za-z0-9\-\.]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RelativePattern();

    // What one entry claims: its resource, or null for an entry that is not a target (not read, or an invalid fullUrl).
    private sealed record Claim(SourceResource? Resource, string? VersionId);
}
