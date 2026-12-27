// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The <c>OpenEhr-Sdt-Warnings</c> response header, read from a bodyless 204 so that only the header is under test. Parsing is
/// tolerant: what cannot be read is skipped, and the response still succeeds.
/// </summary>
public sealed class SdtWarningsTests
{
    private const string HeaderName = "OpenEhr-Sdt-Warnings";

    [Fact]
    public async Task GivenNoHeader_WhenTheResponseIsRead_ThenSdtWarningsIsNull()
    {
        OpenEhrResponse response = await DeleteAnsweredWith(null);

        response.SdtWarnings.ShouldBeNull();
    }

    [Fact]
    public async Task GivenKnownCodes_WhenTheResponseIsRead_ThenEachPairIsKeptInReceivedOrder()
    {
        OpenEhrResponse response = await DeleteAnsweredWith("context-overridden=2, assumed-terminology=1, diagnostic-limit=1");

        OpenEhrSdtWarnings warnings = response.SdtWarnings.ShouldNotBeNull();
        warnings.Warnings.ShouldBe(
        [
            new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.ContextOverridden, 2),
            new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.AssumedTerminology, 1),
            new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.DiagnosticLimit, 1),
        ]);
        warnings.GetCount(OpenEhrSdtWarningCodes.ContextOverridden).ShouldBe(2);
        warnings.GetCount(OpenEhrSdtWarningCodes.MissingTerm).ShouldBe(0);
    }

    [Fact]
    public async Task GivenOtherAndUnknownCodes_WhenTheResponseIsRead_ThenTheyAreKeptVerbatim()
    {
        OpenEhrResponse response = await DeleteAnsweredWith("other=3,Future-Code_v2=7");

        OpenEhrSdtWarnings warnings = response.SdtWarnings.ShouldNotBeNull();
        warnings.Warnings.ShouldBe([new OpenEhrSdtWarning(OpenEhrSdtWarningCodes.Other, 3), new OpenEhrSdtWarning("Future-Code_v2", 7)]);
        warnings.GetCount("future-code_v2").ShouldBe(0);
    }

    [Fact]
    public async Task GivenEveryKnownCode_WhenTheResponseIsRead_ThenTheConstantsMatchTheServersSpelling()
    {
        string[] codes =
        [
            OpenEhrSdtWarningCodes.ContextOverridden, OpenEhrSdtWarningCodes.ContextUnused, OpenEhrSdtWarningCodes.AssumedReference,
            OpenEhrSdtWarningCodes.AssumedTerminology, OpenEhrSdtWarningCodes.DefaultedTime, OpenEhrSdtWarningCodes.UnaddressableChildren,
            OpenEhrSdtWarningCodes.UnappliedTemplateConstraint, OpenEhrSdtWarningCodes.NoTemplateLanguage, OpenEhrSdtWarningCodes.MissingTerm,
            OpenEhrSdtWarningCodes.DuplicateTermBinding, OpenEhrSdtWarningCodes.UnrecognisedCodeReference,
            OpenEhrSdtWarningCodes.UnrepresentedConstraint, OpenEhrSdtWarningCodes.DiagnosticLimit, OpenEhrSdtWarningCodes.Other,
        ];

        codes.ShouldBe(
        [
            "context-overridden", "context-unused", "assumed-reference", "assumed-terminology", "defaulted-time", "unaddressable-children",
            "unapplied-template-constraint", "no-template-language", "missing-term", "duplicate-term-binding", "unrecognised-code-reference",
            "unrepresented-constraint", "diagnostic-limit", "other",
        ]);
        OpenEhrResponse response = await DeleteAnsweredWith(string.Join(", ", codes.Select((code, i) => code + "=" + (i + 1))));
        response.SdtWarnings.ShouldNotBeNull().Warnings.Select(w => w.Code).ShouldBe(codes);
    }

    [Fact]
    public async Task GivenMalformedPairs_WhenTheResponseIsRead_ThenOnlyTheWellFormedOnesAreKept()
    {
        OpenEhrResponse response = await DeleteAnsweredWith(
            "missing-term, =4, context-unused=, defaulted-time=x, assumed-reference=-1, cycle=+2, a b=1, wide=1 2, é=1, "
            + "huge=99999999999999999999, ,, x=1=2, \"q\"=1, missing-term=5, max=9223372036854775807, tabbed\t=\t6, zero=0");

        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe(
        [
            new OpenEhrSdtWarning("missing-term", 5),
            new OpenEhrSdtWarning("max", long.MaxValue),
            new OpenEhrSdtWarning("tabbed", 6),
            new OpenEhrSdtWarning("zero", 0),
        ]);
    }

    [Fact]
    public async Task GivenOnlyMalformedPairs_WhenTheResponseIsRead_ThenTheHeaderIsPresentWithNoWarnings()
    {
        OpenEhrResponse response = await DeleteAnsweredWith("not a pair");

        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheSameCodeTwice_WhenCounted_ThenGetCountSumsThemAndSaturates()
    {
        OpenEhrResponse response = await DeleteAnsweredWith("missing-term=2, missing-term=3, other=9223372036854775807, other=1");

        OpenEhrSdtWarnings warnings = response.SdtWarnings.ShouldNotBeNull();
        warnings.Warnings.Count.ShouldBe(4);
        warnings.GetCount("missing-term").ShouldBe(5);
        warnings.GetCount("other").ShouldBe(long.MaxValue);
    }

    [Fact]
    public async Task GivenRepeatedHeaderLines_WhenTheResponseIsRead_ThenTheyAreReadAsOneCommaJoinedList()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
            r.Headers.TryAddWithoutValidation(HeaderName, ["missing-term=1", "other=2"]));

        OpenEhrResponse response = await TestClient.Create(handler).DeleteCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe([new OpenEhrSdtWarning("missing-term", 1), new OpenEhrSdtWarning("other", 2)]);
    }

    [Fact]
    public async Task GivenMoreThan64Pairs_WhenTheResponseIsRead_ThenOnlyTheFirst64AreKept()
    {
        OpenEhrResponse response = await DeleteAnsweredWith(string.Join(", ", Enumerable.Range(1, 70).Select(i => "c" + i + "=" + i)));

        IReadOnlyList<OpenEhrSdtWarning> warnings = response.SdtWarnings.ShouldNotBeNull().Warnings;
        warnings.Count.ShouldBe(64);
        warnings[^1].ShouldBe(new OpenEhrSdtWarning("c64", 64));
    }

    [Fact]
    public async Task GivenAHeaderLongerThan4KiB_WhenTheResponseIsRead_ThenOnlyPairsWhollyWithinTheFirst4KiBAreKept()
    {
        // A 4089-character pair, then one that straddles the 4096th character: it is not read as "late=1".
        string value = "p" + new string('a', 4086) + "=1, late=12345";

        OpenEhrResponse response = await DeleteAnsweredWith(value);

        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe([new OpenEhrSdtWarning("p" + new string('a', 4086), 1)]);
    }

    [Fact]
    public async Task GivenAHugeHeaderWithNoSeparator_WhenTheResponseIsRead_ThenNothingIsKeptAndTheCallSucceeds()
    {
        OpenEhrResponse response = await DeleteAnsweredWith("x=" + new string('1', 100_000));

        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAWarningsHeader_WhenAWrappedResponseIsMade_ThenTheWarningsAreCarriedOver()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
            r.Headers.TryAddWithoutValidation(HeaderName, "context-unused=1"));

        OpenEhrWriteResponse<Rm.Composition> response = await TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition());

        response.SdtWarnings.ShouldNotBeNull().GetCount("context-unused").ShouldBe(1);
    }

    private static Task<OpenEhrResponse> DeleteAnsweredWith(string? header)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
        {
            if (header is not null)
            {
                r.Headers.TryAddWithoutValidation(HeaderName, header);
            }
        });
        return TestClient.Create(handler).DeleteCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);
    }
}
