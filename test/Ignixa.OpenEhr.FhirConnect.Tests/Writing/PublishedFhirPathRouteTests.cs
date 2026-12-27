// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Every production reader of the write-path subset goes through <see cref="PublishedFhirPathParser"/>. Each case uses
/// an input on which the legacy handwritten parser behaved observably differently (it accepted a 32-bit-overflowing
/// literal and reserved keywords as names), so a call site still reading the old grammar fails here.
/// </summary>
public sealed class PublishedFhirPathRouteTests
{
    private const string Overflowing = "code.coding.where(code=2147483648)";
    private const string OverflowMessage = "mapping 'test': where() compares with an integer outside the 32-bit range at position 23";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenAnOverflowingLiteral_WhenResolving_ThenTheWriterRefusesThePathWithThePositionedMessage()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, Overflowing + ".code", false, WriterSession.Origin).ShouldBeNull();

        var issue = _session.Issues[0];
        (issue.Code, issue.Message, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirPath, OverflowMessage, "Observation." + Overflowing + ".code"));

        // The published parser refuses the literal too, so no tree proves what the path addressed.
        _session.Issues.Skip(1).ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.ResourceWithheld);
        writer.Build().ShouldBeNull();
    }

    [Fact]
    public void GivenAnOverflowingLiteral_WhenReadingThePopulatedType_ThenThePathDoesNotParse()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "code.coding.code", "2147483648");

        writer.PopulatedTypeAt(writer.Root, "code.coding.where(code='2147483648')").ShouldBe("Coding");
        writer.PopulatedTypeAt(writer.Root, Overflowing).ShouldBeNull();
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAReservedNameBelowMeta_WhenResolving_ThenTheRefusedPathWithholdsTheResource()
    {
        // The parsed prefix stops at the resource's Meta, so whether the refused rest names a security label is unknown
        // and the write fails conservatively; legacy read div as an ordinary Meta element and did not withhold.
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "meta.div", false, WriterSession.Origin).ShouldBeNull();

        _session.Issues.Select(issue => (issue.Code, issue.Message)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirPath, "mapping 'test': the name at position 5 is a reserved FHIRPath keyword"),
            (FhirConnectIssueCodes.ResourceWithheld, "mapping 'test': security label could not be written; resource withheld"),
        ]);
        writer.Build().ShouldBeNull();
    }

    [Fact]
    public void GivenAnAnchoredMetaPathWithAnUnknownMember_WhenResolvingMappingChunks_ThenTheWriterWithholdsTheResource()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var spec = FhirPathSpec.Parse("$resource.meta.tag.unknown", out _).ShouldNotBeNull();

        writer.ResolveMappingTarget(writer.Root, spec.Chunks, WriterSession.Origin, cache: null, referenceLeaf: false).ShouldBeNull();

        _session.Issues.Select(issue => (issue.Code, issue.FhirPath)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirSchema, "Observation.meta.tag.unknown"),
            (FhirConnectIssueCodes.ResourceWithheld, "Observation.meta.tag.unknown"),
        ]);
        writer.Build().ShouldBeNull();
    }

    [Fact]
    public void GivenAnOverflowingLiteral_WhenKeyingAChunk_ThenTheTextIsTheKey()
    {
        new FhirPathChunk("a", "a.where(b=2147483647)").CacheKey(null).ShouldBe("a.where(b='2147483647')");
        new FhirPathChunk("a", "a.where(b=2147483648)").CacheKey(null).ShouldBe("a.where(b=2147483648)");
    }

    [Fact]
    public void GivenAnAnchoredOverflowingLiteral_WhenParsingTheSpec_ThenItIsRefusedAtTheSourcePosition()
    {
        FhirPathSpec.Parse("$resource.a.where(b=2147483648)", out var error).ShouldBeNull();
        error.ShouldBe("where() compares with an integer outside the 32-bit range at position 20");
        ForwardTargetPath.Resolve("$resource.a.where(b=2147483648)", ForwardTargetPath.Site.Resource, ForwardTargetPath.Site.Root)
            .Site.ShouldBe(ForwardTargetPath.Site.Invalid);
        ForwardTargetPath.Resolve("$resource.a.where(b=2147483647)", ForwardTargetPath.Site.Resource, ForwardTargetPath.Site.Root)
            .Site.ShouldBe(ForwardTargetPath.Site.Other);
    }

    // The deltas above, and the narrative shapes FhirPrimitiveLexicalTests now refuses by name, are the retired legacy
    // parser's acceptances (as recorded), not artifacts of the inputs.
    [Theory]
    [InlineData(Overflowing + ".code", null)]
    [InlineData(Overflowing, null)]
    [InlineData("meta.div", null)]
    [InlineData("a.div", null)]
    [InlineData("a.where(div='x')", null)]
    [InlineData("a.where(b=2147483648)", null)]
    [InlineData("$resource.a.where(b=2147483648)", 10)]
    public void GivenARouteDelta_WhenTheLegacyParserRecordedIt_ThenItAccepted(string text, int? start) =>
        FhirPathOutcome.Recorded(text, start).Error.ShouldBeNull();
}
