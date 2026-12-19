// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>The input checks that come before any template work: the JSON value's kind, then its size.</summary>
public class SdtStagingInputTests
{
    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenUndefinedJsonValue_WhenStaged_ThenInvalidShapeInsteadOfAnException(bool structured)
    {
        SdtStagingResult result = structured ? SdtStaging.Structured(default, Eva) : SdtStaging.Flat(default, Eva);

        result.Issue.ShouldBe(Issue("invalid-shape", "Invalid JSON shape."));
        result.Ledger.Work.ShouldBe(0);
    }

    [Fact]
    public void GivenUndefinedJsonValueAndATemplateWithoutItsOperationalTemplate_WhenStaged_ThenTheShapeIsRefusedFirst() =>
        SdtStaging.Flat(default, Detached()).Issue.ShouldBe(Issue("invalid-shape", "Invalid JSON shape."));

    [Fact]
    public void GivenOversizedInputAndATemplateWithoutItsOperationalTemplate_WhenStaged_ThenTheSizeIsRefusedBeforeTheTemplateIsIndexed()
    {
        using JsonDocument document = JsonDocument.Parse("""{ "obs_eva.en.v1/minimal:0/text": "t" }""");

        SdtStaging.Flat(document.RootElement, Detached(), new SdtFormatOptions { MaxInputBytes = 8 }).Issue.ShouldBe(Limit("input-limit"));
    }

    private static WebTemplate Detached() => new("t", "en", ["en"], Eva.Tree);
}
