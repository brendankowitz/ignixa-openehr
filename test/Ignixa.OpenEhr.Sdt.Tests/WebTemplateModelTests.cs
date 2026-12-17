// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateModelTests
{
    [Fact]
    public void GivenIntegerScalar_WhenRead_ThenKindAndValueAreKept()
    {
        var scalar = WebTemplateScalar.FromInteger(1000);

        scalar.Kind.ShouldBe(WebTemplateScalarKind.WholeNumber);
        scalar.IntegerValue.ShouldBe(1000L);
        Should.Throw<InvalidOperationException>(() => scalar.DecimalValue);
    }

    [Fact]
    public void GivenIntegerAndDecimalWithSameNumber_WhenCompared_ThenTheyAreDifferent() =>
        WebTemplateScalar.FromInteger(1).ShouldNotBe(WebTemplateScalar.FromDecimal(1));

    [Fact]
    public void GivenEqualScalars_WhenCompared_ThenTheyAreEqual()
    {
        WebTemplateScalar.FromText("P1D").ShouldBe(WebTemplateScalar.FromText("P1D"));
        WebTemplateScalar.FromDecimal(0.5).ShouldBe(WebTemplateScalar.FromDecimal(0.5));
        WebTemplateScalar.FromBoolean(true).BooleanValue.ShouldBeTrue();
    }

    [Fact]
    public void GivenAnyScalarKind_WhenToString_ThenItDoesNotThrowAndShowsTheValue()
    {
        WebTemplateScalar.FromInteger(7).ToString().ShouldBe("WebTemplateScalar { Kind = WholeNumber, Value = 7 }");
        WebTemplateScalar.FromDecimal(0.5).ToString().ShouldBe("WebTemplateScalar { Kind = RealNumber, Value = 0.5 }");
        WebTemplateScalar.FromText("P1D").ToString().ShouldBe("WebTemplateScalar { Kind = Text, Value = P1D }");
        WebTemplateScalar.FromBoolean(true).ToString().ShouldBe("WebTemplateScalar { Kind = Boolean, Value = True }");
    }

    [Fact]
    public void GivenInterval_WhenToString_ThenItDoesNotThrowAndShowsTheBounds()
    {
        var interval = new WebTemplateInterval(WebTemplateScalar.FromInteger(1), true, WebTemplateScalar.FromDecimal(2.5), false);

        var text = interval.ToString();

        text.ShouldContain("Kind = WholeNumber, Value = 1");
        text.ShouldContain("Kind = RealNumber, Value = 2.5");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GivenNonFiniteDecimal_WhenScalarCreated_ThenItIsRejected(double value) =>
        Should.Throw<ArgumentOutOfRangeException>(() => WebTemplateScalar.FromDecimal(value));

    [Fact]
    public void GivenNullText_WhenScalarCreated_ThenItIsRejected() =>
        Should.Throw<ArgumentNullException>(() => WebTemplateScalar.FromText(null!));

    [Fact]
    public void GivenIntervalWithoutBounds_WhenCreated_ThenItIsRejected() =>
        Should.Throw<ArgumentException>(() => new WebTemplateInterval(null, true, null, true));

    [Fact]
    public void GivenUnboundedSide_WhenIntervalCreated_ThenItsInclusiveFlagIsFalse()
    {
        var interval = new WebTemplateInterval(WebTemplateScalar.FromInteger(1), true, null, true);

        interval.MinInclusive.ShouldBeTrue();
        interval.Max.ShouldBeNull();
        interval.MaxInclusive.ShouldBeFalse();
    }

    [Fact]
    public void GivenInputWithEveryField_WhenCopiedWithNothingReplaced_ThenEveryFieldIsKept()
    {
        var item = new WebTemplateInputValue("at0001");
        var validation = new WebTemplateValidation(pattern: "[a-z]+");
        var input = new WebTemplateInput(WebTemplateInputType.CodedText)
        {
            Suffix = "code",
            List = [item],
            ListOpen = true,
            Validation = validation,
            Terminology = "SNOMED-CT",
            DefaultValue = WebTemplateScalar.FromText("at0001"),
        };

        var copy = input.With();

        copy.ShouldNotBeSameAs(input);
        (copy.Suffix, copy.Type, copy.ListOpen, copy.Validation, copy.Terminology, copy.DefaultValue)
            .ShouldBe(("code", WebTemplateInputType.CodedText, true, validation, "SNOMED-CT", WebTemplateScalar.FromText("at0001")));
        copy.List.ShouldBe([item]);
    }

    [Fact]
    public void GivenInput_WhenCopiedWithListOpenAndDefaultReplaced_ThenOnlyThoseChange()
    {
        var input = new WebTemplateInput(WebTemplateInputType.Text) { Suffix = "value", Terminology = "local", ListOpen = true };

        var copy = input.With(listOpen: false, defaultValue: WebTemplateScalar.FromText("x"));

        (copy.Suffix, copy.Type, copy.ListOpen, copy.Terminology, copy.DefaultValue)
            .ShouldBe(("value", WebTemplateInputType.Text, false, "local", WebTemplateScalar.FromText("x")));
    }

    [Fact]
    public void GivenEmptyValidation_WhenCreated_ThenItIsRejected()
    {
        Should.Throw<ArgumentException>(() => new WebTemplateValidation());
        Should.Throw<ArgumentException>(() => new WebTemplateValidation(pattern: string.Empty));
    }

    [Fact]
    public void GivenNodeCollections_WhenCastToMutableInterfaces_ThenMutationIsRejected()
    {
        var children = new List<WebTemplateNode> { new("c", "ELEMENT", "/c", 0, 1) };
        var names = new Dictionary<string, string> { ["en"] = "Name" };
        var node = new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Children = children, LocalizedNames = names };

        children.Clear();
        names.Clear();

        node.Children.Count.ShouldBe(1);
        node.LocalizedNames.Count.ShouldBe(1);
        Should.Throw<NotSupportedException>(() => ((IList<WebTemplateNode>)node.Children).Add(node));
        node.LocalizedNames.ShouldNotBeAssignableTo<IDictionary<string, string>>();
    }

    [Fact]
    public void GivenNodeWithoutOptionalMembers_WhenRead_ThenCollectionsAreEmptyAndFlagsFalse()
    {
        var node = new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1);

        node.Children.ShouldBeEmpty();
        node.Inputs.ShouldBeEmpty();
        node.DependsOn.ShouldBeEmpty();
        node.LocalizedNames.ShouldBeEmpty();
        node.TermBindings.ShouldBeEmpty();
        node.InContext.ShouldBeFalse();
        node.NodeId.ShouldBeNull();
        node.Route.ShouldBeEmpty();
        node.Kind.ShouldBe(WebTemplateNodeKind.Archetyped);
    }

    [Fact]
    public void GivenMapWithOrder_WhenCopied_ThenEnumerationOrderIsKept()
    {
        var node = new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            LocalizedNames = new Dictionary<string, string> { ["zz"] = "1", ["aa"] = "2", ["mm"] = "3" },
        };

        node.LocalizedNames.Keys.ShouldBe(["zz", "aa", "mm"]);
    }

    [Fact]
    public void GivenNodeWithoutValueBranches_WhenRead_ThenTheyAreEmpty() =>
        new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1).ValueBranches.ShouldBeEmpty();

    [Fact]
    public void GivenMergedNodeWithTwoValueBranches_WhenRead_ThenEachBranchKeepsItsOwnConstraints()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "openfhir", "Blood Pressure.opt"));
        var definition = OperationalTemplateParser.Parse(stream).Definition;
        var firstAttribute = definition.Children[0];
        var codedUseSite = firstAttribute.Children[0];
        var textUseSite = definition;
        var coded = new WebTemplateRouteStep("value", firstAttribute, codedUseSite, codedUseSite, definition, "at0001");
        var text = new WebTemplateRouteStep("value", null, textUseSite, textUseSite, null, null);
        var branches = new List<WebTemplateRouteStep> { coded, text };

        var node = new WebTemplateNode("code", "DV_CODED_TEXT", "/code", 0, 1)
        {
            Kind = WebTemplateNodeKind.ElementValue,
            ValueBranches = branches,
        };
        branches.Clear();

        node.ValueBranches.Count.ShouldBe(2);
        node.ValueBranches[0].ShouldBeSameAs(coded);
        node.ValueBranches[0].UseSite.ShouldBeSameAs(codedUseSite);
        node.ValueBranches[0].RmType.ShouldBe(codedUseSite.RmTypeName);
        node.ValueBranches[1].UseSite.ShouldBeSameAs(textUseSite);
        node.ValueBranches[1].RmType.ShouldBe("COMPOSITION");
        Should.Throw<NotSupportedException>(() => ((IList<WebTemplateRouteStep>)node.ValueBranches).Add(coded));
    }

    [Fact]
    public void GivenTemplate_WhenRead_ThenVersionIsTheWebTemplateFormatVersion()
    {
        var template = new WebTemplate("t", "en", ["en", "de"], new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1));

        template.Version.ShouldBe("2.3");
        template.Languages.ShouldBe(["en", "de"]);
        template.Issues.ShouldBeEmpty();
        template.Source.ShouldBeNull();
    }

    [Fact]
    public void GivenIssue_WhenExceptionCreated_ThenMessageIsTheFixedIssueMessage()
    {
        var exception = new WebTemplateGenerationException(new WebTemplateIssue("/", "depth-limit", "The web template depth limit was exceeded."));

        exception.Message.ShouldBe("The web template depth limit was exceeded.");
        exception.Issue.Code.ShouldBe("depth-limit");
    }

    [Theory]
    [InlineData(null, "missing-term", "A term is missing.", "Path")]
    [InlineData("/", null, "A term is missing.", "Code")]
    [InlineData("/", "missing-term", null, "Message")]
    public void GivenNullIssueArgument_WhenIssueCreated_ThenItIsRefusedNamingTheArgument(string? path, string? code, string? message, string argument) =>
        Should.Throw<ArgumentNullException>(() => new WebTemplateIssue(path!, code!, message!)).ParamName.ShouldBe(argument);

    [Theory]
    [InlineData(null, "SNOMED-CT", "Value")]
    [InlineData("[SNOMED-CT::12345]", null, "TerminologyId")]
    public void GivenNullTermBindingArgument_WhenBindingCreated_ThenItIsRefusedNamingTheArgument(string? value, string? terminologyId, string argument) =>
        Should.Throw<ArgumentNullException>(() => new WebTemplateTermBinding(value!, terminologyId!)).ParamName.ShouldBe(argument);
}
