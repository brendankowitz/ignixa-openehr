// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The per-call ceilings of reading a FHIR source (design §3), each at its value and one past it. Past a ceiling the
/// affected part is not read, with one positioned, value-free <c>input-limit</c> or <c>mapping-limit</c> issue, and
/// nothing throws. The expectations are literal values, independent of the production constants.
/// </summary>
public class SourceLimitTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void GivenASourceAroundFourMebibytes_WhenRead_ThenOnlyALargerOneIsRejected(int extra, bool read)
    {
        const string Prefix = """{"resourceType":"Patient","name":[{"text":" """;
        const string Suffix = "\"}]}";
        var prefix = Prefix.TrimEnd();
        var json = prefix + new string('a', (4 * 1024 * 1024) - prefix.Length - Suffix.Length + extra) + Suffix;

        var source = SourceFixture.Read(json);

        source.Entries.Count.ShouldBe(read ? 1 : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Resource")]);
        AssertRejected(source, read);
    }

    [Fact]
    public void GivenTextWhoseEscapedUtf8FormIsPastTheSize_WhenRead_ThenItIsMeasuredInWrittenBytes()
    {
        // 1 Mi characters that the default writer escapes to six bytes each: 6 MiB as written.
        var source = SourceFixture.Read(new JsonObject { ["resourceType"] = "Patient", ["name"] = new JsonArray(new JsonObject { ["text"] = new string('<', 1024 * 1024) }) });

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
    }

    [Theory]
    [InlineData(63, true)]
    [InlineData(64, false)]
    public void GivenJsonNestedAroundSixtyFourContainers_WhenRead_ThenOnlyDeeperIsRejected(int arrays, bool read)
    {
        // The resource object and the arrays below it: 64 containers, or 65.
        var json = """{"resourceType":"Patient","extra":""" + new string('[', arrays) + new string(']', arrays) + "}";

        var source = SourceFixture.Read(json);

        source.Entries.Count.ShouldBe(read ? 1 : 0);
        source.Codes().ShouldBe(read ? [(FhirConnectIssueCodes.InvalidValue, "Patient")] : [(FhirConnectIssueCodes.InputLimit, "Resource")]);
    }

    [Theory]
    [InlineData(65_531, true)]
    [InlineData(65_532, false)]
    public void GivenASourceAroundSixtyFiveThousandNodes_WhenRead_ThenOnlyMoreIsRejected(int strings, bool read)
    {
        // The object, resourceType, name, its one item, given and the strings: strings + 5 nodes.
        var source = SourceFixture.Read(Given(strings));

        source.Entries.Count.ShouldBe(read ? 1 : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Resource")]);
        AssertRejected(source, read);
    }

    public static TheoryData<string, bool> RawSourcesAroundTheCaps()
    {
        const string Prefix = """{"resourceType":"Patient","name":[{"text":" """;
        const string Suffix = "\"}]}";
        var prefix = Prefix.TrimEnd();
        string Sized(int extra) => prefix + new string('a', (4 * 1024 * 1024) - prefix.Length - Suffix.Length + extra) + Suffix;
        string Nested(int arrays) => """{"resourceType":"Patient","extra":""" + new string('[', arrays) + new string(']', arrays) + "}";
        return new()
        {
            { Sized(0), true },
            { Sized(1), false },
            { "  \n" + Sized(0).Replace(":", " : ", StringComparison.Ordinal) + "\n", true }, // Whitespace is not written.
            { Nested(63), true },
            { Nested(64), false },
            { Given(65_531), true },
            { Given(65_532), false },
        };
    }

    [Theory]
    [MemberData(nameof(RawSourcesAroundTheCaps))]
    public void GivenRawUtf8AroundEachCap_WhenRead_ThenOnlyInputPastACapIsRefused(string json, bool read)
    {
        var source = FhirSourceReader.Read(Encoding.UTF8.GetBytes(json), Ignixa.Abstractions.FhirVersion.R4, CancellationToken.None);

        source.Entries.Count.ShouldBe(read ? 1 : 0);
        if (!read)
        {
            source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        }
    }

    [Theory]
    [InlineData(1_024, true)]
    [InlineData(1_025, false)]
    public void GivenABundleAroundATenTwentyFourEntries_WhenRead_ThenOnlyMoreAreRejected(int entries, bool read)
    {
        var source = SourceFixture.Read(Bundle(entries, contained: 0));

        source.Entries.Count.ShouldBe(read ? entries : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
        AssertRejected(source, read);
    }

    [Theory]
    [InlineData(768, true)]
    [InlineData(769, false)]
    public void GivenContainedResources_WhenCountingResources_ThenTheyCountTowardsTheSameLimit(int entries, bool read)
    {
        var source = SourceFixture.Read(Bundle(entries, contained: 256));

        source.Entries.Count.ShouldBe(read ? entries : 0);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
    }

    [Theory]
    [InlineData(256, true)]
    [InlineData(257, false)]
    public void GivenAResourceContainingAroundTwoHundredFiftySixResources_WhenRead_ThenOnlyMoreRejectItsContainer(int contained, bool read)
    {
        var source = SourceFixture.Read(Bundle(2, contained));

        source.Entries.Count.ShouldBe(read ? 2 : 1);
        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Bundle.entry[0].resource.contained")]);
        source.Fidelity.ShouldBe(read ? Fidelity.Lossless : Fidelity.Unmapped);
        if (read)
        {
            source.Entries[0].Contained.Count.ShouldBe(256);
        }
    }

    [Fact]
    public void GivenFourThousandNinetySixReferenceAttempts_WhenOneMoreIsMade_ThenItIsRefusedOnceAndNoLaterOneIsReported()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","focus":[{"reference":"Patient/p"},{"reference":"Patient/missing"}]}}]}
            """);
        var focus = source.Select("focus", source.Entries[1].Element);
        source.Resolve(focus[1], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull(); // A miss is an attempt too.
        for (var attempt = 2; attempt <= 4_096; attempt++)
        {
            source.Resolve(focus[0], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        }

        source.Resolve(focus[0], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Resolve(focus[0], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Select("focus.resolve()", source.Entries[1].Element).ShouldBeEmpty();

        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.focus[1]"),
            (FhirConnectIssueCodes.MappingLimit, "Bundle.entry[1].resource.focus[0]"),
        ]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAChainOfReferences_WhenFollowedPastThirtyTwoActiveHops_ThenTheThirtyThirdIsRefused()
    {
        var entries = string.Join(",", Enumerable.Range(0, 35).Select(i =>
            $$$"""{"resource":{"resourceType":"Observation","id":"o{{{i}}}","status":"final","hasMember":[{"reference":"Observation/o{{{i + 1}}}"}]}}"""));
        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{{entries}}]}""");
        var trail = ReferenceTrail.Empty.Enter(source.Entries[0]);
        var hops = 0;
        for (var current = source.Entries[0]; ; hops++)
        {
            var member = source.Select("hasMember", current.Element).ShouldHaveSingleItem();
            if (source.Resolve(member, null, trail, SourceFixture.Origin) is not { } next)
            {
                break;
            }

            trail = trail.Enter(next);
            current = next;
        }

        hops.ShouldBe(32);
        trail.Hops.ShouldBe(32);
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "Bundle.entry[32].resource.hasMember[0]")]);
    }

    [Fact]
    public void GivenAChainReachedThroughABundleRootRead_WhenFollowed_ThenEnteringTheEntryIsNotAHop()
    {
        var entries = string.Join(",", Enumerable.Range(0, 35).Select(i =>
            $$$"""{"resource":{"resourceType":"Observation","id":"o{{{i}}}","status":"final","hasMember":[{"reference":"Observation/o{{{i + 1}}}"}]}}"""));
        var source = SourceFixture.Read($$"""{"resourceType":"Bundle","type":"collection","entry":[{{entries}}]}""");
        var start = source.TrySelectMatches("entry.resource.where(id = 'o0').hasMember", source.Root).ShouldNotBeNull().ShouldHaveSingleItem();
        var (member, trail) = (start.Element, start.Trail);
        var hops = 0;
        for (; ; hops++)
        {
            if (source.Resolve(member, null, trail, SourceFixture.Origin) is not { } next)
            {
                break;
            }

            trail = trail.Enter(next);
            member = source.Select("hasMember", next.Element).ShouldHaveSingleItem();
        }

        hops.ShouldBe(32);
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "Bundle.entry[32].resource.hasMember[0]")]);
    }

    [Fact]
    public void GivenAHugeUnmatchedLiteral_WhenResolvedRepeatedly_ThenEachResolutionIsChargedByItsLengthUntilTheWorkIsSpent()
    {
        // A 512 KiB urn:uuid literal that names no entry: each resolution costs 513 steps of the 250,000.
        var json = SourceFixture.Parse("""{"resourceType":"Observation","status":"final","focus":[{"reference":"urn:uuid:""" + new string('a', 512 * 1024) + "\"}]}");
        var source = SourceFixture.Read(json);
        var focus = source.Select("focus", source.Entries[0].Element).ShouldHaveSingleItem();

        var resolutions = 0;
        while (resolutions < 1_000 && !source.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.MappingLimit))
        {
            source.Resolve(focus, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
            resolutions++;
        }

        resolutions.ShouldBeInRange(480, 488);
        source.Resolve(focus, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.MappingLimit).ShouldBe(1);
    }

    [Fact]
    public void GivenTheSameLiteralResolvedFromTwoOrigins_WhenOneIsContained_ThenABareHashIsLookedUpPerOrigin()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Observation","id":"o","status":"final","focus":[{"reference":"#"}],
             "contained":[{"resourceType":"Observation","id":"c","status":"final","focus":[{"reference":"#"}]}]}
            """);
        var observation = source.Entries[0];

        source.Resolve(source.Select("focus", observation.Element)[0], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Resolve(source.Select("focus", observation.Contained[0].Element)[0], null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeSameAs(observation);
    }

    [Theory]
    [InlineData(1_025)]
    [InlineData(4_096)]
    public void GivenMoreReferencesThanTheMatchCap_WhenAReadResolvesThem_ThenNoneIsFollowed(int references)
    {
        var focus = string.Join(",", Enumerable.Repeat("""{"reference":"Patient/p"}""", references));
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","focus":[
            """ + focus + "]}}]}");
        var observation = source.Entries[1].Element;

        source.TrySelect("focus.resolve().id", observation).ShouldBeNull();

        // No resolution was spent on the refused read: the call's 4,096 are all still there.
        var reference = source.Select("focus.first()", observation).ShouldHaveSingleItem();
        for (var attempt = 1; attempt <= 4_096; attempt++)
        {
            source.Resolve(reference, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        }

        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "focus.resolve().id")]);
    }

    [Fact]
    public void GivenTargetsPastTheMatchCapFromSeveralFoci_WhenResolved_ThenFollowingStopsAtTheTargetPastTheCap()
    {
        // r has two members, each with 600 focus references: the 1,025th target stops the read, so 2 + 1,025 references
        // are followed, not 2 + 1,200.
        var focus = string.Join(",", Enumerable.Repeat("""{"reference":"Patient/p"}""", 600));
        string Member(string id) => """{"resource":{"resourceType":"Observation","id":" """.TrimEnd() + id + "\",\"status\":\"final\",\"focus\":[" + focus + "]}}";
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","id":"r","status":"final","hasMember":[{"reference":"Observation/a"},{"reference":"Observation/b"}]}},
            """ + Member("a") + "," + Member("b") + "]}");
        var report = source.Entries[1].Element;

        source.TrySelect("hasMember.resolve().focus.resolve().id", report).ShouldBeNull();

        var reference = source.Select("hasMember.first()", report).ShouldHaveSingleItem();
        for (var attempt = 1; attempt <= 4_096 - 1_027; attempt++)
        {
            source.Resolve(reference, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        }

        source.Resolve(reference, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
    }

    [Theory]
    [InlineData(1_024, true)]
    [InlineData(1_025, false)]
    public void GivenAReadAroundTenTwentyFourMatches_WhenEvaluated_ThenOnlyMoreIsRefused(int strings, bool read)
    {
        var source = SourceFixture.Read(Given(strings));

        var matches = source.TrySelect("name.given", source.Entries[0].Element);

        if (read)
        {
            matches.ShouldNotBeNull().Count.ShouldBe(strings);
        }
        else
        {
            matches.ShouldBeNull();
        }

        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.MappingLimit, "name.given")]);
    }

    [Fact]
    public void GivenWorkForOnlyTheFirstResolution_WhenReadingTwoTargets_ThenNoPartialListIsReturned()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","focus":[{"reference":"Patient/p"},{"reference":"Patient/p"}]}}]}
            """);
        var observation = source.Entries[1].Element;
        // Six steps to select focus, two for its first member check, one for the first resolution.
        source.Work.TrySpend(SourceLimits.MaxWork - 9).ShouldBeTrue();

        source.TrySelect("focus.resolve()", observation).ShouldBeNull();
        source.TrySelect("id", observation).ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "Bundle.entry[1].resource.focus[1]")]);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public void GivenReadsSpendingTheWorkBudget_WhenItIsExactlySpent_ThenTheNextReadIsRefusedOnceAndLaterReadsSilently(int remaining, bool bothFit)
    {
        // Each read pays for the visit, child, node, result and member check. The cold schema lookup costs one more.
        var source = SourceFixture.Read("""{"resourceType":"Patient","id":"p"}""");
        var patient = source.Entries[0].Element;
        var query = source.Compile("id", SourceFixture.Origin).ShouldNotBeNull();
        var scope = new SourceScope(patient, patient);
        source.Work.TrySpend(SourceLimits.MaxWork - remaining).ShouldBeTrue();
        source.Evaluate(query, patient, scope, ReferenceTrail.Empty, SourceFixture.Origin).ShouldNotBeNull();
        (source.Evaluate(query, patient, scope, ReferenceTrail.Empty, SourceFixture.Origin) is not null).ShouldBe(bothFit);

        source.Evaluate(query, patient, scope, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();
        source.Evaluate(query, patient, scope, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeNull();

        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "id")]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenInsufficientWorkForAnInlineSuffix_WhenReadingIt_ThenTheLimitIsReportedBeforeTheSchemaMiss()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","contained":[{"resourceType":"Observation","id":"c"}]}""");
        // Six steps select and check contained; two visit and evaluate notte. The ninth inspects its input,
        // leaving nothing for the uncached lookup on the concrete Observation.
        source.Work.TrySpend(SourceLimits.MaxWork - 9).ShouldBeTrue();

        source.TrySelect("contained.notte", source.Entries[0].Element).ShouldBeNull();

        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "contained.notte")]);
    }

    [Theory]
    [InlineData(4_096, true)]
    [InlineData(4_097, false)]
    public void GivenAnExpressionAroundFourThousandNinetySixCharacters_WhenCompiled_ThenOnlyALongerOneIsRefused(int length, bool compiles)
    {
        const string Head = "code.where(text = '";
        var expression = Head + new string('a', length - Head.Length - 2) + "')";

        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final"}""");

        (source.Compile(expression, SourceFixture.Origin) is not null).ShouldBe(compiles);
        source.Issues.Select(issue => issue.Code).ShouldBe(compiles ? [] : [FhirConnectIssueCodes.FhirPath]);
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    public void GivenAnExpressionAroundSixtyFourSteps_WhenCompiled_ThenOnlyALongerOneIsRefused(int steps, bool compiles)
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final"}""");

        (source.Compile(string.Join('.', Enumerable.Repeat("extension", steps)), SourceFixture.Origin) is not null).ShouldBe(compiles);
        source.Issues.Select(issue => issue.Code).ShouldBe(compiles ? [] : [FhirConnectIssueCodes.FhirPath]);
    }

    [Theory]
    [InlineData("code/*'*/.where(", "comment")]
    [InlineData("code//'\n.where(", "comment")]
    [InlineData("code.`text`.where(", "delimited identifier")]
    [InlineData("code.where(text = \"x\").where(", "delimited identifier")]
    public void GivenAQuotingFormThePrecheckCannotFollow_WhenItHidesDeepNesting_ThenItIsRefusedBeforeParsing(string head, string reason)
    {
        // Past the comment or quote, parentheses nest 200 deep: never handed to the parser.
        var expression = head + new string('(', 200) + "text = 'a'" + new string(')', 200) + ")";
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final"}""");

        source.Compile(expression, SourceFixture.Origin).ShouldBeNull();

        var issue = source.Issues.ShouldHaveSingleItem();
        issue.Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
        issue.Message.ShouldContain(reason);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public void GivenNestedParentheses_WhenCompiled_ThenDeepNestingIsRefusedBeforeParsing(int depth, bool compiles)
    {
        var expression = "code.where(" + new string('(', depth - 1) + "text = 'a'" + new string(')', depth - 1) + ")";
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final"}""");

        (source.Compile(expression, SourceFixture.Origin) is not null).ShouldBe(compiles);
        source.Issues.Select(issue => issue.Code).ShouldBe(compiles ? [] : [FhirConnectIssueCodes.FhirPath]);
        if (!compiles)
        {
            SourceQuery.TryCompile(expression, UnexpectedStackCheck, out _, out var problem).ShouldBeFalse();
            problem.ShouldBe("has more than 6 levels of parenthesis nesting");
        }
    }

    [Theory]
    [InlineData("code[0]", "uses an indexer or an operator outside the supported where criteria")]
    [InlineData("code.where(text = {})", "uses a brace, which the read dialect does not allow")]
    [InlineData("code.where((text[0]) = {})", "uses an indexer or an operator outside the supported where criteria")]
    public void GivenAnUnsupportedDelimiter_WhenCompiled_ThenItIsRefusedByThePrecheck(string expression, string reason)
    {
        SourceQuery.TryCompile(expression, UnexpectedStackCheck, out _, out var problem).ShouldBeFalse();
        problem.ShouldBe(reason);
    }

    [Fact]
    public void GivenAnUnmatchedCloserBeforeGrouping_WhenCompiled_ThenItCannotReduceTheDepth()
    {
        SourceQuery.TryCompile(")(code)", UnexpectedStackCheck, out _, out var problem).ShouldBeFalse();
        problem.ShouldBe("does not parse as FHIRPath");
    }

    [Fact]
    public void GivenAValidRead_WhenTheStackCheckFails_ThenItReturnsTheFixedParseRefusal()
    {
        SourceQuery.TryCompile("code", static () => true, out _, out _).ShouldBeTrue();
        SourceQuery.TryCompile("code", static () => false, out _, out var problem).ShouldBeFalse();
        problem.ShouldBe("does not parse as FHIRPath");
    }

    [Fact]
    public void GivenBracketsInAString_WhenCompiled_ThenTheyDoNotCountTowardsTheNestingLimit()
    {
        SourceQuery.TryCompile("""code.where(text = '\'((((((([{}]')""", out _, out _).ShouldBeTrue();
    }

    [Fact]
    public void GivenEscapedQuotesAroundDeepGrouping_WhenCompiled_ThenTheGroupingStillCounts()
    {
        const string Expression = """where(a = '\'' + ((((((((b)))))))) + '\'')""";
        SourceQuery.TryCompile(Expression, UnexpectedStackCheck, out _, out var problem).ShouldBeFalse();
        problem.ShouldBe("has more than 6 levels of parenthesis nesting");
    }

    private static bool UnexpectedStackCheck() => throw new InvalidOperationException("The input must be refused before checking the stack for parsing.");

    [Theory]
    [InlineData(253, 254)]
    [InlineData(254, 255)]
    [InlineData(300, 255)]
    public void GivenMoreIssuesThanAreListed_WhenRead_ThenTheLastSlotSaysSoAndFidelityStillCountsThem(int unknown, int listed)
    {
        var json = new JsonObject { ["resourceType"] = "Patient" };
        for (var i = 0; i < unknown; i++)
        {
            json["x" + i] = i;
        }

        json["_active"] = 5; // A malformed element after the unknown members: counted Unmapped even when not listed.
        var source = SourceFixture.Read(json);

        // 254 issues are listed, then the summary; the 256th slot is kept for a limit failure.
        source.Issues.Count.ShouldBe(listed);
        source.Issues.Take(254).ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.InvalidValue);
        source.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.InputLimit).ShouldBe(unknown + 1 > 254 ? 1 : 0);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
        source.Entries.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(1_024, true)]
    [InlineData(1_025, false)]
    public void GivenRequestOnlyEntriesAroundTenTwentyFour_WhenRead_ThenEachEntryTakesASlotAndOnlyMoreAreRejected(int entries, bool read)
    {
        var list = Enumerable.Range(0, entries).Select(_ => """{"request":{"method":"GET","url":"Patient/p"}}""");
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"batch","entry":[""" + string.Join(",", list) + "]}");

        source.Codes().ShouldBe(read ? [] : [(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
        source.Select("entry").Count.ShouldBe(read ? entries : 0);
    }

    [Fact]
    public void GivenEntriesOfNestedBundles_WhenCounted_ThenTheyShareTheOneLimit()
    {
        // 2 outer entries, each a Bundle of 511 request-only entries: 1,024 slots, then one more.
        var inner = """{"resourceType":"Bundle","type":"batch","entry":[""" + string.Join(",", Enumerable.Repeat("""{"request":{"method":"GET","url":"Patient/p"}}""", 511)) + "]}";
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":""" + inner + "},{\"resource\":" + inner + "},{\"request\":{\"method\":\"GET\",\"url\":\"Patient/p\"}}]}");

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Bundle.entry")]);
    }

    [Fact]
    public void GivenAFloodOfIssuesBeforeTheEntryLimit_WhenRead_ThenThePositionedLimitIssueIsStillListed()
    {
        var json = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "batch" };
        for (var i = 0; i < 255; i++)
        {
            json["x" + i] = i;
        }

        json["entry"] = new JsonArray([.. Enumerable.Range(0, 1_025).Select(_ => (JsonNode)new JsonObject { ["request"] = new JsonObject { ["method"] = "GET", ["url"] = "Patient/p" } })]);
        var source = SourceFixture.Read(json);

        source.Issues.Count.ShouldBe(256);
        source.Issues.Take(254).ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.InvalidValue);
        source.Codes()[254].ShouldBe((FhirConnectIssueCodes.InputLimit, null)); // The summary.
        var limit = source.Issues[255];
        (limit.Code, limit.FhirPath, limit.Severity).ShouldBe((FhirConnectIssueCodes.InputLimit, "Bundle.entry", FhirConnectIssueSeverity.Error));
        source.Entries.ShouldBeEmpty();
    }

    private static string Given(int strings) =>
        """{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat("\"a\"", strings)) + "]}]}";

    private static void AssertRejected(FhirSource source, bool read)
    {
        source.Fidelity.ShouldBe(read ? Fidelity.Lossless : Fidelity.Unmapped);
        source.HasFatal.ShouldBeFalse();
        if (!read)
        {
            source.Issues.ShouldHaveSingleItem().Severity.ShouldBe(FhirConnectIssueSeverity.Error);
            source.Select("entry.resource").ShouldBeEmpty();
        }
    }

    private static string Bundle(int entries, int contained)
    {
        var containedJson = contained == 0 ? string.Empty
            : ",\"contained\":[" + string.Join(",", Enumerable.Range(0, contained).Select(i => $$"""{"resourceType":"Patient","id":"c{{i}}"}""")) + "]";
        var list = Enumerable.Range(0, entries).Select(i => $$$"""{"resource":{"resourceType":"Observation","status":"final"{{{(i == 0 ? containedJson : string.Empty)}}}}}""");
        return """{"resourceType":"Bundle","type":"collection","entry":[""" + string.Join(",", list) + "]}";
    }
}
