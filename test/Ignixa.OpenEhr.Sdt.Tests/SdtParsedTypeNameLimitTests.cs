// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Examples;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// The template parser bounds every <c>rm_type_name</c> and <c>rm_attribute_name</c> at 256 characters as written, so no
/// web template, FLAT or STRUCTURED read or write, or example ever reads a longer one: a template with one is refused
/// when it is parsed, before any of them runs.
/// </summary>
public sealed class SdtParsedTypeNameLimitTests
{
    private const int Limit = 256;

    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    [Theory]
    [InlineData("padded")]
    [InlineData("long")]
    public void GivenATypeNameOfExactlyTheLimit_WhenItsWebTemplateIsGeneratedAndAFlatCompositionRead_ThenBothSucceed(string name)
    {
        WebTemplate template = WebTemplateGenerator.Generate(OptFixtures.Parse(Opt(name, Limit)));

        CompositionHarness.ReadFlat(template, Flat(template)).Accepted();
    }

    [Theory]
    [InlineData("padded")]
    [InlineData("long")]
    public void GivenATypeNameOneOverTheLimit_WhenTheTemplateIsParsed_ThenItIsRefusedSoNoWebTemplateOrFlatReadCanUseIt(string name)
    {
        OperationalTemplateParseException refusal = Should.Throw<OperationalTemplateParseException>(() => OptFixtures.Parse(Opt(name, Limit + 1)));

        refusal.Reason.ShouldBe($"'rm_type_name' exceeds the maximum length of {Limit} characters");
    }

    /// <summary>
    /// An event composition requiring an admin entry whose tree requires the group <c>at0001</c> (holding the required text
    /// <c>at0002</c>) and allows the element <c>at0003</c>. For <c>padded</c>, the group is a <c>CLUSTER</c> with whitespace
    /// inside its name (which the registry strips); for <c>long</c>, the element's value is of an unknown type. Either name
    /// is <paramref name="length"/> characters.
    /// </summary>
    private static string Opt(string name, int length)
    {
        string cluster = name == "padded" ? "CLU" + new string(' ', length - "CLUSTER".Length) + "STER" : "CLUSTER";
        string other = name == "padded" ? "DV_TEXT" : new string('X', length);
        return Composition(ExampleOpt.Entry(
            Complex(cluster, "at0001", Multiple("items", ExampleOpt.Item("at0002", Complex("DV_TEXT", string.Empty, lower: 1)), lower: 1), lower: 1)
            + Element("at0003", other),
            Term("at0000", "Entry") + Term("at0001", "Group") + Term("at0002", "Note") + Term("at0003", "Other"),
            lower: 1));
    }

    /// <summary>The FLAT document filling the required note with <c>x</c>.</summary>
    private static string Flat(WebTemplate template)
    {
        string root = template.Tree.Id;
        WebTemplateNode note = template.Tree.SelfAndDescendants().Single(node => node.Id == "note");
        return $"{{ {Base}, \"{root}/category|code\": \"433\", \"{root}/category|terminology\": \"openehr\", \"{root}/category|value\": \"event\", \"{NestedClusters.Key(template, note)}\": \"x\" }}";
    }
}
