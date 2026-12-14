// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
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

    /// <summary>
    /// A party for a construction-context field (design section 2, D4): the match must be a FHIR Reference that resolves
    /// within the source (<see cref="FhirSource.Resolve"/>, so with the same identity, type, cycle and limit rules) to a
    /// Practitioner, PractitionerRole or Organization that is a Bundle entry and not withheld by a security label. The
    /// party is a PARTY_IDENTIFIED with only an <c>external_ref</c>: a PARTY_REF (namespace and scheme <c>N/A</c>, type
    /// <c>PARTY</c>) whose GENERIC_ID is the normalized <c>{type}/{id}</c> of the resolved entry (its fullUrl only when it has
    /// no id), not the reference as spelled (D5). The write carries the resolved entry as its source identity, so the plan
    /// compares parties by what the resolver found: two spellings of one entry merge, and two entries that share a
    /// <c>{type}/{id}</c> (at different REST bases) are different parties, so the second is <c>openehr-conflict</c> and the
    /// first is kept. Nothing is looked up and nothing of the resource (a name, an
    /// identifier) is copied, so no name is invented. It is staged like any construction-context value: a mapped party
    /// wins over the caller's, an identical one merges, and a different one at the same field is
    /// <c>openehr-conflict</c> (the first is kept). Anything else is reported, positioned and value-free, and stages
    /// nothing, so the caller's value stays (a composer always has one; a facility only if the caller gives one).
    /// </summary>
    private void WriteParty(OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin)
    {
        if (match.Element.Element.InstanceType != "Reference")
        {
            Report(origin, FhirConnectIssueCodes.UnsupportedConstruct, "a party is converted only from a FHIR Reference resolved within the source, so nothing is mapped", match.Element, Fidelity.Unmapped);
            return;
        }

        // The Reference is consumed whether or not it resolves: a failure is reported as unresolved-reference.
        Consume(match.Element);
        if (_source.Resolve(match.Element, null, match.Trail, origin) is not { } party)
        {
            return;
        }

        if (!PartyResources.Contains(party.ResourceType, StringComparer.Ordinal))
        {
            Report(origin, FhirConnectIssueCodes.UnsupportedConstruct, "the reference names a resource that is not a Practitioner, PractitionerRole or Organization, so no party is mapped", match.Element, Fidelity.Unmapped);
            return;
        }

        if (!party.IsEntry)
        {
            Report(origin, FhirConnectIssueCodes.UnsupportedConstruct, "the reference names a resource that is not a Bundle entry, which has no identity outside the source, so no party is mapped", match.Element, Fidelity.Unmapped);
            return;
        }

        if (Withheld(party.Element, origin) || (party.Id is { } id ? $"{party.ResourceType}/{id}" : party.FullUrl) is not { } identity)
        {
            return;
        }

        var value = new PartyIdentified
        {
            ExternalRef = new PartyRef { Namespace = PartyNamespace, Type = PartyType, Id = new GenericId { Value = identity, Scheme = PartyScheme } },
        };
        Stage(origin, frame.Scope, new OpenEhrWrite(target, value) { SourceIdentity = party }, SourceOf(match.Element));
    }
}
