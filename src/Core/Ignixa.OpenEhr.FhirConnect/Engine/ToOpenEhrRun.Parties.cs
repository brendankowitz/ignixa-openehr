// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The local party adapter: <c>/composer</c> and <c>/context/health_care_facility</c> from a FHIR Reference.</summary>
internal sealed partial class ToOpenEhrRun
{
    // The PARTY_REF openFHIR writes for a FHIR reference (its FLAT defaults at 554a83b5): no namespace or scheme is
    // known for a FHIR identity, and the party's own openEHR type is not claimed.
    private const string PartyNamespace = "N/A";
    private const string PartyScheme = "N/A";
    private const string PartyType = "PARTY";

    private static readonly string[] PartyResources = ["Practitioner", "PractitionerRole", "Organization"];

    // Per party field: the first attempt that staged nothing (its mapping and source position), and whether any staged.
    private readonly Dictionary<ManagedContextField, (SourceReadOrigin Origin, string? FhirPath)> _partyMisses = [];
    private readonly HashSet<ManagedContextField> _partiesStaged = [];

    /// <summary>
    /// A party for a construction-context field (design section 2, D4): the match must be a FHIR Reference that resolves
    /// within the source (<see cref="FhirSource.Resolve"/>, so with the same identity, type, cycle and limit rules) to a
    /// Practitioner, PractitionerRole or Organization that is a Bundle entry and not withheld by a security label. The
    /// party is a PARTY_IDENTIFIED with only an <c>external_ref</c>: a PARTY_REF (namespace and scheme <c>N/A</c>, type
    /// <c>PARTY</c>) whose GENERIC_ID is the normalized <c>{type}/{id}</c> of the resolved entry (its fullUrl only when it has
    /// no id), not the reference as spelled (D5). The write carries the resolved entry as its source identity, so the plan
    /// compares parties by what the resolver found: two spellings of one entry merge, and two entries that share a
    /// <c>{type}/{id}</c> (at different REST bases) are different parties, so the second is <c>openehr-conflict</c> and the
    /// first is kept. Nothing is looked up and nothing of the resource (a name, an identifier) is copied, so no name is
    /// invented. It is staged like any construction-context value: a mapped party wins over the caller's. Anything else is
    /// reported, positioned and value-free, and stages nothing, so the caller's value stays (a composer always has one; a
    /// facility only if the caller gives one); that fallback is itself reported once per field
    /// (<see cref="ReportPartyFallbacks"/>).
    /// </summary>
    private void WriteParty(MappingType? hint, OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin)
    {
        var field = target.Managed!.Value;
        if (TryWriteParty(hint, target, match, frame, origin))
        {
            _partiesStaged.Add(field);
        }
        else
        {
            NotePartyMiss(field, origin, _source.DiagnosticPath(match.Element));
        }
    }

    // Whether a mapping's matches go to the party adapter: a converted value (no reference, slot, manual item or constant)
    // at a construction-context party field.
    private static bool IsPartyMapping(Mapping mapping, OpenEhrTarget target) =>
        target.Managed is ManagedContextField.Composer or ManagedContextField.HealthCareFacility
        && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null && mapping.Manual.Count == 0
        && mapping.With.Value is null && mapping.Type != MappingType.None;

    // Keeps the first attempt for a party field that staged nothing: its mapping and a value-free FHIR path (a schema path
    // of a match, or the mapping-authored selector when the read itself failed).
    private void NotePartyMiss(ManagedContextField field, SourceReadOrigin origin, string? fhirPath) => _partyMisses.TryAdd(field, (origin, fhirPath));

    /// <summary>
    /// Reports, once per party field, that no mapped party was staged although a mapping tried (an unresolved, ineligible
    /// or refused reference, or a selector whose read failed or skipped an unresolved reference on the way, each also
    /// reported where it arose), so the composition keeps the caller's value or, for a
    /// facility the caller does not give, has none: the fallback is never silent. Positioned at the first such attempt
    /// (its mapping and FHIR path) and value-free; <c>mapping-skipped</c>, <c>Unmapped</c>. These at most two notices are
    /// priority issues (<see cref="SourceDiagnostics.AddPriority"/>): however many issues came first, they are listed
    /// within the cap, so the result always says which caller values were kept.
    /// </summary>
    private void ReportPartyFallbacks(ConstructionContext caller)
    {
        foreach (var (field, (origin, fhirPath)) in _partyMisses.Where(miss => !_partiesStaged.Contains(miss.Key)).OrderBy(miss => miss.Key))
        {
            var (path, message) = field == ManagedContextField.Composer
                ? ("/composer", "no mapped party could be converted for the composer, so the caller's construction-context composer is kept")
                : ("/context/health_care_facility", caller.HealthCareFacility is null
                    ? "no mapped party could be converted for the health care facility, and the caller gives none, so the composition has no facility"
                    : "no mapped party could be converted for the health care facility, so the caller's construction-context facility is kept");
            Diagnostics.AddPriority(FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.MappingSkipped, message, fhirPath, Fidelity.Unmapped, origin with { OpenEhrPath = path });
        }
    }

    // Stages the party of one match; false when nothing was staged (every reason is reported where it arises).
    private bool TryWriteParty(MappingType? hint, OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin)
    {
        if (match.Element.Element.InstanceType != "Reference")
        {
            Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, "a party is converted only from a FHIR Reference resolved within the source, so nothing is mapped", match.Element, Fidelity.Unmapped);
            return false;
        }

        // The Reference is consumed whether or not it resolves: a failure is reported as unresolved-reference.
        Consume(match.Element);

        // An explicit mapping type must accept the FHIR wire type, as for any value (design section 2); none accepts a
        // Reference, so a typed party mapping is refused before anything is resolved.
        if (hint is { } explicitType)
        {
            Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.AmbiguousType, $"the mapping type {explicitType} does not accept a FHIR Reference, so no party is mapped", match.Element, Fidelity.Unmapped);
            return false;
        }

        if (_source.Resolve(match.Element, null, match.Trail, origin) is not { } party)
        {
            return false;
        }

        // Protection first: a withheld target is not classified, so no diagnostic tells what kind of resource it is.
        if (Withheld(party.Element, origin))
        {
            return false;
        }

        if (!PartyResources.Contains(party.ResourceType, StringComparer.Ordinal))
        {
            Report(origin, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnsupportedConstruct, "the reference names a resource that is not a Practitioner, PractitionerRole or Organization, so no party is mapped", match.Element, Fidelity.Unmapped);
            return false;
        }

        if (!party.IsEntry)
        {
            Report(origin, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnsupportedConstruct, "the reference names a resource that is not a Bundle entry, which has no identity outside the source, so no party is mapped", match.Element, Fidelity.Unmapped);
            return false;
        }

        if ((party.Id is { } id ? $"{party.ResourceType}/{id}" : party.FullUrl) is not { } identity)
        {
            return false;
        }

        var value = new PartyIdentified
        {
            ExternalRef = new PartyRef { Namespace = PartyNamespace, Type = PartyType, Id = new GenericId { Value = identity, Scheme = PartyScheme } },
        };
        return Stage(origin, frame.Scope, new OpenEhrWrite(target, value) { SourceIdentity = party }, SourceOf(match.Element));
    }
}
