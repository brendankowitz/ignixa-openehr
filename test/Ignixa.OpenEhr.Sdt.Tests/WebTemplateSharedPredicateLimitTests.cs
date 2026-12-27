// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// R40e C002, closed by the parser's identifier limit: telling shared predicates apart hashes a node's predicate once per
/// listed name, so its width was a multiplier. A node id is now at most 256 characters, refused past it when the template
/// is parsed, so each hash is a small constant; at the limit, names on one identity and names spread over identities that
/// share a node id still put the name in each path's predicate.
/// </summary>
public class WebTemplateSharedPredicateLimitTests
{
    private const int Limit = 256;

    private static readonly string NodeId = "at" + new string('1', Limit - 2);

    [Fact]
    public void GivenANodeIdOneOverTheLimitWithManyNames_WhenTheTemplateIsParsed_ThenItIsRefusedBeforeAnyPredicateIsHashed()
    {
        string over = "at" + new string('1', Limit - 1);

        Should.Throw<OperationalTemplateParseException>(() => OneIdentity(over, Names(64)))
            .Reason.ShouldBe("'node_id' exceeds the maximum length of 256 characters");
    }

    [Fact]
    public void GivenManyNamesOnOneIdentityAtTheLimit_WhenGenerated_ThenEveryNodeCarriesItsNameInItsPredicate()
    {
        string[] names = Names(64);

        WebTemplate template = WebTemplateGenerator.Generate(OneIdentity(NodeId, names));

        Paths(template).ShouldBe([.. names.Select(name => $"{OptXml.Cluster}/items[{NodeId},'{name}']/value")], ignoreOrder: true);
    }

    [Fact]
    public void GivenNamesSpreadOverIdentitiesSharingANodeIdAtTheLimit_WhenGenerated_ThenEveryNodeCarriesItsNameInItsPredicate()
    {
        string[] names = Names(8);
        string items = string.Concat(names.Select(name => OptXml.Element(NodeId, attributes: OptXml.NameList(false, name))));

        WebTemplate template = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Template(items, OptXml.Term("at0000", "Inline cluster") + OptXml.Term(NodeId, "Named"))));

        Paths(template).ShouldBe([.. names.Select(name => $"{OptXml.Cluster}/items[{NodeId},'{name}']/value")], ignoreOrder: true);
    }

    private static OperationalTemplate OneIdentity(string nodeId, string[] names) =>
        OptFixtures.Parse(OptXml.Template(OptXml.Element(nodeId, attributes: OptXml.NameList(false, names)), OptXml.Term("at0000", "Inline cluster") + OptXml.Term(nodeId, "Named")));

    private static string[] Names(int count) => [.. Enumerable.Range(0, count).Select(index => "n" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    private static string[] Paths(WebTemplate template) =>
        [.. template.Tree.SelfAndDescendants().Where(node => node.Kind == WebTemplateNodeKind.ElementValue).Select(node => node.AqlPath)];
}
