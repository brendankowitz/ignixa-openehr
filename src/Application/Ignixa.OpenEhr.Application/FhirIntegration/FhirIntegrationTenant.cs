// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The validated FHIR integration configuration of one tenant (see <see cref="FhirIntegrationTenantOptions"/>), as
/// <see cref="FhirIntegrationSettings"/> snapshots it. Immutable.
/// </summary>
public sealed class FhirIntegrationTenant
{
    private const string LanguageTerminology = "ISO_639-1";
    private const string TerritoryTerminology = "ISO_3166-1";
    private const string EncodingTerminology = "IANA_character-sets";
    private const string Utf8 = "UTF-8";
    private const string EventCategory = "433";
    private const string EventRubric = "event";

    internal FhirIntegrationTenant(
        TenantId tenantId,
        string sourceBaseUrl,
        IReadOnlySet<SecurityLabel> carriedSecurityLabels,
        string composerName,
        string language,
        string territory,
        string setting,
        string settingRubric)
    {
        TenantId = tenantId;
        SourceBaseUrl = sourceBaseUrl;
        SourceRestBase = RestBase(sourceBaseUrl);
        CarriedSecurityLabels = carriedSecurityLabels;
        ComposerName = composerName;
        Language = language;
        Territory = territory;
        Setting = setting;
        SettingRubric = settingRubric;
    }

    /// <summary>Gets the tenant.</summary>
    public TenantId TenantId { get; }

    /// <summary>
    /// Gets the base URL of the tenant's FHIR source, exactly as configured, which the validator guarantees is its
    /// canonical form without a final slash: the source endpoint of receipts and the namespace of subject references, so
    /// it is never rewritten.
    /// </summary>
    public string SourceBaseUrl { get; }

    /// <summary>
    /// Gets <see cref="SourceBaseUrl"/> in the form the engine reports an absolute Patient reference's REST base
    /// (<see cref="FhirSubjectIdentity.AbsoluteBase"/>): the canonical form of an http(s) URL (lower-case scheme and
    /// host, no default port, no dot segments) ending in exactly one final slash, that is <see cref="SourceBaseUrl"/>
    /// followed by a slash. Used only to compare.
    /// </summary>
    public string SourceRestBase { get; }

    /// <summary>Gets the security labels the tenant's records carry (exact, case-sensitive system and code).</summary>
    public IReadOnlySet<SecurityLabel> CarriedSecurityLabels { get; }

    /// <summary>Gets the name of the COMPOSITION composer.</summary>
    public string ComposerName { get; }

    /// <summary>Gets the ISO 639-1 code of the COMPOSITION language.</summary>
    public string Language { get; }

    /// <summary>Gets the ISO 3166-1 alpha-2 code of the COMPOSITION territory.</summary>
    public string Territory { get; }

    /// <summary>Gets the openEHR <c>setting</c> code of the COMPOSITION context.</summary>
    public string Setting { get; }

    /// <summary>Gets the openEHR terminology's English rubric of <see cref="Setting"/> (for example "other care").</summary>
    public string SettingRubric { get; }

    /// <summary>
    /// Builds the metadata of a COMPOSITION the integration converts for the tenant (ruling 5): composer a
    /// <c>PARTY_IDENTIFIED</c> named <see cref="ComposerName"/>; subject <c>PARTY_SELF</c> without an external reference
    /// (the source's subject is known only after the conversion, see <see cref="FhirSubjectReference"/>); language
    /// <c>ISO_639-1</c> and territory <c>ISO_3166-1</c>; category openEHR <c>433</c> "event"; start time
    /// <paramref name="startTime"/> in milliseconds with its offset; setting <see cref="Setting"/> with its rubric; and
    /// UTF-8 (<c>IANA_character-sets</c>) as the default encoding of entries, since the source is JSON text.
    /// </summary>
    public ConstructionContext CreateConstructionContext(string templateId, DateTimeOffset startTime)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        return new ConstructionContext(
            new PartyIdentified { Name = ComposerName },
            new PartySelf(),
            Code(LanguageTerminology, Language),
            Code(TerritoryTerminology, Territory),
            new DvCodedText { Value = EventRubric, DefiningCode = Code(OpenEhrTerms.TerminologyId, EventCategory) },
            new DvDateTime { Value = startTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture) },
            new DvCodedText { Value = SettingRubric, DefiningCode = Code(OpenEhrTerms.TerminologyId, Setting) },
            templateId)
        {
            DefaultEncoding = Code(EncodingTerminology, Utf8),
        };
    }

    /// <summary>
    /// Whether <paramref name="absoluteBase"/>, the REST base of an absolute Patient reference as the engine reports it
    /// (<see cref="FhirSubjectIdentity.AbsoluteBase"/>), is this tenant's FHIR source: ordinal equality with
    /// <see cref="SourceRestBase"/>. Any other base is another FHIR server, whose Patient with the same logical id is not
    /// the source's.
    /// </summary>
    public bool IsSourceRestBase(string absoluteBase) => string.Equals(absoluteBase, SourceRestBase, StringComparison.Ordinal);

    // The engine publishes a base in the System.Uri form of an http(s) URL (FhirConnect's UriIdentity.Canonical) with its
    // final slash. The validator admits only ASCII bases written in that canonical form without the final slash, whose
    // canonical form has no percent-encoding and matches the engine's REST-base grammar; the canonical form is still
    // derived here rather than appended to, so the comparison base never depends on the validator having run first.
    internal static string RestBase(string sourceBaseUrl)
    {
        string canonical = new Uri(sourceBaseUrl, UriKind.Absolute).AbsoluteUri;
        return canonical.EndsWith('/', StringComparison.Ordinal) ? canonical : canonical + "/";
    }

    private static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };
}
