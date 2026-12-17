// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>aqlPath predicates (design C.4): only ids a path can carry are written; name predicates are escaped.</summary>
public class WebTemplateGeneratorPathTests
{
    [Theory]
    [InlineData("at0009]/x[")]
    [InlineData("at0001,'x")]
    [InlineData("at[0001")]
    [InlineData("at0001'")]
    [InlineData("not a node id")]
    public void GivenNodeIdThatCannotBeAPathPredicate_WhenGenerated_ThenGenerationIsRefusedAsAnInvalidNodeId(string nodeId)
    {
        var template = OptFixtures.Parse(OptXml.Template(OptXml.Element(nodeId), OptXml.Term("at0000", "Inline cluster")));

        var issue = WebTemplateTrees.Refusal(template);

        issue.Code.ShouldBe("invalid-node-id");
        issue.Path.ShouldBe(OptXml.Cluster + "/items");
        issue.Message.ShouldBe("A node id or archetype id of the template cannot be written as a path predicate.");
    }
}
