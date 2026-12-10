// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Pins <c>C_STRING</c> list semantics (ordinal, empty entries, open lists, combined pattern and list)
/// on the primitive and archetype-slot paths, and that a parsed list carries its own ordinal index while
/// a caller-supplied list keeps being read as supplied.
/// </summary>
public class StringListConstraintTests
{
    private const string Items = "<list>Alpha</list><list></list><list>beta</list>";

    [Theory]
    [InlineData("Alpha", true)]
    [InlineData("alpha", false)]
    [InlineData("ALPHA", false)]
    [InlineData("Alpha ", false)]
    [InlineData("", true)]
    [InlineData(" ", false)]
    [InlineData("beta", true)]
    [InlineData("gamma", false)]
    public void GivenParsedList_WhenCheckingPrimitive_ThenMembershipIsOrdinalAndEmptyEntriesCount(string value, bool valid)
    {
        var constraint = ParsedPrimitive(Items);

        (ConstraintValue.Check(value, constraint, NoWork) is null).ShouldBe(valid);
    }

    [Theory]
    [InlineData("Alpha", true)]
    [InlineData("alpha", false)]
    [InlineData("", true)]
    [InlineData("gamma", false)]
    public void GivenParsedList_WhenCheckingSlotInclusion_ThenMembershipIsOrdinalAndEmptyEntriesCount(string id, bool permitted)
    {
        var slot = ParsedSlot(Items);

        (ConstraintValue.CheckSlot(slot, id, NoWork) is null).ShouldBe(permitted);
    }

    [Theory]
    [InlineData("<list_open>true</list_open>", "gamma", true)]
    [InlineData("<list_open>false</list_open>", "gamma", false)]
    [InlineData("<list_open>true</list_open>", "", true)]
    public void GivenListOpenFlag_WhenCheckingPrimitive_ThenOnlyAnOpenListAcceptsUnlistedValues(string flag, string value, bool valid)
    {
        var constraint = ParsedPrimitive(Items + flag);

        (ConstraintValue.Check(value, constraint, NoWork) is null).ShouldBe(valid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<list_open>false</list_open>")]
    public void GivenNoListEntries_WhenCheckingPrimitive_ThenAnyValueIsAccepted(string content)
    {
        var constraint = ParsedPrimitive(content);

        ConstraintValue.Check("anything", constraint, NoWork).ShouldBeNull();
        ConstraintValue.Check(string.Empty, constraint, NoWork).ShouldBeNull();
    }

    [Theory]
    [InlineData("abc", null)]
    [InlineData("b", "primitive")]
    [InlineData("abd", "primitive")]
    [InlineData("ABC", "primitive")]
    public void GivenPatternAndClosedList_WhenCheckingPrimitive_ThenBothMustAccept(string value, string? code)
    {
        var constraint = ParsedPrimitive("<pattern>a.*|b</pattern><list>abc</list>");

        (ConstraintValue.Check(value, constraint, NoWork)?.Code).ShouldBe(code);
    }

    [Theory]
    [InlineData("abd", null)]
    [InlineData("b", "primitive")]
    public void GivenPatternAndOpenList_WhenCheckingPrimitive_ThenThePatternStillApplies(string value, string? code)
    {
        var constraint = ParsedPrimitive("<pattern>a.*</pattern><list>abc</list><list_open>true</list_open>");

        (ConstraintValue.Check(value, constraint, NoWork)?.Code).ShouldBe(code);
    }

    [Fact]
    public void GivenParsedList_WhenInspected_ThenItIsReadOnlyKeepsDocumentOrderAndIndexesOrdinalMembership()
    {
        var list = ParsedString(Items + "<list>Alpha</list>").List;

        list.ShouldBe(["Alpha", string.Empty, "beta", "Alpha"]);
        Should.Throw<NotSupportedException>(() => ((IList<string>)list).Add("x"));
        var indexed = list.ShouldBeOfType<IndexedList<string>>();
        indexed.ContainsMember("Alpha").ShouldBeTrue();
        indexed.ContainsMember(string.Empty).ShouldBeTrue();
        indexed.ContainsMember("alpha").ShouldBeFalse();
    }

    [Fact]
    public void GivenSuppliedList_WhenChecking_ThenTheListIsReadAsSuppliedEachTime()
    {
        var members = new List<string> { "a" };
        var constraint = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true), new CString(null, members, null, null));

        ConstraintValue.Check("a", constraint, NoWork).ShouldBeNull();
        ConstraintValue.Check("A", constraint, NoWork).ShouldNotBeNull();
        ConstraintValue.Check("b", constraint, NoWork).ShouldNotBeNull();
        members.Add("b");
        ConstraintValue.Check("b", constraint, NoWork).ShouldBeNull();
    }

    [Fact]
    public void GivenParsedConstraint_WhenCopiedOrDeconstructed_ThenRecordSemanticsAreUnchanged()
    {
        var parsed = ParsedString(Items + "<assumed_value>beta</assumed_value>");

        (parsed with { }).ShouldBe(parsed);
        var (pattern, list, open, assumed) = parsed;
        (pattern, open, assumed).ShouldBe((null, null, "beta"));
        list.ShouldBeSameAs(parsed.List);

        var replaced = parsed with { List = ["z"] };
        var primitive = new CPrimitiveObject("STRING", null, new Interval<int>(1, true, 1, true), replaced);
        ConstraintValue.Check("z", primitive, NoWork).ShouldBeNull();
        ConstraintValue.Check("Alpha", primitive, NoWork).ShouldNotBeNull();
    }

    private static CString ParsedString(string content) =>
        ParsedPrimitive(content).Item.ShouldBeOfType<CString>();

    private static CPrimitiveObject ParsedPrimitive(string content) =>
        TemplateWalker.Walk(Fixtures.ParseXml(Template(Attribute("string", Primitive("STRING", "C_STRING", content)))))
            .Select(entry => entry.Node).OfType<CPrimitiveObject>().Single();

    private static ArchetypeSlot ParsedSlot(string content)
    {
        var slot = $"""
            <children xsi:type="ARCHETYPE_SLOT"><rm_type_name>SECTION</rm_type_name>{Occurrences("1", "1")}<node_id>at0001</node_id>
              <includes><expression xsi:type="EXPR_BINARY_OPERATOR"><type>Boolean</type><operator>2007</operator>
                <precedence_overridden>false</precedence_overridden>
                <left_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="xs:string" xmlns:xs="http://www.w3.org/2001/XMLSchema">archetype_id/value</item>
                  <reference_type>attribute</reference_type></left_operand>
                <right_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="C_STRING">{content}</item>
                  <reference_type>constraint</reference_type></right_operand>
              </expression></includes>
            </children>
            """;
        var definition = $"""
            <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>content</rm_attribute_name>
              {Existence("0", "1")}
              <cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>
                {Occurrences("1", "2").Replace("occurrences>", "interval>", StringComparison.Ordinal)}
              </cardinality>{slot}
            </attributes>
            """;
        return TemplateWalker.Walk(Fixtures.ParseXml(Template(definition)))
            .Select(entry => entry.Node).OfType<ArchetypeSlot>().Single();
    }
}
