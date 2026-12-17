// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>TOP, VERSION and VERSIONED_OBJECT containment, and class standard predicates.</summary>
public class TopAndVersionTests
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    [Theory]
    [InlineData("SELECT TOP 5 c FROM COMPOSITION c", 5, null, false, "SELECT TOP 5 c FROM COMPOSITION c")]
    [InlineData("select top 10 backward c/a from COMPOSITION c", 10, AqlTopDirection.Backward, false, "SELECT TOP 10 BACKWARD c/a FROM COMPOSITION c")]
    [InlineData("SELECT DISTINCT TOP 2 Forward c FROM COMPOSITION c ORDER BY c/a DESC", 2, AqlTopDirection.Forward, true, "SELECT DISTINCT TOP 2 FORWARD c FROM COMPOSITION c ORDER BY c/a DESC")]
    [InlineData("SELECT TOP 3 forward FROM COMPOSITION forward", 3, null, false, "SELECT TOP 3 forward FROM COMPOSITION forward")]
    [InlineData("SELECT TOP 3 backward/a, backward FROM COMPOSITION backward", 3, null, false, "SELECT TOP 3 backward/a, backward FROM COMPOSITION backward")]
    [InlineData("SELECT TOP 3 forward AS f FROM COMPOSITION forward", 3, null, false, "SELECT TOP 3 forward AS f FROM COMPOSITION forward")]
    [InlineData("SELECT TOP 3 forward[at0001] FROM COMPOSITION forward", 3, null, false, "SELECT TOP 3 forward[at0001] FROM COMPOSITION forward")]
    public void GivenTop_WhenParsed_ThenTopNodeCarriesCountAndDirectionAndRoundTrips(string text, int count, AqlTopDirection? direction, bool distinct, string canonical)
    {
        AqlQuery query = Aql.Parse(text);

        AqlTop top = query.Select.Top.ShouldNotBeNull();
        top.Count.ShouldBe(count);
        top.Direction.ShouldBe(direction);
        query.Select.Distinct.ShouldBe(distinct);
        query.Limit.ShouldBeNull();
        query.ToString().ShouldBe(canonical);
        Aql.Parse(canonical).ToString().ShouldBe(canonical);
    }

    [Fact]
    public void GivenTop_WhenParsed_ThenItsPositionIsTheTopKeyword()
    {
        Aql.Parse("SELECT DISTINCT TOP 5 c FROM COMPOSITION c").Select.Top!.Position.ShouldBe(new AqlPosition(1, 17));
    }

    [Fact]
    public void GivenQueryWithoutTop_WhenParsed_ThenTopIsNull()
    {
        Aql.Parse("SELECT c FROM COMPOSITION c LIMIT 5 OFFSET 1").Select.Top.ShouldBeNull();
    }

    [Theory]
    [InlineData("SELECT TOP 0 c FROM COMPOSITION c", 12, "TOP takes an integer of at least 1, found '0'.")]
    [InlineData("SELECT TOP c FROM COMPOSITION c", 12, "TOP takes an integer of at least 1, found 'c'.")]
    [InlineData("SELECT TOP -1 c FROM COMPOSITION c", 12, "TOP takes an integer of at least 1, found '-'.")]
    [InlineData("SELECT TOP 2.5 c FROM COMPOSITION c", 12, "TOP takes an integer of at least 1, found '2.5'.")]
    [InlineData("SELECT TOP 5 c FROM COMPOSITION c LIMIT 5", 35, "TOP cannot be combined with LIMIT; use one or the other.")]
    [InlineData("SELECT TOP 5 c FROM COMPOSITION c OFFSET 5", 35, "OFFSET requires a preceding LIMIT.")]
    [InlineData("SELECT TOP 5 DISTINCT c FROM COMPOSITION c", 14, "Expected a variable or identified path, found 'DISTINCT'.")]
    public void GivenMalformedTop_WhenParsed_ThenSingleSyntaxIssueHasPositionAndMessage(string text, int column, string message)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldBe(message);
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Fact]
    public void GivenTopAndLimit_WhenQueryConstructed_ThenItIsRejected()
    {
        AqlSelect select = new AqlSelect(false, new AqlTop(5, null, At), [Column()], At);

        Should.Throw<ArgumentException>(() => new AqlQuery(select, new AqlClassExpression("COMPOSITION", "c", null, null, null, At), null, [], 5, null, At))
            .ParamName.ShouldBe("limit");
    }

    [Fact]
    public void GivenOriginalSelectConstructor_WhenUsed_ThenTopIsNull()
    {
        new AqlSelect(true, [Column()], At).Top.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenTopBelowOne_WhenConstructed_ThenItIsRejected(int count)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new AqlTop(count, null, At)).ParamName.ShouldBe("count");
    }

    [Fact]
    public void GivenUndefinedTopDirection_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new AqlTop(1, (AqlTopDirection)7, At)).ParamName.ShouldBe("direction");
    }

    [Theory]
    [InlineData("SELECT v/commit_audit/time_committed/value FROM EHR e CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c", AqlVersionSelector.LatestVersion, "EHR e CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c")]
    [InlineData("SELECT v FROM EHR e CONTAINS version v[all_versions]", AqlVersionSelector.AllVersions, "EHR e CONTAINS VERSION v[ALL_VERSIONS]")]
    [InlineData("SELECT v FROM VERSION v [ Latest_Version ] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]", AqlVersionSelector.LatestVersion, "VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]")]
    public void GivenVersionSelector_WhenParsed_ThenVersionClassCarriesTheSelector(string text, AqlVersionSelector selector, string from)
    {
        AqlQuery query = Aql.Parse(text);

        AqlClassExpression version = Classes(query.From).Single(c => c.RmType == "VERSION");
        version.VersionSelector.ShouldBe(selector);
        version.StandardPredicate.ShouldBeNull();
        version.ArchetypeId.ShouldBeNull();
        query.From.ToString().ShouldBe(from);
    }

    [Fact]
    public void GivenVersionStandardPredicate_WhenParsed_ThenItIsTheVersionStandardPredicate()
    {
        AqlQuery query = Aql.Parse(
            "SELECT c FROM EHR e CONTAINS VERSION v[commit_audit/time_committed/value > '2021-01-01' and lifecycle_state/defining_code/code_string = $s] CONTAINS COMPOSITION c");

        AqlClassExpression version = Classes(query.From).Single(c => c.RmType == "VERSION");
        AqlPredicate predicate = version.StandardPredicate.ShouldNotBeNull();
        predicate.Comparisons.Length.ShouldBe(2);
        version.VersionSelector.ShouldBeNull();
        query.From.ToString().ShouldBe(
            "EHR e CONTAINS VERSION v[commit_audit/time_committed/value>'2021-01-01' and lifecycle_state/defining_code/code_string=$s] CONTAINS COMPOSITION c");
    }

    [Fact]
    public void GivenVersionedObjectContainingVersion_WhenParsed_ThenBothAreOrdinaryClasses()
    {
        AqlQuery query = Aql.Parse("SELECT vo/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT vo CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c");

        Classes(query.From).Select(c => c.RmType).ShouldBe(["EHR", "VERSIONED_OBJECT", "VERSION", "COMPOSITION"]);
        query.ToString().ShouldBe("SELECT vo/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT vo CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c");
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c[uid/value='8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1']", "COMPOSITION c[uid/value='8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1']")]
    [InlineData("SELECT c FROM COMPOSITION c[uid/value = $uid]", "COMPOSITION c[uid/value=$uid]")]
    [InlineData("SELECT c FROM EHR e CONTAINS COMPOSITION c[name/value='x' and uid/value!=$u]", "EHR e CONTAINS COMPOSITION c[name/value='x' and uid/value!=$u]")]
    public void GivenClassStandardPredicate_WhenParsed_ThenItIsTheStandardPredicateAndRoundTrips(string text, string from)
    {
        AqlQuery query = Aql.Parse(text);

        AqlClassExpression composition = Classes(query.From).Single(c => c.RmType == "COMPOSITION");
        composition.StandardPredicate.ShouldNotBeNull();
        composition.ArchetypeId.ShouldBeNull();
        query.From.ToString().ShouldBe(from);
        Aql.Parse("SELECT c FROM " + from).From.ToString().ShouldBe(from);
    }

    [Fact]
    public void GivenArchetypePredicate_WhenParsed_ThenItIsStillTheArchetypeIdAndNotAStandardPredicate()
    {
        AqlClassExpression from = Aql.Parse("SELECT c FROM COMPOSITION c[archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']").From;

        from.ArchetypeId.ShouldBeOfType<AqlNodeId>();
        from.StandardPredicate.ShouldBeNull();
        from.VersionSelector.ShouldBeNull();
    }

    [Theory]
    [InlineData("SELECT v FROM VERSION v[openEHR-EHR-COMPOSITION.encounter.v1]", "VERSION archetype predicate", 24)]
    [InlineData("SELECT v FROM VERSION v[$p]", "VERSION archetype predicate", 24)]
    [InlineData("SELECT v FROM VERSION v[archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']", "VERSION archetype predicate", 24)]
    [InlineData("SELECT vo FROM VERSIONED_OBJECT vo[LATEST_VERSION]", "class predicate other than archetype id", 35)]
    [InlineData("SELECT c FROM COMPOSITION c[LATEST_VERSION]", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[at0001]", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id='x' and uid/value='y']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT e FROM EHR e[time_created/value > '2020']", "EHR predicate other than ehr_id/value", 20)]
    public void GivenUnsupportedClassPredicate_WhenParsed_ThenSingleUnsupportedIssueNamesTheConstruct(string text, string construct, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe(construct);
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Fact]
    public void GivenVersionSelectorOnAnotherClass_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("COMPOSITION", "c", null, null, null, AqlVersionSelector.LatestVersion, null, At))
            .ParamName.ShouldBe("versionSelector");
    }

    [Fact]
    public void GivenUndefinedVersionSelector_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new AqlClassExpression("VERSION", "v", null, null, null, (AqlVersionSelector)9, null, At))
            .ParamName.ShouldBe("versionSelector");
    }

    [Fact]
    public void GivenStandardPredicateWithArchetypeId_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("COMPOSITION", "c", Archetype(), null, UidPredicate(), null, null, At))
            .ParamName.ShouldBe("standardPredicate");
    }

    [Fact]
    public void GivenStandardPredicateWithVersionSelector_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("VERSION", "v", null, null, UidPredicate(), AqlVersionSelector.AllVersions, null, At))
            .ParamName.ShouldBe("standardPredicate");
    }

    [Fact]
    public void GivenStandardPredicateOnEhr_WhenConstructed_ThenItIsRejected()
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("EHR", "e", null, null, UidPredicate(), null, null, At))
            .ParamName.ShouldBe("standardPredicate");
    }

    [Fact]
    public void GivenStandardPredicateWithNodeId_WhenConstructed_ThenItIsRejectedBecauseItWouldRenderAsAnArchetypePredicate()
    {
        AqlPredicate predicate = new AqlPredicate(new AqlNodeId("at0001", At), null, [], At);

        Should.Throw<ArgumentException>(() => new AqlClassExpression("COMPOSITION", "c", null, null, predicate, null, null, At))
            .ParamName.ShouldBe("standardPredicate");
    }

    [Fact]
    public void GivenStandardPredicateConstrainingArchetypeNodeId_WhenConstructed_ThenItIsRejectedBecauseItWouldReparseAsAnArchetypeId()
    {
        AqlPredicate predicate = new AqlPredicate(
            null,
            null,
            [new AqlPredicateComparison(new AqlPath([new AqlPathSegment("archetype_node_id", null, At)], At), AqlComparisonOperator.Equal, new AqlParameter("p", At), At)],
            At);

        Should.Throw<ArgumentException>(() => new AqlClassExpression("COMPOSITION", "c", null, null, predicate, null, null, At))
            .ParamName.ShouldBe("standardPredicate");
    }

    [Fact]
    public void GivenVersionWithSelector_WhenEhrIdBound_ThenNewMembersArePreserved()
    {
        AqlClassExpression version = new AqlClassExpression("VERSION", "v", null, null, null, AqlVersionSelector.AllVersions, null, At);
        AqlClassExpression composition = new AqlClassExpression("COMPOSITION", "c", null, null, UidPredicate(), null, null, At);
        AqlClassExpression ehr = new AqlClassExpression("EHR", "e", null, null, null, null, new AqlContainmentAnd([version, composition], At), At);

        AqlClassExpression bound = ehr.WithEhrId(new AqlEhrIdPredicate(EhrIdPath(), new AqlStringLiteral("id", At), At));

        version.WithEhrId(null).VersionSelector.ShouldBe(AqlVersionSelector.AllVersions);
        composition.WithEhrId(null).StandardPredicate.ShouldBeSameAs(composition.StandardPredicate);
        bound.ToString().ShouldBe("EHR e[ehr_id/value='id'] CONTAINS VERSION v[ALL_VERSIONS] AND COMPOSITION c[uid/value='x']");
    }

    [Fact]
    public void GivenOriginalClassConstructor_WhenUsed_ThenNewMembersAreNull()
    {
        AqlClassExpression type = new AqlClassExpression("VERSION", "v", null, null, null, At);

        type.VersionSelector.ShouldBeNull();
        type.StandardPredicate.ShouldBeNull();
    }

    [Fact]
    public void GivenArchetypeIdOnVersion_WhenConstructed_ThenItIsRejectedAsTheParserRejectsIt()
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("VERSION", "v", Archetype(), null, null, At))
            .ParamName.ShouldBe("archetypeId");
        Should.Throw<ArgumentException>(() => new AqlClassExpression("version", "v", new AqlParameter("p", At), null, null, null, null, At))
            .ParamName.ShouldBe("archetypeId");
    }

    [Theory]
    [InlineData(AqlVersionSelector.LatestVersion)]
    [InlineData(AqlVersionSelector.AllVersions)]
    public void GivenArchetypeIdWithVersionSelector_WhenConstructed_ThenItIsRejectedRatherThanRenderedWithoutTheSelector(AqlVersionSelector selector)
    {
        Should.Throw<ArgumentException>(() => new AqlClassExpression("VERSION", "v", Archetype(), null, null, selector, null, At))
            .ParamName.ShouldBe("archetypeId");
    }

    public static TheoryData<string, int> PredicateFormCombinations()
    {
        TheoryData<string, int> data = new TheoryData<string, int>();
        foreach (string rmType in new[] { "EHR", "VERSION", "VERSIONED_OBJECT", "COMPOSITION" })
        {
            for (int forms = 0; forms < 16; forms++)
            {
                data.Add(rmType, forms);
            }
        }

        return data;
    }

    /// <summary>
    /// Every combination of the four predicate forms (archetype id, EHR id, standard predicate, version selector) on
    /// each kind of class: at most one form is accepted, only where the class takes it, and whatever is accepted
    /// renders to text that parses back to the same class expression, so no form is ever silently dropped.
    /// </summary>
    [Theory]
    [MemberData(nameof(PredicateFormCombinations))]
    public void GivenPredicateFormCombination_WhenConstructed_ThenOnlyOneApplicableFormIsAcceptedAndItRoundTrips(string rmType, int forms)
    {
        bool hasArchetypeId = (forms & 1) != 0;
        bool hasEhrId = (forms & 2) != 0;
        bool hasStandard = (forms & 4) != 0;
        bool hasSelector = (forms & 8) != 0;
        bool applicable = rmType switch
        {
            "EHR" => !hasArchetypeId && !hasStandard && !hasSelector,
            "VERSION" => !hasArchetypeId && !hasEhrId,
            _ => !hasEhrId && !hasSelector,
        };
        bool accepted = applicable && BitCount(forms) <= 1;

        AqlClassExpression Build() => new AqlClassExpression(
            rmType,
            "x",
            hasArchetypeId ? Archetype() : null,
            hasEhrId ? new AqlEhrIdPredicate(EhrIdPath(), new AqlStringLiteral("id", At), At) : null,
            hasStandard ? UidPredicate() : null,
            hasSelector ? AqlVersionSelector.AllVersions : null,
            null,
            At);

        if (!accepted)
        {
            Should.Throw<ArgumentException>(Build);
            return;
        }

        string rendered = Build().ToString();
        AqlQuery reparsed = Aql.Parse("SELECT x FROM " + rendered);
        reparsed.From.ToString().ShouldBe(rendered);
        (reparsed.From.ArchetypeId is not null).ShouldBe(hasArchetypeId);
        (reparsed.From.EhrId is not null).ShouldBe(hasEhrId);
        (reparsed.From.StandardPredicate is not null).ShouldBe(hasStandard);
        (reparsed.From.VersionSelector is not null).ShouldBe(hasSelector);
    }

    private static int BitCount(int value) => System.Numerics.BitOperations.PopCount((uint)value);

    private static AqlColumn Column() =>
        new AqlColumn(new AqlIdentifiedPath("c", null, null, At), null, At);

    private static AqlNodeId Archetype() => new AqlNodeId("openEHR-EHR-COMPOSITION.encounter.v1", At);

    private static AqlPath EhrIdPath() =>
        new AqlPath([new AqlPathSegment("ehr_id", null, At), new AqlPathSegment("value", null, At)], At);

    private static AqlPredicate UidPredicate() =>
        new AqlPredicate(
            null,
            null,
            [new AqlPredicateComparison(new AqlPath([new AqlPathSegment("uid", null, At), new AqlPathSegment("value", null, At)], At), AqlComparisonOperator.Equal, new AqlStringLiteral("x", At), At)],
            At);

    private static ImmutableArray<AqlClassExpression> Classes(AqlContainment containment)
    {
        ImmutableArray<AqlClassExpression>.Builder classes = ImmutableArray.CreateBuilder<AqlClassExpression>();
        Stack<AqlContainment> pending = new Stack<AqlContainment>([containment]);
        while (pending.TryPop(out AqlContainment? current))
        {
            switch (current)
            {
                case AqlClassExpression type:
                    classes.Add(type);
                    if (type.Contains is not null)
                    {
                        pending.Push(type.Contains);
                    }

                    break;
                case AqlContainmentAnd and:
                    foreach (AqlContainment operand in and.Operands.Reverse())
                    {
                        pending.Push(operand);
                    }

                    break;
                case AqlContainmentOr or:
                    foreach (AqlContainment operand in or.Operands.Reverse())
                    {
                        pending.Push(operand);
                    }

                    break;
            }
        }

        return classes.ToImmutable();
    }
}
