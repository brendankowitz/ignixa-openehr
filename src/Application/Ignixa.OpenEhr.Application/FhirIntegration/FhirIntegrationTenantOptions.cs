// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The FHIR integration configuration of one tenant (see <see cref="FhirIntegrationOptions"/>). The construction
/// defaults (<see cref="ComposerName"/>, <see cref="Language"/>, <see cref="Territory"/>, <see cref="Setting"/>) are
/// stamped into every COMPOSITION the integration builds for the tenant, so a deployment should set them; the defaults
/// are a valid, neutral starting point (English, United States, "other care"), not a statement about the data.
/// </summary>
public sealed class FhirIntegrationTenantOptions
{
    /// <summary>The default <see cref="ComposerName"/>.</summary>
    public const string DefaultComposerName = "Ignixa openEHR FHIR integration";

    /// <summary>The default <see cref="Language"/>: English.</summary>
    public const string DefaultLanguage = "en";

    /// <summary>The default <see cref="Territory"/>: the United States.</summary>
    public const string DefaultTerritory = "US";

    /// <summary>The default <see cref="Setting"/>: openEHR <c>238</c>, "other care".</summary>
    public const string DefaultSetting = "238";

    /// <summary>Gets or sets the tenant number; positive (tenant 0 is reserved and never addressable).</summary>
    public int TenantId { get; set; }

    /// <summary>
    /// Gets or sets the base URL of the tenant's FHIR source: an absolute <c>http</c> or <c>https</c> URL in ASCII with no
    /// user information, query, fragment or percent-encoding, and no leading or trailing white space, written in its
    /// canonical form (System.Uri's: lower-case scheme and host, no default or empty port, no dot segments, an IPv6
    /// address in its shortest lower-case form) without a final slash, for example <c>https://fhir.example.org/r4</c>.
    /// It is used unchanged as the source endpoint of ingestion receipts and as the namespace of the EHR subject's
    /// external reference, so one server has one spelling; an absolute Patient reference is on this source when its REST
    /// base is this URL with a final slash (see <see cref="FhirIntegrationTenant.IsSourceRestBase"/>).
    /// </summary>
    public string? SourceBaseUrl { get; set; }

    /// <summary>
    /// Gets the FHIR security labels (<c>meta.security</c> codings) the tenant's records carry, each written
    /// <c>system|code</c>: exactly one <c>|</c>, with a system and a code that are neither empty, white space alone, nor
    /// padded with white space. Matched exactly (ordinal, case-sensitive), never trimmed; each at most once.
    /// </summary>
    public IList<string> CarriedSecurityLabels { get; } = new List<string>();

    /// <summary>Gets or sets the name of the COMPOSITION composer (a <c>PARTY_IDENTIFIED</c>); not blank.</summary>
    public string? ComposerName { get; set; } = DefaultComposerName;

    /// <summary>Gets or sets the COMPOSITION language: an ISO 639-1 code, two lower-case ASCII letters.</summary>
    public string? Language { get; set; } = DefaultLanguage;

    /// <summary>Gets or sets the COMPOSITION territory: an ISO 3166-1 alpha-2 code, two upper-case ASCII letters.</summary>
    public string? Territory { get; set; } = DefaultTerritory;

    /// <summary>
    /// Gets or sets the code of the COMPOSITION context's setting in the openEHR terminology's <c>setting</c> group:
    /// <c>225</c> or one of <c>227</c> to <c>238</c>.
    /// </summary>
    public string? Setting { get; set; } = DefaultSetting;
}
