// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// The work of reading a registered list attribute of an object (<c>_link:i</c>, <c>_other_participation:i</c>) grows
/// linearly with its length: each position reads only the fields addressed to it, never every field of the object.
/// The one super-linear charge is staging's sort of the object's fields. Work is asserted through the smallest accepted
/// work limit, never wall-clock time.
/// </summary>
public class SdtAttributeListWorkTests(ITestOutputHelper output)
{
    /// <summary>Doubling sizes whose added positions all have three-digit indices, so each added field costs the same.</summary>
    private static readonly int[] Sizes = [100, 200, 400];

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    [Theory]
    [InlineData("links", 3, false)]
    [InlineData("links", 3, true)]
    [InlineData("participations", 2, false)]
    [InlineData("participations", 2, true)]
    public void GivenAnObjectWithALongAttributeList_WhenItsLengthDoubles_ThenTheReadWorkDoublesExactlyBesideTheFieldSort(string attribute, int fieldsPerItem, bool structured)
    {
        string[] written = [.. Sizes.Select(size => Write(Composition(attribute, size), structured))];

        int[] need = [.. written.Select(json => LimitHarness.SmallestAccepted(units => Read(json, structured, new SdtFormatOptions { MaxWorkUnits = units }), 1, int.MaxValue - 1, "work-limit"))];
        output.WriteLine($"work need {string.Join(", ", need)}");

        // Staging sorts an object's fields and charges m * ceil(log2 m) for it (the list's fields are all the
        // observation's fields); every other unit must be linear, so the second difference is the sort's alone.
        int[] sort = [.. Sizes.Select(size => SortCharge(size * fieldsPerItem))];
        (need[2] - need[1] - (2 * (need[1] - need[0]))).ShouldBe(sort[2] - sort[1] - (2 * (sort[1] - sort[0])));
    }

    [Theory]
    [InlineData("links", false)]
    [InlineData("links", true)]
    [InlineData("participations", false)]
    [InlineData("participations", true)]
    public void GivenAnObjectWithAThousandsLongAttributeList_WhenWrittenAndReadAtTheDefaultLimits_ThenItReadsBackEqual(string attribute, bool structured)
    {
        Rm.Composition composition = Composition(attribute, 1_600);

        Canonical(Read(Write(composition, structured), structured).Accepted()).ShouldBe(Canonical(composition));
    }

    /// <summary>The observation of <see cref="Compositions.CompositionReadTests.ObservationCanonical"/> with <paramref name="size"/> links or other participations.</summary>
    private static Rm.Composition Composition(string attribute, int size)
    {
        Rm.Composition composition = Parse(Compositions.CompositionReadTests.ObservationCanonical);
        var observation = (Observation)composition.Content![0];
        if (attribute == "links")
        {
            observation.Links = [.. Enumerable.Range(0, size).Select(index => new Link
            {
                Meaning = new DvText { Value = "m" },
                Type = new DvText { Value = "t" },
                Target = new DvEhrUri { Value = "ehr://t" },
            })];
        }
        else
        {
            observation.OtherParticipations = [.. Enumerable.Range(0, size).Select(index => new Participation
            {
                Function = new DvText { Value = "f" },
                Performer = new PartyIdentified { Name = "p" },
            })];
        }

        return composition;
    }

    private static int SortCharge(int fields) => fields * (32 - int.LeadingZeroCount(fields - 1));

    private static string Write(Rm.Composition composition, bool structured) =>
        structured ? WriteStructured(Observation, composition) : WriteFlat(Observation, composition);

    private static SdtReadResult Read(string json, bool structured, SdtFormatOptions? options = null) =>
        structured ? ReadStructured(Observation, json, options) : ReadFlat(Observation, json, options);
}
