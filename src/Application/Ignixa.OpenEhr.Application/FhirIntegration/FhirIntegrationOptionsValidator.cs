// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Validates <see cref="FhirIntegrationOptions"/> (ruling 7). Every failure is reported, in option order: the bootstrap
/// path, then each tenant entry by its index, its fields in declaration order and its security labels by their index.
/// A message names the option (<c>Tenants[i].Field</c>, <c>Tenants[i].CarriedSecurityLabels[k]</c>) and the rule, and
/// never quotes a configured value: a URL or a label can carry a credential or an internal host name.
/// </summary>
public static partial class FhirIntegrationOptionsValidator
{
    // The openEHR terminology's "setting" group (openEHR_RM/en/openehr_terminology.xml): code -> English rubric.
    internal static readonly FrozenDictionary<string, string> SettingRubrics = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["225"] = "home",
        ["227"] = "emergency care",
        ["228"] = "primary medical care",
        ["229"] = "primary nursing care",
        ["230"] = "primary allied health care",
        ["231"] = "midwifery care",
        ["232"] = "secondary medical care",
        ["233"] = "secondary nursing care",
        ["234"] = "secondary allied health care",
        ["235"] = "complementary health care",
        ["236"] = "dental care",
        ["237"] = "nursing home care",
        ["238"] = "other care",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Returns every failure of <paramref name="options"/>; empty when they are valid.</summary>
    public static IReadOnlyList<string> Validate(FhirIntegrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [];
        if (options.BootstrapPath is not null && string.IsNullOrWhiteSpace(options.BootstrapPath))
        {
            failures.Add("BootstrapPath: the bootstrap path is blank; leave it unset for none.");
        }

        // Tenant number -> index of the first entry that configures it.
        Dictionary<int, int> firstEntry = [];
        for (int i = 0; i < options.Tenants.Count; i++)
        {
            ValidateTenant(options.Tenants[i], Name($"Tenants[{i}]"), i, firstEntry, failures);
        }

        return failures;
    }

    private static void ValidateTenant(
        FhirIntegrationTenantOptions? tenant, string name, int index, Dictionary<int, int> firstEntry, List<string> failures)
    {
        if (tenant is null)
        {
            failures.Add($"{name}: the tenant entry is not set.");
            return;
        }

        if (tenant.TenantId <= 0)
        {
            failures.Add($"{name}.TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.");
        }
        else if (!firstEntry.TryAdd(tenant.TenantId, index))
        {
            failures.Add(Name($"{name}.TenantId: the tenant is already configured by Tenants[{firstEntry[tenant.TenantId]}]."));
        }

        ValidateSourceBaseUrl(tenant.SourceBaseUrl, name, failures);
        ValidateLabels(tenant.CarriedSecurityLabels, name, failures);
        if (string.IsNullOrWhiteSpace(tenant.ComposerName))
        {
            failures.Add($"{name}.ComposerName: the composer name is blank.");
        }

        if (!IsAsciiLetterPair(tenant.Language, char.IsAsciiLetterLower))
        {
            failures.Add($"{name}.Language: the language must be an ISO 639-1 code, two lower-case ASCII letters.");
        }

        if (!IsAsciiLetterPair(tenant.Territory, char.IsAsciiLetterUpper))
        {
            failures.Add($"{name}.Territory: the territory must be an ISO 3166-1 alpha-2 code, two upper-case ASCII letters.");
        }

        if (tenant.Setting is null || !SettingRubrics.ContainsKey(tenant.Setting))
        {
            failures.Add($"{name}.Setting: the setting must be a code of the openEHR terminology's setting group (225, or 227 to 238).");
        }
    }

    // Used unchanged as a receipt's source endpoint and a subject's namespace, so it is checked as written: no trimming,
    // and no query, fragment or user information (a credential) that would become part of either. It is also compared
    // with the REST base the engine reports for an absolute Patient reference (FhirIntegrationTenant.IsSourceRestBase),
    // which is ASCII without percent-encoding; a base that is not, even in its canonical form, could never be equal, so
    // it is refused here rather than failing every such comparison silently.
    private static void ValidateSourceBaseUrl(string? url, string name, List<string> failures)
    {
        if (url is null)
        {
            failures.Add($"{name}.SourceBaseUrl: the source base URL is not set.");
            return;
        }

        bool valid = url.Length > 0
            && !char.IsWhiteSpace(url[0])
            && !char.IsWhiteSpace(url[^1])
            && Ascii.IsValid(url)
            && url.IndexOfAny(['?', '#', '%']) < 0
            && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.UserInfo.Length == 0
            && !uri.AbsoluteUri.Contains('%', StringComparison.Ordinal);
        if (!valid)
        {
            failures.Add(
                $"{name}.SourceBaseUrl: the source base URL must be an absolute http or https URL in ASCII without user information, query, fragment, percent-encoding or surrounding white space.");
        }
        else if (!RestBasePattern().IsMatch(FhirIntegrationTenant.RestBase(url)))
        {
            failures.Add(
                $"{name}.SourceBaseUrl: the source base URL must be a REST base an absolute FHIR reference can name: a host name without a final dot, or an IP literal, then path segments that are not empty and hold only letters, digits and -._~!$&'()*+,=:@.");
        }
        else if (!string.Equals(url, CanonicalForm(url), StringComparison.Ordinal))
        {
            failures.Add(
                $"{name}.SourceBaseUrl: the source base URL must be written in its canonical form: a lower-case scheme and host, no default or empty port, no dot segments, an IPv6 address in its shortest lower-case form, and no final slash.");
        }
    }

    // The configured base is stored unchanged as every receipt's source endpoint and every EHR subject's namespace, so two
    // spellings of one server would file one Patient under two namespaces. It must therefore be written in the one form
    // the comparison base is derived from: System.Uri's canonical form (FhirConnect's UriIdentity.Canonical, which the
    // engine's REST bases are in) without its final slash, the FHIR convention for a service base ([base]/Patient/1).
    // The root of a host is written without its slash too. Called only for a URL System.Uri parses as absolute.
    private static string CanonicalForm(string url)
    {
        string canonical = new Uri(url, UriKind.Absolute).AbsoluteUri;
        return canonical.EndsWith('/', StringComparison.Ordinal) ? canonical[..^1] : canonical;
    }

    // The REST-base grammar of an absolute reference the engine accepts as a subject's identity, replicated from
    // FhirConnect's SubjectLiteral (src/Core/Ignixa.OpenEhr.FhirConnect/Reading/SubjectLiteral.cs: HostLabel, NamedHost
    // and RestBase), which is internal: an http(s) scheme, a named host of non-empty labels (no final dot) or a bracketed
    // IP literal, an optional port, then non-empty path segments of pchar without ';' or escapes, each ending in '/'.
    // It is matched against the canonical comparison base (FhirIntegrationTenant.SourceRestBase: System.Uri form, one
    // final slash), the form the engine publishes; System.Uri keeps an empty segment or a ';' that the grammar refuses,
    // so a base with one could never equal a published base. SubjectLiteral's further checks (no "/./" or "/../", a
    // well-formed authority with a host) hold for any System.Uri canonical form. The configured SourceBaseUrl itself is
    // not rewritten.
    [GeneratedRegex(
        @"\Ahttps?://(?:[a-z0-9_~!$&'()*+,=\-]+(?:\.[a-z0-9_~!$&'()*+,=\-]+)*|\[[a-f0-9:.]+\])(?::[0-9]*)?/(?:[A-Za-z0-9.\-_~!$&'()*+,=:@]+/)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RestBasePattern();

    // A label is matched exactly against a source's meta.security coding, so it is never trimmed; a padded part could
    // never match a FHIR uri or code, so it is malformed rather than silently inert.
    private static void ValidateLabels(IList<string> labels, string name, List<string> failures)
    {
        Dictionary<string, int> firstEntry = new(StringComparer.Ordinal);
        for (int k = 0; k < labels.Count; k++)
        {
            string label = labels[k];
            if (!IsWellFormedLabel(label))
            {
                failures.Add(Name(
                    $"{name}.CarriedSecurityLabels[{k}]: a carried security label must be 'system|code': exactly one '|' between a system and a code that are neither empty, white space alone, nor padded with white space."));
            }
            else if (!firstEntry.TryAdd(label, k))
            {
                failures.Add(Name($"{name}.CarriedSecurityLabels[{k}]: the label is already listed at CarriedSecurityLabels[{firstEntry[label]}]."));
            }
        }
    }

    private static bool IsWellFormedLabel(string? label)
    {
        if (label is null)
        {
            return false;
        }

        int separator = label.IndexOf('|', StringComparison.Ordinal);
        return separator >= 0
            && label.IndexOf('|', separator + 1, StringComparison.Ordinal) < 0
            && IsUnpaddedText(label.AsSpan(0, separator))
            && IsUnpaddedText(label.AsSpan(separator + 1));
    }

    // Not empty, not white space alone, and neither starting nor ending with white space.
    private static bool IsUnpaddedText(ReadOnlySpan<char> part) =>
        part.Length > 0 && !char.IsWhiteSpace(part[0]) && !char.IsWhiteSpace(part[^1]);

    private static bool IsAsciiLetterPair(string? value, Func<char, bool> isLetter) =>
        value is { Length: 2 } && isLetter(value[0]) && isLetter(value[1]);

    private static string Name(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
