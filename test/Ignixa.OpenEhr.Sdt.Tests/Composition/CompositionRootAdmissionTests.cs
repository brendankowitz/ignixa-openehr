// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// The root spellings of a template are admitted by one rule for reading and writing (design section 2): a template
/// whose root id or EHRbase root spelling is the reserved context prefix <c>ctx</c> cannot be read in either shape, so
/// it is not written either, and both refusals are the same <c>unsupported-template</c>.
/// </summary>
public class CompositionRootAdmissionTests
{
    private const string TemplateId = "sdt_inline.v1";
    private const string RootTerm = "Inline";
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    private static readonly SdtIssue Unsupported = Issue("unsupported-template", "Unsupported template route.");

    private static WebTemplate Ordinary { get; } = Generate();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenATemplateIdThatGeneratesTheRootCtx_WhenWritten_ThenRefusedLikeItsRead(bool structured)
    {
        WebTemplate reserved = Generate(templateId: "CTX");
        Rm.Composition composition = Inline();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = "CTX" };

        reserved.Tree.Id.ShouldBe("ctx");
        Read(reserved, structured).ShouldBe(Unsupported);
        WriteRefusal(reserved, composition, structured).ShouldBe(Unsupported);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenARootArchetypeTermThatGeneratesTheAliasCtx_WhenWritten_ThenRefusedLikeItsRead(bool structured)
    {
        WebTemplate colliding = Generate(rootTerm: "Ctx");

        colliding.Tree.Id.ShouldBe(Ordinary.Tree.Id);
        Read(colliding, structured).ShouldBe(Unsupported);
        WriteRefusal(colliding, Inline(), structured).ShouldBe(Unsupported);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTheSameTemplateWithUnreservedSpellings_WhenWritten_ThenItReadsBackEqual(bool structured)
    {
        Rm.Composition composition = Inline();

        string written = structured ? WriteStructured(Ordinary, composition) : WriteFlat(Ordinary, composition);

        Canonical((structured ? ReadStructured(Ordinary, written) : ReadFlat(Ordinary, written)).Accepted()).ShouldBe(Canonical(composition));
    }

    /// <summary>
    /// The inline admin entry template with its template id and root archetype term replaced: the template id generates the
    /// root id, the term the EHRbase root spelling.
    /// </summary>
    private static WebTemplate Generate(string templateId = TemplateId, string rootTerm = RootTerm) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(OptXml.Root(
                "ADMIN_ENTRY",
                "openEHR-EHR-ADMIN_ENTRY.sdt_root.v1",
                OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0001", OptXml.Multiple("items", OptXml.Element("at0002")), lower: 1), 1, 1),
                OptXml.Term("at0000", "Admin") + OptXml.Term("at0001", "Tree") + OptXml.Term("at0002", "Text")))
            .Replace($"<template_id><value>{TemplateId}</value></template_id>", $"<template_id><value>{templateId}</value></template_id>", StringComparison.Ordinal)
            .Replace($"""<items id="text">{RootTerm}</items>""", $"""<items id="text">{rootTerm}</items>""", StringComparison.Ordinal)));

    /// <summary>A composition of the inline admin entry template with its text element, read from fields.</summary>
    private static Rm.Composition Inline()
    {
        string root = Ordinary.Tree.Id;
        string text = NestedClusters.Key(Ordinary, Ordinary.Tree.SelfAndDescendants().Single(node => node.Id == "text"));
        return ReadFlat(Ordinary, $$"""
            { {{Base}}, "{{root}}/category|code": "433", "{{root}}/category|value": "event", "{{root}}/category|terminology": "openehr",
              "{{text}}": "Some text" }
            """).Accepted();
    }

    private static SdtIssue Read(WebTemplate template, bool structured) =>
        (structured ? ReadStructured(template, """{ "ctx": { "language": "en" } }""") : ReadFlat(template, """{ "ctx/language": "en" }""")).Refused();
}
