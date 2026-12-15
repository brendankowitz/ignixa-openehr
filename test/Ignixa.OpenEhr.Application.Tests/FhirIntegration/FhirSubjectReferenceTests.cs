// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 5: <see cref="FhirSubjectReference.LinkEntries"/> gives every entry whose subject is the context-supplied
/// <c>PARTY_SELF</c>, in the content and in sections, the Patient's reference, and leaves a subject a mapping wrote alone.
/// </summary>
public sealed class FhirSubjectReferenceTests
{
    private const string SourceBaseUrl = "https://fhir.example.org/r4";

    [Fact]
    public void GivenSelfEntriesInContentAndSectionsAndOtherSubjects_WhenLinked_ThenOnlyTheUnreferencedSelfEntriesGetThePatientEach()
    {
        var mapped = new PartySelf { ExternalRef = new PartyRef { Namespace = "urn:other", Type = "PERSON", Id = new GenericId { Value = "x", Scheme = "s" } } };
        var composition = new Composition
        {
            Content =
            [
                new Observation { Subject = new PartySelf() },
                new Section { Items = [new Observation { Subject = new PartySelf() }, new Section { Items = [new Observation { Subject = new PartySelf() }] }] },
                new Observation { Subject = new PartyRelated() },
                new Observation { Subject = mapped },
            ],
        };

        FhirSubjectReference.LinkEntries(composition, SourceBaseUrl, "p1");

        Entry[] entries = [.. Entries(composition.Content!)];
        foreach (Entry linked in entries[..3])
        {
            PartyRef reference = linked.Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldNotBeNull();
            (reference.Namespace, reference.Type, ((GenericId)reference.Id!).Scheme, reference.Id!.Value).ShouldBe((SourceBaseUrl, "PERSON", "fhir", "p1"));
        }

        entries[0].Subject.ShouldNotBeSameAs(entries[1].Subject);
        entries[3].Subject.ShouldBeOfType<PartyRelated>();
        entries[4].Subject.ShouldBeSameAs(mapped);
    }

    private static IEnumerable<Entry> Entries(IEnumerable<ContentItem> items) =>
        items.SelectMany(item => item is Section section ? Entries(section.Items!) : [(Entry)item]);
}
