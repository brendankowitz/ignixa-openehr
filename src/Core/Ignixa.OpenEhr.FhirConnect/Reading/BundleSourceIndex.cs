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
/// <item>A fullUrl, exactly as written and by its <see cref="ReferenceIdentity.Key(string)"/> (the
/// <see cref="UriIdentity"/> canonical form, a <c>urn:uuid</c> GUID in lower case), when it is valid by
/// <see cref="BundleFullUrl.IsValid"/> and its HTTP(S) path does not name another resource
/// (<see cref="BundleFullUrl.NamesAnotherResource"/>, the writer's admission rule). Otherwise it is reported, and the
/// entry is read but is never a reference target.</item>
/// <item>The entry's <c>Type/id</c> when it has no REST base (no fullUrl, a URN, or a query or fragment).</item>
/// </list>
/// As in the writer, a fullUrl spelled exactly as the reference (first as written, then without a terminal history
/// suffix) decides it before any spelling that merely normalizes to it. An entry whose resource was not read keeps its
/// claims, so a reference meant for it is unresolved rather than answered by another entry; one whose type or id cannot
/// be read could be anything, so nothing in the namespace resolves. Unlike the writer, where the first spelling wins,
/// two read entries with one canonical identity and one version are ambiguous, whichever spelling is referenced.
/// </summary>
internal sealed partial class BundleSourceIndex
{
    private const string InvalidFullUrlMessage = "the fullUrl is not a valid, version-independent absolute URI naming the entry's resource, so the entry is never a reference target";

    private readonly Dictionary<string, List<Claim>> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Claim>> _byIdentity = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Claim>> _withoutBase = new(StringComparer.Ordinal);
    private readonly HashSet<(string Key, string? Version)> _duplicates = [];
    private readonly Dictionary<string, string?> _basePrefixes = new(StringComparer.Ordinal);
    private HashSet<string>? _rootedHostClaims;
    private Dictionary<(string Key, bool BundleLocal), SourceResource>? _protectedClaims;
    private bool _identityUnknown;

    /// <summary>Indexes the entries of <paramref name="bundle"/> and sets each readable entry's REST base.</summary>
    public static BundleSourceIndex Build(SourceResource bundle, SourceDiagnostics diagnostics, string? bareType, SourceProtection? protection = null)
    {
        var index = new BundleSourceIndex();
        HashSet<(string Key, string? Version)> read = [];
        Dictionary<(string Written, string Effective), string?> subjectBases = [];
        foreach (var entry in bundle.EntryRecords)
        {
            if (entry.IdentityUnknown)
            {
                index._identityUnknown = true;
                continue;
            }

            var resource = entry.Resource;
            var protecting = protection?.Protecting(resource);
            var (type, id) = resource is null ? (entry.ClaimedType, entry.ClaimedId) : (resource.ResourceType, resource.Id);
            var target = !entry.FullUrlUnreadable;
            string? serviceBase = null;
            if (entry.FullUrl is { } fullUrl)
            {
                var relative = type is not null && id is not null ? $"{type}/{id}" : null;
                if (!BundleFullUrl.IsValid(fullUrl) || BundleFullUrl.NamesAnotherResource(fullUrl, relative))
                {
                    target = false;
                    if (resource is not null && !entry.FullUrlUnreadable)
                    {
                        diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, InvalidFullUrlMessage,
                            SourcePath.ForDiagnostics(SourcePath.Child(SourcePath.Parent(resource.ViewPath), "fullUrl"), bareType), Fidelity.Unmapped);
                    }
                }
                else if (target)
                {
                    serviceBase = RestParts(fullUrl)?.Base;
                }

                var key = ReferenceIdentity.Key(fullUrl);
                if (SubjectLiteral.UndottedClaimKey(key) is { } undotted)
                {
                    (index._rootedHostClaims ??= new(StringComparer.Ordinal)).Add(undotted);
                }

                var readable = target && protecting is null ? resource : null;
                var claim = new Claim(readable, readable?.VersionId, key);
                index.MarkProtected(key, bundleLocal: false, protecting);
                Add(index._exact, fullUrl, claim);
                Add(index._byIdentity, key, claim);
                if (claim.Resource is not null && !read.Add((key, claim.VersionId)))
                {
                    index._duplicates.Add((key, claim.VersionId));
                }
            }

            if (type is not null && id is not null && serviceBase is null)
            {
                var alias = $"{type}/{id}";
                var readable = target && protecting is null ? resource : null;
                index.MarkProtected(alias, bundleLocal: true, protecting);
                Add(index._withoutBase, alias, new Claim(readable, readable?.VersionId, null));
            }

            if (resource is not null)
            {
                // Claims retain negative evidence; only a complete identity supplies a resolution base.
                resource.IncompleteOrigin = entry.FullUrlUnreadable;
                resource.SubjectOrigin = SubjectOriginOf(entry.FullUrl, resource.Ordinal, target, serviceBase, subjectBases);
                if (target)
                {
                    resource.ServiceBase = serviceBase;
                    resource.FullUrl = entry.FullUrl;
                }
            }
        }

        return index;
    }

    // Both spellings and the duplicate-version check can consult one canonical identity. Keep its first
    // protecting resource (or that of a Bundle-local alias), without examining any protected version.
    private void MarkProtected(string key, bool bundleLocal, SourceResource? protecting)
    {
        if (protecting is not null)
        {
            (_protectedClaims ??= []).TryAdd((key, bundleLocal), protecting);
        }
    }

    private static (bool Unusable, string? Scope) SubjectOriginOf(string? fullUrl, int entryOrdinal, bool accepted, string? serviceBase,
        Dictionary<(string Written, string Effective), string?> bases)
    {
        if (accepted && (fullUrl is null || SubjectLiteral.IsCanonicalUrn(fullUrl)))
        {
            return default;
        }

        var ordinal = entryOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!accepted || fullUrl is null || serviceBase is null)
        {
            return (true, ordinal); // Never recover a rejected base for sharing with another entry.
        }

        var written = fullUrl[..(fullUrl.LastIndexOf('/', fullUrl.LastIndexOf('/', StringComparison.Ordinal) - 1, StringComparison.Ordinal) + 1)];
        if (!bases.TryGetValue((written, serviceBase), out var shared))
        {
            // Cache the strictness verdict, but allocate a shared scope only for a usable base pair.
            bases[(written, serviceBase)] = shared = SubjectLiteral.IsStrictBase(written, serviceBase) ? ordinal : null;
        }

        return shared is null ? (true, ordinal) : (false, shared);
    }

    // Negative evidence only: Find must never return a target based on a rejected host spelling.
    internal bool HasRootedHostClaim(string key) => _rootedHostClaims?.Contains(key) == true;

    // Subject facts have neither a spelling nor a version to disambiguate them. Include unreadable claims when
    // deciding whether this canonical fullUrl or no-base Type/id belongs to just the target.
    internal bool UniquelyClaims(SourceResource target, string alias) =>
        !_identityUnknown && (UriIdentity.HasScheme(alias) ? _byIdentity : _withoutBase).GetValueOrDefault(alias)
            is [{ Resource: { } only }] && ReferenceEquals(only, target);

    /// <summary>
    /// Finds the entry a non-local reference names, from an origin with REST base <paramref name="originBase"/>: an absolute
    /// reference by a fullUrl spelled exactly as it (as written, then without a terminal history suffix), else by its
    /// canonical identity, or within the origin's own base by its <c>Type/id</c>; a relative <c>Type/id</c> in the
    /// origin's base, then among entries without a base. The version a history suffix names is read once from the
    /// canonical spelling (an escaped <c>%5Fhistory</c> included); a version-specific reference must match
    /// <c>meta.versionId</c>.
    /// </summary>
    public ReferenceLookup Find(string text, string? originBase)
    {
        if (_identityUnknown)
        {
            // Neither index can answer. A fullUrl spelling is still only a claim in this Bundle; a relative
            // spelling may also depend on its origin base. Neither establishes identity across failed lookups.
            var scoped = UriIdentity.HasScheme(text) ? text
                : RelativeType(ReferenceIdentity.WithoutHistory(text)) is not null ? originBase + text : null;
            return ReferenceLookup.Fail(ReferenceFailure.IdentityUnknown, scoped);
        }

        var key = ReferenceIdentity.Key(text, out var version);
        List<Claim>? candidates;
        string? bundleAlias = null;
        var uriKey = UriIdentity.HasScheme(text) ? key : null;
        if (uriKey is not null)
        {
            candidates = _exact.GetValueOrDefault(text) ?? _exact.GetValueOrDefault(ReferenceIdentity.WithoutHistory(text)) ?? _byIdentity.GetValueOrDefault(key);
            if (candidates is null && originBase is not null && RestParts(key) is { } rest && rest.Base == originBase)
            {
                bundleAlias = rest.Relative;
            }
        }
        else if (RelativeType(key) is not null)
        {
            uriKey = originBase is null ? null : KeyInBase(originBase, key);
            candidates = uriKey is null ? null : _byIdentity.GetValueOrDefault(uriKey);
            if (candidates is null)
            {
                bundleAlias = key;
            }
        }
        else
        {
            return ReferenceLookup.Fail(ReferenceFailure.UnsupportedForm);
        }

        if (bundleAlias is not null)
        {
            candidates = _withoutBase.GetValueOrDefault(bundleAlias);
        }

        if (candidates is null)
        {
            // A no-base fallback that found no claim is not evidence against the URI originally named.
            return ReferenceLookup.Fail(ReferenceFailure.NotFound, uriKey is null ? key : null, uriKey);
        }

        if (_protectedClaims?.GetValueOrDefault((bundleAlias ?? uriKey!, bundleAlias is not null)) is { } protecting)
        {
            return ReferenceLookup.Withheld(protecting);
        }

        // An entry that was not read has no known version, so it may be the one meant.
        var matching = version is null ? candidates : [.. candidates.Where(claim => claim.Resource is null || claim.VersionId == version)];
        if (matching is [{ Resource: { } resource } claim] && (claim.Key is null || !_duplicates.Contains((claim.Key, claim.VersionId))))
        {
            return ReferenceLookup.Hit(resource, bundleAlias, bundleAlias is null ? uriKey : null);
        }

        // Neither candidate index can vouch for a global identity on failure. Keep the name in this Bundle,
        // including the origin base if a relative literal reached a fullUrl claim rather than a no-base alias.
        var failure = matching switch
        {
            [] => ReferenceFailure.WrongVersion,
            [{ Resource: null }] => ReferenceFailure.NotRead,
            _ => ReferenceFailure.Ambiguous,
        };
        // The no-base index was probed with the versionless alias, but the unknown person is one of the
        // candidates for the *requested version*. A different version can have a disjoint set of candidates.
        var failedName = bundleAlias is null ? (UriIdentity.HasScheme(text) ? text : originBase + text)
            : version is null ? bundleAlias : $"{bundleAlias}/_history/{version}";
        return ReferenceLookup.Fail(failure, failedName);
    }

    /// <summary>Returns the resource type a relative <c>Type/id</c> reference names, or null when the text is not one.</summary>
    public static string? RelativeType(string text) =>
        RelativePattern().Match(text) is { Success: true } match && R4Schema.IsConcreteResource(match.Groups["type"].Value) ? match.Groups["type"].Value : null;

    /// <summary>
    /// Returns <see cref="ReferenceIdentity.Key(string)"/> of the relative <c>Type/id</c> <paramref name="relative"/> in
    /// the REST base <paramref name="serviceBase"/>, canonicalizing each distinct base once rather than once per
    /// reference: a base can be as long as the source, so canonicalizing it with every reference in it would cost the
    /// base's length times their number. A <c>Type/id</c> of letters, digits, <c>-</c> and inner dots has no escape, no
    /// dot segment and no character canonicalization changes, so its identity is the base's canonical spelling followed
    /// by it; any other is canonicalized whole.
    /// </summary>
    internal string KeyInBase(string serviceBase, string relative)
    {
        if (!ComposablePattern().IsMatch(relative))
        {
            return ReferenceIdentity.Key(serviceBase + relative);
        }

        if (!_basePrefixes.TryGetValue(serviceBase, out var prefix))
        {
            // The base's canonical spelling, read off a probe of the same shape, so the base is canonicalized as it would
            // be with any composable reference after it; null when the probe does not survive as written.
            const string Probe = "Patient/x";
            var probed = ReferenceIdentity.Key(serviceBase + Probe);
            _basePrefixes[serviceBase] = prefix = probed.EndsWith("/" + Probe, StringComparison.Ordinal) ? probed[..^Probe.Length] : null;
        }

        return prefix is null ? ReferenceIdentity.Key(serviceBase + relative) : prefix + relative;
    }

    /// <summary>Returns the REST base and <c>Type/id</c> of an HTTP(S) URL without query or fragment (the writer's rule), or null.</summary>
    public static (string Base, string Relative)? RestParts(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) ? BundleFullUrl.RestParts(uri) : null;

    private static void Add(Dictionary<string, List<Claim>> claims, string key, Claim claim)
    {
        if (!claims.TryGetValue(key, out var list))
        {
            claims[key] = list = [];
        }

        list.Add(claim);
    }

    [GeneratedRegex(@"\A(?<type>[A-Z][A-Za-z]+)/[A-Za-z0-9\-\.]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RelativePattern();

    // A Type/id whose id starts and ends with a letter, digit or '-' (so no '.' or '..' segment and no trailing dot).
    [GeneratedRegex(@"\A[A-Z][A-Za-z]+/[A-Za-z0-9\-](?:[A-Za-z0-9\-\.]{0,62}[A-Za-z0-9\-])?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ComposablePattern();

    // What one entry claims: its resource, or null for an entry that is not a target (not read, or an invalid fullUrl),
    // and the canonical identity of its fullUrl (null for a Type/id claim).
    private sealed record Claim(SourceResource? Resource, string? VersionId, string? Key);
}
