// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtOrdinalIntervalValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>
/// Registry-driven coverage of the value descriptors. Every concrete data-value type of the RM registry, and every RM
/// class a descriptor reads inside one, is either fragment-only or has a sample that populates each of its registered
/// attributes and round-trips through fields alone, with canonical equality. A member the RM gains fails here until a
/// descriptor carries it or it is declared fragment-only, so no member is silently dropped.
/// </summary>
public class SdtValueCoverageTests
{
    /// <summary>The types with no descriptor: any field but a fragment is unknown.</summary>
    private static readonly string[] FragmentOnlyTypes =
        ["DV_GENERAL_TIME_SPECIFICATION", "DV_PARAGRAPH", "DV_PERIODIC_TIME_SPECIFICATION", "DV_SCALE", "DV_STATE"];

    /// <summary>The classes a descriptor reads inside a data value, which are not data values themselves.</summary>
    private static readonly string[] NestedTypes = ["CODE_PHRASE", "REFERENCE_RANGE", "TERM_MAPPING"];

    /// <summary>The registered members a descriptor leaves to a fragment: the value then needs one.</summary>
    private static readonly Dictionary<string, string[]> FragmentOnlyMembers = new(StringComparer.Ordinal)
    {
        ["DV_TEXT"] = ["hyperlink"],
        ["DV_CODED_TEXT"] = ["hyperlink"],
    };

    public static TheoryData<string> SampleTypes() => [.. Samples().Select(sample => sample.Type)];

    public static TheoryData<string> FragmentOnlyTypeNames() => [.. FragmentOnlyTypes];

    [Fact]
    public void GivenTheRegistry_WhenItsDataValueTypesAreClassified_ThenEachHasAFullSampleOrIsFragmentOnly()
    {
        IEnumerable<string> dataValues = RmTypeRegistry.All.Where(info => !info.IsAbstract && info.Conforms("DATA_VALUE")).Select(info => info.RmGenericName);
        string[] classified = [.. Samples().Select(sample => sample.Type).Concat(FragmentOnlyTypes).Order(StringComparer.Ordinal)];
        classified.ShouldBe([.. dataValues.Concat(NestedTypes).Distinct().Order(StringComparer.Ordinal)]);
    }

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void GivenASampleThatPopulatesEveryRegisteredMember_WhenRoundTripped_ThenTheFieldsAloneCarryIt(string type)
    {
        Sample sample = Samples().Single(candidate => candidate.Type == type);
        RmTypeRegistry.TryGetByClrType(sample.Subject.GetType(), out RmTypeInfo? info).ShouldBeTrue();
        info.RmGenericName.ShouldBe(type);
        info.Attributes.Where(attribute => !IsPopulated(attribute.Get(sample.Subject))).Select(attribute => attribute.Name)
            .ShouldBe(FragmentOnlyMembers.GetValueOrDefault(type, []));

        RoundTrip(sample.Element, sample.Value).ShouldNotContain(key => key.Contains("|raw", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DV_TEXT")]
    [InlineData("DV_CODED_TEXT")]
    public void GivenAFullSampleWithItsFragmentOnlyMembersPopulated_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(string type)
    {
        Sample sample = Samples().Single(candidate => candidate.Type == type);
        ((DvText)sample.Value).Hyperlink = new DvUri { Value = "http://x" };
        Write(sample.Element, sample.Value).RequiresFragment.ShouldBeTrue();
        RoundTrip(sample.Element, sample.Value).ShouldBe(["|raw"]);
    }

    [Theory]
    [MemberData(nameof(FragmentOnlyTypeNames))]
    public void GivenAFragmentOnlyType_WhenAFieldIsRead_ThenItIsUnknownSinceNoDescriptorReadsIt(string type)
    {
        SdtValueSlot slot = SdtValueSlot.Of(RmTypeRegistry.Get("ELEMENT").FindAttribute("value")!, type).ShouldNotBeNull();
        Read("state", """{ "": "x" }""", slot: slot).Refused().ShouldBe(Issue("unknown-key", "Unknown field.", 0));
    }

    private static bool IsPopulated(object? member) => member switch
    {
        null => false,
        byte[] => true,
        ICollection collection => collection.Count > 0,
        _ => true,
    };

    private static IEnumerable<Sample> Samples()
    {
        var text = new DvText
        {
            Value = "a",
            Formatting = "plain",
            Language = Phrase("ISO_639-1", "en", "English"),
            Encoding = Phrase("IANA_character-sets", "UTF-8"),
            Mappings = [new TermMapping { Match = '=', Target = Phrase("SNOMED-CT", "1"), Purpose = Coded("ext", "p", "Purpose") }],
        };
        yield return new("DV_TEXT", "text", text, text);
        yield return new("CODE_PHRASE", "text", text, text.Language);
        yield return new("TERM_MAPPING", "text", text, text.Mappings[0]);

        DvCodedText coded = Coded("SNOMED-CT", "123", "Heart");
        coded.DefiningCode!.PreferredTerm = "Cardiac";
        (coded.Formatting, coded.Language, coded.Encoding) = ("plain", Phrase("ISO_639-1", "en"), Phrase("IANA_character-sets", "UTF-8"));
        coded.Mappings = [new TermMapping { Match = '>', Target = Phrase("ICD-10", "I51") }];
        yield return new("DV_CODED_TEXT", "external_coded", coded, coded);

        DvQuantity quantity = Ordered(
            new DvQuantity { Magnitude = 7, Units = "kg", Precision = 0, UnitsSystem = "UCUM", UnitsDisplayName = "kilogram", Accuracy = 0.5, AccuracyIsPercent = true },
            new DvQuantity { Magnitude = 1, Units = "kg" },
            new DvQuantity { Magnitude = 9, Units = "kg" });
        yield return new("DV_QUANTITY", "quantity", quantity, quantity);
        yield return new("REFERENCE_RANGE", "quantity", quantity, quantity.OtherReferenceRanges![0]);

        yield return Of("DV_COUNT", "count", Ordered(new DvCount { Magnitude = 3, Accuracy = 1.0, AccuracyIsPercent = false }, new DvCount { Magnitude = 1 }, new DvCount { Magnitude = 5 }));
        yield return Of("DV_PROPORTION", "proportion", Ordered(
            new DvProportion { Numerator = 1, Denominator = 4, Type = 0, Precision = 2, Accuracy = 0.0, AccuracyIsPercent = false },
            new DvProportion { Numerator = 0, Denominator = 1, Type = 0 },
            new DvProportion { Numerator = 1, Denominator = 1, Type = 0 }));
        yield return Of("DV_ORDINAL", "ordinal", Ordered(Ordinal("local", "at0102", "Second", 2), Ordinal("local", "at0101", "First", 1), Ordinal("SNOMED-CT", "999", "Severe", 3)));
        yield return Of("DV_DATE", "date", Ordered(new DvDate { Value = "2020-02", Accuracy = new DvDuration { Value = "P1D" } }, new DvDate { Value = "2020" }, new DvDate { Value = "2021" }));
        yield return Of("DV_TIME", "time", Ordered(new DvTime { Value = "10:30", Accuracy = new DvDuration { Value = "PT1M" } }, new DvTime { Value = "10" }, new DvTime { Value = "11" }));
        yield return Of("DV_DATE_TIME", "date_time", Ordered(
            new DvDateTime { Value = "2020-01-01T10:00Z", Accuracy = new DvDuration { Value = "PT1S" } },
            new DvDateTime { Value = "2020-01-01T00:00Z" },
            new DvDateTime { Value = "2020-01-02T00:00Z" }));
        yield return Of("DV_DURATION", "duration", Ordered(
            new DvDuration { Value = "PT1H", Accuracy = 0.5, AccuracyIsPercent = true },
            new DvDuration { Value = "PT0S" },
            new DvDuration { Value = "PT2H" }));
        yield return Of("DV_IDENTIFIER", "identifier", new DvIdentifier { Id = "1", Type = "t", Issuer = "i", Assigner = "a" });
        yield return Of("DV_PARSABLE", "parsable", new DvParsable
        {
            Value = "x",
            Formalism = "text/plain",
            Charset = Phrase("IANA_character-sets", "UTF-8"),
            Language = Phrase("ISO_639-1", "en"),
        });
        yield return Of("DV_MULTIMEDIA", "multimedia", new DvMultimedia
        {
            Charset = Phrase("IANA_character-sets", "UTF-8"),
            Language = Phrase("ISO_639-1", "en"),
            AlternateText = "alt",
            Uri = new DvUri { Value = "http://x/a.png" },
            Data = [0, 1, 2],
            MediaType = Phrase("IANA_media-types", "image/png"),
            CompressionAlgorithm = Phrase("openehr", "zlib"),
            IntegrityCheck = [9],
            IntegrityCheckAlgorithm = Phrase("openehr", "SHA-1"),
            Thumbnail = new DvMultimedia { MediaType = Phrase("IANA_media-types", "image/png"), Size = 0 },
            Size = 3,
        });
        yield return Of("DV_BOOLEAN", "boolean", new DvBoolean { Value = false });
        yield return Of("DV_URI", "uri", new DvUri { Value = "http://x" });
        yield return Of("DV_EHR_URI", "ehr_uri", new DvEhrUri { Value = "ehr://1/x" });
        yield return Of("DV_INTERVAL", "date_interval", new DvInterval<DvDate>
        {
            Lower = new DvDate { Value = "2020" },
            Upper = new DvDate { Value = "2021" },
            LowerIncluded = true,
            UpperIncluded = false,
        });
    }

    /// <summary>Populates the ordered extras of <paramref name="value"/>: statuses, a normal range and one other reference range.</summary>
    private static T Ordered<T>(T value, DvOrdered low, DvOrdered high)
        where T : DvOrdered
    {
        value.NormalStatus = Phrase("openehr", "N");
        value.NormalRange = new DvInterval<DvOrdered> { Lower = low, Upper = high, LowerIncluded = true, UpperIncluded = true };
        value.OtherReferenceRanges =
        [
            new ReferenceRange<DvOrdered> { Meaning = Coded("local", "at1", "High"), Range = new DvInterval<DvOrdered> { Lower = high, UpperUnbounded = true } },
        ];
        if (value is DvQuantified quantified)
        {
            quantified.MagnitudeStatus = "<=";
        }

        return value;
    }

    private static Sample Of(string type, string element, object value) => new(type, element, value, value);

    /// <summary>A value of <paramref name="Element"/>'s slot and the instance of <paramref name="Type"/> inside it whose members are checked.</summary>
    private sealed record Sample(string Type, string Element, object Value, object Subject);
}
