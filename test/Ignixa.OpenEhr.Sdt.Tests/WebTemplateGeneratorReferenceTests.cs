// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Internal references are expanded at their use site (design C.3); broken or endless ones are refused.</summary>
public class WebTemplateGeneratorReferenceTests
{
    private const string Contacts = "/content[openEHR-EHR-CLUSTER.sdt_references.v1]";

    private static readonly Lazy<WebTemplate> Template = new(() => WebTemplateTrees.Generate(OptFixtures.InternalReferences));

    [Fact]
    public void GivenNamedReference_WhenGenerated_ThenTheTargetSubtreeIsGeneratedAtTheUseSiteWithItsIdAndOccurrences()
    {
        var contacts = Template.Value.Tree.At("contacts");
        contacts.ChildIds().ShouldBe(["address", "postal_address", "holder", "billing_address"]);

        var postal = contacts.At("postal_address");
        postal.Name.ShouldBe("Postal address");
        postal.RmType.ShouldBe("CLUSTER");
        postal.NodeId.ShouldBe("at0003");
        (postal.Min, postal.Max).ShouldBe((0, -1));
        postal.AqlPath.ShouldBe(Contacts + "/items[at0003]");
        postal.ChildIds().ShouldBe(["street"]);
        postal.At("street").AqlPath.ShouldBe(Contacts + "/items[at0003]/items[at0002]/value");

        var step = postal.Route.ShouldHaveSingleItem();
        step.UseSite.ShouldBeOfType<ArchetypeInternalRef>();
        step.Effective.ShouldBeSameAs(OptFixtures.Load(OptFixtures.InternalReferences).FindByPath(Contacts + "/items[at0001]").Single());
        step.Predicate.ShouldBe("at0003");
    }

    [Fact]
    public void GivenAnonymousReference_WhenGenerated_ThenItTakesTheTargetNodeIdAndName()
    {
        var address = Template.Value.Tree.At("contacts", "holder", "address");

        address.NodeId.ShouldBe("at0001");
        address.Name.ShouldBe("Address");
        (address.Min, address.Max).ShouldBe((1, 1));
        address.AqlPath.ShouldBe(Contacts + "/items[at0004]/items[at0001]");
        address.At("street").AqlPath.ShouldBe(Contacts + "/items[at0004]/items[at0001]/items[at0002]/value");
    }

    [Fact]
    public void GivenChainedReference_WhenGenerated_ThenItResolvesToTheFinalTargetUnderItsOwnId()
    {
        var billing = Template.Value.Tree.At("contacts", "billing_address");

        billing.NodeId.ShouldBe("at0005");
        (billing.Min, billing.Max).ShouldBe((0, 1));
        billing.AqlPath.ShouldBe(Contacts + "/items[at0005]");
        billing.At("street").AqlPath.ShouldBe(Contacts + "/items[at0005]/items[at0002]/value");
    }

    [Fact]
    public void GivenReferenceToAMissingTarget_WhenGenerated_ThenGenerationIsRefusedAsUnresolved()
    {
        var issue = WebTemplateTrees.Refusal(OptFixtures.Load(OptFixtures.UnresolvedReference));

        issue.Code.ShouldBe("unresolved-reference");
        issue.Path.ShouldBe("/content[openEHR-EHR-CLUSTER.sdt_unresolved.v1]/items");
        issue.Message.ShouldBe("An internal reference of the template could not be resolved.");
    }

    [Fact]
    public void GivenReferenceToItsOwnAncestor_WhenGenerated_ThenExpansionStopsAtTheDepthLimit()
    {
        var issue = WebTemplateTrees.Refusal(OptFixtures.Load(OptFixtures.CyclicReference));

        issue.Code.ShouldBe("depth-limit");
        issue.Message.ShouldBe("The web template depth limit was exceeded.");
        issue.Path.ShouldStartWith("/content[openEHR-EHR-CLUSTER.sdt_cyclic.v1]/items[at0001]/items[at0002]/items[at0002]");
    }

    [Fact]
    public void GivenReferenceWhoseTargetStepHasASiblingReferenceTheResolverSkips_WhenGenerated_ThenItGenerates()
    {
        // The target path of at0005 ends at the reference at0010, whose sibling at0011 is a named reference with another
        // id and no target. Resolving at0005 never looks at at0011 (its id cannot match the step); nor does generation,
        // as an element's null_flavour is not generated.
        var nullFlavour = OptXml.Single(
            "null_flavour",
            OptXml.Reference("DV_CODED_TEXT", "at0010", "/items[at0003]/value") + OptXml.Reference("DV_CODED_TEXT", "at0011", "/items[at0099]"));
        var items =
            OptXml.Element("at0001", attributes: nullFlavour)
            + OptXml.Element("at0003", "DV_CODED_TEXT")
            + OptXml.Complex("ELEMENT", "at0004", OptXml.Single("value", OptXml.Reference("DV_CODED_TEXT", "at0005", "/items[at0001]/null_flavour[at0010]", lower: 1)));
        var terms = OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Holder") + OptXml.Term("at0003", "Coded")
            + OptXml.Term("at0004", "Copy") + OptXml.Term("at0010", "Flavour") + OptXml.Term("at0011", "Broken");

        var template = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Template(items, terms)));

        template.ByPath(OptXml.Cluster + "/items[at0004]/value").RmType.ShouldBe("DV_CODED_TEXT");
    }

    [Fact]
    public void GivenReferenceWhoseTargetPathPassesThroughAnotherReference_WhenGenerated_ThenItReachesTheTargetThroughIt()
    {
        var items =
            OptXml.Complex("CLUSTER", "at0001", OptXml.Multiple("items", OptXml.Complex("CLUSTER", "at0002", OptXml.Multiple("items", OptXml.Element("at0003")))))
            + OptXml.Reference("CLUSTER", "at0004", "/items[at0001]")
            + OptXml.Reference("ELEMENT", "at0005", "/items[at0004]/items[at0002]/items[at0003]");
        var terms = OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Outer") + OptXml.Term("at0002", "Inner")
            + OptXml.Term("at0003", "Leaf") + OptXml.Term("at0004", "Outer copy") + OptXml.Term("at0005", "Leaf copy");

        var template = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Template(items, terms)));

        template.ByPath(OptXml.Cluster + "/items[at0005]/value").Name.ShouldBe("Leaf copy");
    }
}
