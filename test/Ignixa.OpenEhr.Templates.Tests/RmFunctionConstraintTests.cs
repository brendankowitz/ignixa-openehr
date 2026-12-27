// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>OPT constraints on RM functions, which are computed from the instance rather than stored.</summary>
public class RmFunctionConstraintTests
{
    private const string ValuePath = "/content[at0001]/data[at0002]/item[at0003]/value";

    private const string IsIntegralPath = ValuePath + "/is_integral";

    private const string ProportionOpt = "valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt";

    private const string ProportionOptPath =
        "/content[openEHR-EHR-ACTION.minimal_2.v1]/description[at0001]/items[at0002]/value";

    [Theory]
    [InlineData(ProportionKind.PkFraction, 1, 2, null)]
    [InlineData(ProportionKind.PkFraction, 1, 2, -1)]
    [InlineData(ProportionKind.PkFraction, 1, 2, 0)]
    [InlineData(ProportionKind.PkFraction, 1, 2, 1)]
    [InlineData(ProportionKind.PkIntegerFraction, 3, 2, null)]
    [InlineData(ProportionKind.PkIntegerFraction, 3, 2, 0)]
    [InlineData(ProportionKind.PkIntegerFraction, 3, 2, 5)]
    [InlineData(ProportionKind.PkRatio, 3, 2, 0)]
    [InlineData(ProportionKind.PkRatio, 3, 2, null)]
    [InlineData(ProportionKind.PkRatio, -3, 2, -1)]
    [InlineData(ProportionKind.PkUnitary, 7, 1, 0)]
    [InlineData(ProportionKind.PkUnitary, 7, 1, null)]
    [InlineData(ProportionKind.PkPercent, 40, 100, 0)]
    [InlineData(ProportionKind.PkPercent, 40, 100, -1)]
    [InlineData(ProportionKind.PkRatio, 9007199254740992d, 1, null)]
    public void GivenAnIntegralProportion_WhenConstrained_ThenOnlyTrueIsPermitted(
        ProportionKind kind, double numerator, double denominator, int? precision)
    {
        var composition = WithValue(Proportion(kind, numerator, denominator, precision));

        Validate(composition, IsIntegral(trueValid: true, falseValid: false)).ShouldBeEmpty();
        Validate(composition, IsIntegral(trueValid: true, falseValid: true)).ShouldBeEmpty();
        Validate(composition, IsIntegral(trueValid: false, falseValid: true)).ShouldBe([(IsIntegralPath, "primitive")]);
    }

    [Theory]
    [InlineData(ProportionKind.PkRatio, 3, 2, 1)]
    [InlineData(ProportionKind.PkRatio, 3.5, 2, 1)]
    [InlineData(ProportionKind.PkRatio, 3.5, 2, null)]
    [InlineData(ProportionKind.PkRatio, 3, 2.5, null)]
    [InlineData(ProportionKind.PkRatio, 3, 2.5, -1)]
    [InlineData(ProportionKind.PkUnitary, 7, 1, 2)]
    [InlineData(ProportionKind.PkUnitary, 7.25, 1, -1)]
    [InlineData(ProportionKind.PkPercent, 40, 100, 1)]
    [InlineData(ProportionKind.PkPercent, 40.5, 100, null)]
    [InlineData(ProportionKind.PkRatio, double.NaN, 1, null)]
    [InlineData(ProportionKind.PkRatio, 1, double.PositiveInfinity, null)]
    public void GivenANonIntegralProportion_WhenConstrained_ThenOnlyFalseIsPermitted(
        ProportionKind kind, double numerator, double denominator, int? precision)
    {
        var composition = WithValue(Proportion(kind, numerator, denominator, precision));

        Validate(composition, IsIntegral(trueValid: false, falseValid: true)).ShouldBeEmpty();
        Validate(composition, IsIntegral(trueValid: true, falseValid: true)).ShouldBeEmpty();
        Validate(composition, IsIntegral(trueValid: true, falseValid: false)).ShouldBe([(IsIntegralPath, "primitive")]);
    }

    [Theory]
    [InlineData(ProportionKind.PkFraction, 1.5, 2, null)]
    [InlineData(ProportionKind.PkFraction, 1, 2.5, 1)]
    [InlineData(ProportionKind.PkIntegerFraction, 1.5, 2, 1)]
    [InlineData(ProportionKind.PkIntegerFraction, 1, 2.5, -1)]
    [InlineData(ProportionKind.PkRatio, 3.5, 2, 0)]
    [InlineData(ProportionKind.PkUnitary, 7.5, 1, 0)]
    [InlineData(ProportionKind.PkPercent, 40, 100.5, 0)]
    [InlineData(ProportionKind.PkFraction, double.NaN, 2, null)]
    [InlineData(ProportionKind.PkRatio, 1, double.PositiveInfinity, 0)]
    public void GivenAProportionThatMustBeWholeButIsNot_WhenConstrained_ThenNeitherBooleanAcceptsIt(
        ProportionKind kind, double numerator, double denominator, int? precision)
    {
        var composition = WithValue(Proportion(kind, numerator, denominator, precision));
        var expected = new TemplateValidationIssue(
            IsIntegralPath, "rm-invariant", "The proportion kind or precision requires a whole numerator and denominator.");

        TemplateValidator.Validate(composition, IsIntegral(trueValid: true, falseValid: true)).ShouldBe([expected]);
        TemplateValidator.Validate(composition, IsIntegral(trueValid: false, falseValid: true)).ShouldBe([expected]);
        TemplateValidator.Validate(composition, IsIntegral(trueValid: true, falseValid: false)).ShouldBe([expected]);
    }

    [Fact]
    public void GivenAComputedValue_WhenTheOptProhibitsTheAttribute_ThenExistenceIsReported()
    {
        var template = Constrained("DV_PROPORTION", IntegralAttribute(trueValid: true, falseValid: true)
            .Replace(Existence("0", "1"), Existence("0", "0"), StringComparison.Ordinal));

        Validate(WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null)), template)
            .ShouldBe([(IsIntegralPath, "existence")]);
    }

    [Fact]
    public void GivenAComputedValue_WhenTheOptDeclaresACollection_ThenCardinalityIsReported()
    {
        var interval = Occurrences("0", "1").Replace("occurrences>", "interval>", StringComparison.Ordinal);
        var template = Constrained("DV_PROPORTION",
            $"""
            <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>is_integral</rm_attribute_name>{Existence("0", "1")}
              <cardinality><is_ordered>false</is_ordered><is_unique>false</is_unique>{interval}</cardinality></attributes>
            """);

        Validate(WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null)), template)
            .ShouldBe([(IsIntegralPath, "cardinality")]);
    }

    [Fact]
    public void GivenAComputedValue_WhenTheMatchIsNegated_ThenItIsReportedAsUnsupported()
    {
        var template = Constrained("DV_PROPORTION", IntegralAttribute(trueValid: true, falseValid: true)
            .Replace("<rm_attribute_name>", "<match_negated>true</match_negated><rm_attribute_name>", StringComparison.Ordinal));

        Validate(WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null)), template)
            .ShouldBe([(IsIntegralPath, "unsupported-constraint")]);
    }

    [Theory]
    [InlineData("magnitude")]
    [InlineData("valid_proportion_kind")]
    [InlineData("is_normal")]
    [InlineData("greater_than")]
    [InlineData("type_of")]
    public void GivenADeclaredOrInheritedFunctionWithoutAnEvaluator_WhenConstrained_ThenItIsReportedAsUnsupported(string function)
    {
        var composition = WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null));
        var expected = new TemplateValidationIssue(
            ValuePath + "/" + function, "unsupported-rm-function", "Constraints on this RM function are not supported.");

        TemplateValidator.Validate(composition, Constrained("DV_PROPORTION", Attribute(function, ""))).ShouldBe([expected]);
    }

    [Fact]
    public void GivenIsIntegralOnAQuantity_WhenConstrained_ThenItIsReportedAsUnsupported() =>
        Validate(WithValue(new DvQuantity { Magnitude = 1, Units = "1" }),
                Constrained("DV_QUANTITY", IntegralAttribute(trueValid: true, falseValid: true)))
            .ShouldBe([(IsIntegralPath, "unsupported-rm-function")]);

    [Fact]
    public void GivenABasePrimitiveFunctionOnADate_WhenConstrained_ThenItIsReportedAsUnsupported() =>
        Validate(WithValue(new DvDate { Value = "2024-02-03" }), Constrained("DV_DATE", Attribute("year", "")))
            .ShouldBe([(ValuePath + "/year", "unsupported-rm-function")]);

    [Theory]
    [InlineData("DV_COUNT")]
    [InlineData("DV_TEXT")]
    public void GivenIsIntegralOnATypeWithoutIt_WhenConstrained_ThenTheAttributeIsUnknown(string rmType)
    {
        DataValue value = rmType == "DV_COUNT" ? new DvCount { Magnitude = 1 } : new DvText { Value = "one" };

        Validate(WithValue(value), Constrained(rmType, IntegralAttribute(trueValid: true, falseValid: true)))
            .ShouldBe([(IsIntegralPath, "unknown-attribute")]);
    }

    [Theory]
    [InlineData("integral")]
    [InlineData("Is_integral")]
    [InlineData("rotated")]
    public void GivenANameThatIsNeitherAttributeNorFunction_WhenConstrained_ThenTheAttributeIsUnknown(string name) =>
        Validate(WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null)), Constrained("DV_PROPORTION", Attribute(name, "")))
            .ShouldBe([(ValuePath + "/" + name, "unknown-attribute")]);

    [Fact]
    public void GivenAStoredAttributeThatIsAlsoAFunctionName_WhenConstrained_ThenTheStoredValueIsChecked()
    {
        // DV_QUANTIFIED.magnitude is a function; DV_QUANTITY stores it.
        var template = Constrained("DV_QUANTITY", Attribute("magnitude", Primitive("REAL", "C_REAL", "<list>1</list>")));

        Validate(WithValue(new DvQuantity { Magnitude = 1, Units = "1" }), template).ShouldBeEmpty();
        Validate(WithValue(new DvQuantity { Magnitude = 2, Units = "1" }), template)
            .ShouldBe([(ValuePath + "/magnitude", "primitive")]);
    }

    [Fact]
    public void GivenAComputedValue_WhenAnySmallerBudgetIsUsed_ThenValidationStopsAndTheCostEqualsAStoredValue()
    {
        var computed = StopsBelowTheSufficientBudget(IsIntegral(trueValid: true, falseValid: false));
        var stored = StopsBelowTheSufficientBudget(Constrained("DV_PROPORTION", Attribute("denominator", Primitive("REAL", "C_REAL", ""))));

        computed.ShouldAllBe(issue => issue.Code == "unsupported-constraint" && issue.LimitReason == TemplateValidationLimitReason.WorkBudgetExceeded);
        var storedUnits = stored.Count(issue => issue.Path == ValuePath + "/denominator");
        storedUnits.ShouldBePositive();
        computed.Count(issue => issue.Path == IsIntegralPath).ShouldBe(storedUnits);

        static List<TemplateValidationIssue> StopsBelowTheSufficientBudget(OperationalTemplate template)
        {
            var composition = WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null));
            var need = WorkProbe.SmallestSufficientBudget(composition, template);
            TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need }).ShouldBeEmpty();
            return
            [
                .. Enumerable.Range(1, need - 1).Select(units =>
                    TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = units }).ShouldHaveSingleItem()),
            ];
        }
    }

    [Fact]
    public void GivenAComputedValue_WhenTheSharedBudgetIsOneUnitShort_ThenTheSecondValidationStops()
    {
        var template = IsIntegral(trueValid: true, falseValid: false);
        var composition = WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null));
        var need = WorkProbe.SmallestSufficientBudget(composition, template);
        var shared = new TemplateValidationWorkBudget((2 * need) - 1);

        TemplateValidator.Validate(shared, composition, template, new()).ShouldBeEmpty();
        var issue = TemplateValidator.Validate(shared, composition, template, new()).ShouldHaveSingleItem();

        issue.Code.ShouldBe("unsupported-constraint");
        issue.LimitReason.ShouldBe(TemplateValidationLimitReason.WorkBudgetExceeded);
    }

    [Fact]
    public void GivenAParsedComputedConstraint_WhenValidating_ThenNoOptTextIsReprocessed()
    {
        var reads = new List<string>();

        TemplateValidator.ValidateCore(
            WithValue(Proportion(ProportionKind.PkFraction, 1, 2, null)), IsIntegral(trueValid: true, falseValid: false),
            new(), null, CancellationToken.None, observeOptText: reads.Add).ShouldBeEmpty();

        reads.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("minimal_action2_1.composition.json-4409aeb0")]
    [InlineData("minimal_action2_1.composition.json-5b8382ff")]
    [InlineData("minimal_action2_2.composition.json-535e8a7b")]
    [InlineData("minimal_action2_2.composition.json-9616194d")]
    [InlineData("minimal_action2_3.composition.json-c0dc1195")]
    [InlineData("minimal_action2_3.composition.json-d6e132a9")]
    [InlineData("minimal_action_2.instance.composition.js-a5accf6f")]
    public void GivenAnOracleFractionAndTheOptThatRequiresFalse_WhenValidating_ThenOnlyTheBooleanMismatchIsReported(string variant)
    {
        var template = Fixtures.Parse(ProportionOpt);

        Validate(OracleComposition(variant), template).ShouldBe([(ProportionOptPath + "/is_integral", "primitive")]);
    }

    [Fact]
    public void GivenTheProportionOpt_WhenTheOptionalValueIsOmitted_ThenTheCompositionIsAccepted()
    {
        var composition = OracleComposition("minimal_action2_1.composition.json-4409aeb0");
        ProportionElement(composition).Value = null;

        Validate(composition, Fixtures.Parse(ProportionOpt)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheProportionOptWidenedToPercentInMemory_WhenPrecisionIsNonzero_ThenTheRequiredFalseIsAccepted()
    {
        // The vendored OPT allows only kinds 3 and 4, for which strict RM never yields the false it requires.
        var xml = File.ReadAllText(Fixtures.FullPath(ProportionOpt));
        var widened = xml.Replace("<list>3</list>", "<list>2</list><list>3</list>", StringComparison.Ordinal);
        widened.Length.ShouldBe(xml.Length + "<list>2</list>".Length);
        var composition = OracleComposition("minimal_action2_1.composition.json-4409aeb0");
        var proportion = Proportion(ProportionKind.PkPercent, 40, 100, 1);
        ProportionElement(composition).Value = proportion;

        Validate(composition, Fixtures.ParseXml(widened)).ShouldBeEmpty();
        proportion.Precision = 0;
        Validate(composition, Fixtures.ParseXml(widened)).ShouldBe([(ProportionOptPath + "/is_integral", "primitive")]);
        proportion.Precision = 1;
        Validate(composition, Fixtures.Parse(ProportionOpt)).ShouldBe([(ProportionOptPath + "/type", "primitive")]);
    }

    private static Element ProportionElement(Composition composition) =>
        composition.Content!.OfType<Ignixa.OpenEhr.Rm.Action>().Single()
            .Description.ShouldBeOfType<ItemTree>().Items!.OfType<Element>()
            .Single(element => element.ArchetypeNodeId == "at0002");

    private static DvProportion Proportion(ProportionKind kind, double numerator, double denominator, int? precision) =>
        new() { Type = (int)kind, Numerator = numerator, Denominator = denominator, Precision = precision };

    private static string IntegralAttribute(bool trueValid, bool falseValid) =>
        Attribute("is_integral", Primitive("BOOLEAN", "C_BOOLEAN",
            $"<true_valid>{(trueValid ? "true" : "false")}</true_valid><false_valid>{(falseValid ? "true" : "false")}</false_valid>"));

    private static OperationalTemplate IsIntegral(bool trueValid, bool falseValid) =>
        Constrained("DV_PROPORTION", IntegralAttribute(trueValid, falseValid));

    private static OperationalTemplate Constrained(string rmType, string attributes) =>
        Fixtures.ParseXml(Template(Attribute("content", ComplexObject("EVALUATION", "at0001",
            Attribute("data", ComplexObject("ITEM_SINGLE", "at0002",
                Attribute("item", ComplexObject("ELEMENT", "at0003",
                    Attribute("value", ComplexObject(rmType, "", attributes))))))))));

    private static Composition WithValue(DataValue value) => new()
    {
        ArchetypeNodeId = RootArchetypeId,
        ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
            TemplateId = new TemplateId { Value = "synthetic.en.v1" },
            RmVersion = "1.1.0",
        },
        Content =
        [
            new Evaluation
            {
                ArchetypeNodeId = "at0001",
                Data = new ItemSingle { ArchetypeNodeId = "at0002", Item = new Element { ArchetypeNodeId = "at0003", Value = value } },
            },
        ],
    };

    private static Composition OracleComposition(string variant) =>
        OpenEhrJson.Deserialize<Composition>(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "oracle-proportion", variant, "canonical.json")));

    private static IEnumerable<(string Path, string Code)> Validate(Composition composition, OperationalTemplate template) =>
        TemplateValidator.Validate(composition, template).Select(issue => (issue.Path, issue.Code));
}
