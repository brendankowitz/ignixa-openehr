// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Compares each parsed tree with an independent XML census, so a constraint object the parser silently
/// loses (or invents) is caught: the walked nodes must be exactly the XML's addressable <c>children</c>, in
/// document order, and every stray <c>children</c> element must be reported as an issue.
/// </summary>
public class TreeCensusTests
{
    [Theory]
    [MemberData(nameof(Fixtures.ValidNames), MemberType = typeof(Fixtures))]
    public void GivenValidCnfTemplate_WhenWalkingTheParsedTree_ThenItHoldsExactlyTheAddressableXmlObjectsInOrder(string name)
    {
        AssertMatchesCensus(Fixtures.FullPath(name));
    }

    [Fact]
    public void GivenTheLabReport_WhenWalkingTheParsedTree_ThenItHoldsExactlyTheAddressableXmlObjectsInOrder()
    {
        AssertMatchesCensus(Fixtures.TestDataPath("lab_report.opt"));
    }

    private static void AssertMatchesCensus(string path)
    {
        var (retained, strays) = XmlCensus.Take(path);
        var template = Fixtures.ParseFile(path);

        TemplateWalker.Walk(template).Select(entry => entry.Node.RmTypeName).ShouldBe(retained);
        template.Issues.Count.ShouldBe(strays);
    }
}
