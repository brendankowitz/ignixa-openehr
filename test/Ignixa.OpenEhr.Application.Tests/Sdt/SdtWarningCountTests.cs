// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// <see cref="SdtWarningCount"/> counts the reads' and the web templates' warnings with one allowlist in one order: the five
/// read codes, the eight web template codes, then <c>other</c>, so at most fourteen counts whatever the warnings.
/// </summary>
public sealed class SdtWarningCountTests
{
    [Fact]
    public void GivenTheSharedAllowlist_WhenListed_ThenItIsTheReadCodesThenTheWebTemplateCodes()
    {
        SdtWarningCount.Codes.ShouldBe(
            [
                "context-overridden",
                "context-unused",
                "assumed-reference",
                "assumed-terminology",
                "defaulted-time",
                "unaddressable-children",
                "unapplied-template-constraint",
                "no-template-language",
                "missing-term",
                "duplicate-term-binding",
                "unrecognised-code-reference",
                "unrepresented-constraint",
                "diagnostic-limit",
            ]);
    }

    [Fact]
    public void GivenEveryKnownCodeAndUnknownOnesInEitherSource_WhenCounted_ThenFourteenCountsInTheSharedOrder()
    {
        // Each source carries codes of the other's group too, in reverse order: the order is the allowlist's, not the source's.
        SdtIssue[] reads =
        [
            Read("diagnostic-limit"), Read("missing-term"), Read("secret-read-code"), Read("defaulted-time"), Read("context-overridden"),
        ];
        WebTemplateIssue[] webTemplate =
        [
            WebTemplateWarning("unrepresented-constraint"), WebTemplateWarning("unrecognised-code-reference"),
            WebTemplateWarning("duplicate-term-binding"), WebTemplateWarning("no-template-language"),
            WebTemplateWarning("unapplied-template-constraint"), WebTemplateWarning("unaddressable-children"),
            WebTemplateWarning("assumed-terminology"), WebTemplateWarning("assumed-reference"), WebTemplateWarning("context-unused"),
            WebTemplateWarning("secret-parser-code"),
        ];

        SdtWarningCount.Of(reads, webTemplate).ShouldBe(
            [
                new SdtWarningCount("context-overridden", 1),
                new SdtWarningCount("context-unused", 1),
                new SdtWarningCount("assumed-reference", 1),
                new SdtWarningCount("assumed-terminology", 1),
                new SdtWarningCount("defaulted-time", 1),
                new SdtWarningCount("unaddressable-children", 1),
                new SdtWarningCount("unapplied-template-constraint", 1),
                new SdtWarningCount("no-template-language", 1),
                new SdtWarningCount("missing-term", 1),
                new SdtWarningCount("duplicate-term-binding", 1),
                new SdtWarningCount("unrecognised-code-reference", 1),
                new SdtWarningCount("unrepresented-constraint", 1),
                new SdtWarningCount("diagnostic-limit", 1),
                new SdtWarningCount(SdtWarningCount.Other, 2),
            ]);
    }

    [Fact]
    public void GivenManyDistinctUnknownCodes_WhenCounted_ThenTheyAreOneOtherCount()
    {
        SdtIssue[] reads = [.. Enumerable.Range(0, 20).Select(i => Read($"read-code-{i}"))];
        WebTemplateIssue[] webTemplate = [.. Enumerable.Range(0, 20).Select(i => WebTemplateWarning($"parser-code-{i}"))];

        SdtWarningCount.Of(reads, webTemplate).ShouldBe([new SdtWarningCount(SdtWarningCount.Other, 40)]);
    }

    [Fact]
    public void GivenOneCodeRepeatedInBothSources_WhenCounted_ThenItsCountsAreSummedIntoOne()
    {
        SdtIssue[] reads = [Read("defaulted-time"), Read("missing-term"), Read("defaulted-time")];
        WebTemplateIssue[] webTemplate = [WebTemplateWarning("missing-term"), WebTemplateWarning("missing-term"), WebTemplateWarning("defaulted-time")];

        SdtWarningCount.Of(reads, webTemplate).ShouldBe([new SdtWarningCount("defaulted-time", 3), new SdtWarningCount("missing-term", 3)]);
    }

    [Fact]
    public void GivenReadErrorsAmongTheWarnings_WhenCounted_ThenOnlyTheWarningsAreCounted()
    {
        SdtIssue[] reads = [Read("defaulted-time"), new SdtIssue("/", "defaulted-time", "m", SdtIssueSeverity.Error), new SdtIssue("/", "unknown-key", "m", SdtIssueSeverity.Error)];

        SdtWarningCount.Of(reads, []).ShouldBe([new SdtWarningCount("defaulted-time", 1)]);
    }

    [Fact]
    public void GivenNoWarnings_WhenCounted_ThenThereAreNoCounts()
    {
        SdtWarningCount.Of([], []).ShouldBeEmpty();
    }

    private static SdtIssue Read(string code) => new("/secret/path", code, "secret message", SdtIssueSeverity.Warning);

    private static WebTemplateIssue WebTemplateWarning(string code) => new("/secret/path", code, "secret message");
}
