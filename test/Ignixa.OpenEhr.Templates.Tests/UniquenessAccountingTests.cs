// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Structural uniqueness comparisons are debited against the walk's work budget, positioned at the
/// unique collection. The tests compare the smallest budget each ordinary, small input needs, so they
/// assert relations between templates rather than absolute unit counts.
/// </summary>
public class UniquenessAccountingTests
{
    private const string WorkLimitMessage = "The template validation work budget was exceeded.";

    [Fact]
    public void GivenTheSameMembers_WhenTheCollectionIsUnique_ThenValidationNeedsMoreWorkThanWhenItIsNot()
    {
        var composition = Compose(Flat(6));

        var unique = SmallestSufficientBudget(composition, CollectionTemplate(unique: true));
        var plain = SmallestSufficientBudget(composition, CollectionTemplate(unique: false));

        unique.ShouldBeGreaterThan(plain);
    }

    [Fact]
    public void GivenDistinctMembers_WhenUniqueness_ThenEveryEarlierMemberIsCompared()
    {
        var template = CollectionTemplate(unique: true);
        var plain = CollectionTemplate(unique: false);
        var composition = Compose(Flat(6));

        var extra = SmallestSufficientBudget(composition, template) - SmallestSufficientBudget(composition, plain);

        // Six members have fifteen earlier-member pairs and each comparison costs at least one unit.
        extra.ShouldBeGreaterThanOrEqualTo(15);
    }

    [Fact]
    public void GivenMoreMembers_WhenUniqueness_ThenTheExtraWorkGrows()
    {
        var template = CollectionTemplate(unique: true);
        var plain = CollectionTemplate(unique: false);

        int Extra(int members)
        {
            var composition = Compose(Flat(members));
            return SmallestSufficientBudget(composition, template) - SmallestSufficientBudget(composition, plain);
        }

        Extra(6).ShouldBeGreaterThan(Extra(3));
    }

    [Fact]
    public void GivenMembersWithNestedItems_WhenUniqueness_ThenRecursivelyVisitedObjectsAreDebited()
    {
        var template = CollectionTemplate(unique: true);
        var plain = CollectionTemplate(unique: false);

        int Extra(List<ContentItem> members)
        {
            var composition = Compose(members);
            return SmallestSufficientBudget(composition, template) - SmallestSufficientBudget(composition, plain);
        }

        // The members are the same count; sharing a name makes the comparison descend into the items.
        Extra(Nested(4, name: "same")).ShouldBeGreaterThan(Extra(Flat(4)));
    }

    [Fact]
    public void GivenAnInsufficientBudget_WhenUniqueness_ThenOneFindingIsPositionedAtTheCollection()
    {
        var template = CollectionTemplate(unique: true);
        var composition = Compose(Flat(6));
        var need = SmallestSufficientBudget(composition, template);

        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need - 1 }).ShouldHaveSingleItem();

        issue.Code.ShouldBe("unsupported-constraint");
        issue.Message.ShouldBe(WorkLimitMessage);
        issue.Path.ShouldBe("/content");
        TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenASharedBudgetThatFitsTheNonUniqueWalk_WhenUniqueness_ThenTheSharedBudgetIsExhausted()
    {
        var composition = Compose(Flat(6));
        var plainNeed = SmallestSufficientBudget(composition, CollectionTemplate(unique: false));

        TemplateValidator.Validate(new TemplateValidationWorkBudget(plainNeed), composition, CollectionTemplate(unique: false), new())
            .ShouldBeEmpty();
        var issue = TemplateValidator
            .Validate(new TemplateValidationWorkBudget(plainNeed), composition, CollectionTemplate(unique: true), new())
            .ShouldHaveSingleItem();

        issue.Message.ShouldBe(WorkLimitMessage);
        issue.Path.ShouldBe("/content");
    }

    [Fact]
    public void GivenDistinctMembersAndTheDefaultBudget_WhenUniqueness_ThenOutcomesAreUnchanged()
    {
        var template = CollectionTemplate(unique: true);

        TemplateValidator.Validate(Compose(Flat(6)), template).ShouldBeEmpty();
        TemplateValidator.Validate(Compose(Nested(4, name: "same")), template).ShouldBeEmpty();

        var duplicated = Flat(4);
        duplicated.Add(Member("m1"));
        var issue = TemplateValidator.Validate(Compose(duplicated), template).ShouldHaveSingleItem();
        issue.Code.ShouldBe("cardinality");
    }

    [Fact]
    public void GivenAnAlreadyCancelledToken_WhenUniqueness_ThenValidationIsCancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        Should.Throw<OperationCanceledException>(
            () => TemplateValidator.Validate(Compose(Flat(6)), CollectionTemplate(unique: true), new(), source.Token));
    }

    private static int SmallestSufficientBudget(Composition composition, OperationalTemplate template)
    {
        var low = 1;
        var high = new TemplateValidationOptions().MaxWorkUnits;
        TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = high })
            .ShouldNotContain(issue => issue.Message == WorkLimitMessage);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var exhausted = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = middle })
                .Any(issue => issue.Message == WorkLimitMessage);
            if (exhausted)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static OperationalTemplate CollectionTemplate(bool unique) =>
        Fixtures.ParseXml(Template(
            $"""
            <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>content</rm_attribute_name>
              {Existence("0", "1")}
              <cardinality><is_ordered>true</is_ordered><is_unique>{(unique ? "true" : "false")}</is_unique>
                {Occurrences("1", "16").Replace("occurrences>", "interval>", StringComparison.Ordinal)}
              </cardinality>
            </attributes>
            """));

    private static List<ContentItem> Flat(int count) =>
        [.. Enumerable.Range(0, count).Select(i => (ContentItem)Member("m" + i))];

    private static List<ContentItem> Nested(int count, string name) =>
        [.. Enumerable.Range(0, count).Select(i =>
        {
            var member = Member(name);
            member.Items = [Member("a" + i), Member("b" + i)];
            return (ContentItem)member;
        })];

    private static Section Member(string name) =>
        new() { ArchetypeNodeId = "at0001", Name = new DvText { Value = name } };

    private static Composition Compose(List<ContentItem> members) => new()
    {
        ArchetypeNodeId = RootArchetypeId,
        ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
            TemplateId = new TemplateId { Value = "synthetic.en.v1" },
            RmVersion = "1.1.0",
        },
        Content = members,
    };
}
