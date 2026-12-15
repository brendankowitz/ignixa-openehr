// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The commit audit description (<c>AUDIT_DETAILS.description</c>) of a composition version the FHIR sync job deleted:
/// the FHIR deletion's source version, written atomically with the deletion's receipt, so a later attempt can order
/// another version of the resource against the deletion (a deleted version has no content, so no <c>FEEDER_AUDIT</c>).
/// The form is exactly <c>FHIR source deletion {type}/{id}/_history/{versionId} lastUpdated {instant}</c>, the instant
/// the deletion's <c>response.lastModified</c> in <see cref="FhirSourceFeederAudit.TimeFormat"/> (the round-trip
/// format, exact to the tick), and is read only as written: the text must be ordinally what <see cref="Description"/>
/// writes for the version and instant read. The form is not proof on its own (any caller can write it); the committer
/// also requires the named version's receipt from the deletion's contribution.
/// </summary>
internal static class FhirSourceDeletionAudit
{
    private const string Prefix = "FHIR source deletion ";
    private const string HistorySegment = "/_history/";
    private const string InstantSeparator = " lastUpdated ";

    /// <summary>The description recording <paramref name="deletion"/>, a deletion version of <paramref name="resource"/> with its instant.</summary>
    /// <exception cref="ArgumentException"><paramref name="deletion"/> has no instant.</exception>
    public static DvText Description(SourceResourceKey resource, FhirSourceVersion deletion)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(deletion);
        DateTimeOffset instant = deletion.LastUpdated
            ?? throw new ArgumentException("A deletion's source version always has its instant.", nameof(deletion));
        return new DvText
        {
            Value = string.Create(
                CultureInfo.InvariantCulture,
                $"{Prefix}{resource.ResourceType}/{resource.LogicalId}{HistorySegment}{deletion.VersionId}{InstantSeparator}{instant.ToString(FhirSourceFeederAudit.TimeFormat, CultureInfo.InvariantCulture)}"),
        };
    }

    /// <summary>
    /// The deletion version of <paramref name="resource"/> that <paramref name="audit"/> records, when its description is
    /// exactly the form (see the class) for that resource with a FHIR id as the version
    /// (<see cref="FhirSourceVersion.IsId"/>) and an instant in <see cref="FhirSourceFeederAudit.TimeFormat"/>, and is,
    /// ordinally, the very text <see cref="Description"/> writes for the version and instant read (so a noncanonical
    /// spelling the parser would accept, an offset <c>+0000</c> or <c>-00:00</c>, is not the form); null for anything else
    /// (a deletion made through the composition API, or another resource's form).
    /// </summary>
    public static FhirSourceVersion? SourceVersionOf(AuditDetails audit, SourceResourceKey resource)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(resource);
        string head = $"{Prefix}{resource.ResourceType}/{resource.LogicalId}{HistorySegment}";
        if (audit.Description?.Value is not { } text || !text.StartsWith(head, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = text[head.Length..];
        int separator = rest.IndexOf(InstantSeparator, StringComparison.Ordinal);
        string version = separator < 0 ? string.Empty : rest[..separator];
        if (!FhirSourceVersion.IsId(version)
            || !DateTimeOffset.TryParseExact(
                rest[(separator + InstantSeparator.Length)..],
                FhirSourceFeederAudit.TimeFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset instant))
        {
            return null;
        }

        var deletion = new FhirSourceVersion(version, instant);
        return string.Equals(Description(resource, deletion).Value, text, StringComparison.Ordinal) ? deletion : null;
    }
}
