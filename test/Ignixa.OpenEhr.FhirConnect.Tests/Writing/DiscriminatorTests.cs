// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class DiscriminatorTests
{
    [Theory]
    [InlineData("identifier.where(system='urn:a')", "identifier.where(system='urn:b')", true)]
    [InlineData("identifier.where(type.text='a')", "identifier.where(type.text='b')", true)]
    [InlineData("telecom.where(system='phone').where(rank='1')", "telecom.where(use='work').where(rank='2')", true)]
    [InlineData("identifier.where(system='urn:a')", "identifier.where(value='b')", false)]
    [InlineData("contact.where(name.period.start='2020')", "contact.where(period.start='2021')", false)]
    [InlineData("identifier.where(type.coding.system='urn:a')", "identifier.where(type.coding.system='urn:b')", false)]
    [InlineData("name.where(given='a')", "name.where(given='b')", false)]
    [InlineData("telecom.where(rank='+1')", "telecom.where(rank='1')", false)]
    [InlineData("identifier", "identifier.where(system='urn:b')", false)]
    public void GivenSelectorsOnOneCollection_WhenComparingInEitherOrder_ThenOnlyConflictingSingletonLiteralsProveDisjointness(
        string firstPath, string secondPath, bool disjoint)
    {
        var first = Constraints(firstPath);
        var second = Constraints(secondPath);

        Discriminator.AreProvablyDisjoint(first, second).ShouldBe(disjoint);
        Discriminator.AreProvablyDisjoint(second, first).ShouldBe(disjoint);
    }

    private static IReadOnlyList<Discriminator> Constraints(string path)
    {
        var session = new WriterSession();
        var writer = session.Create("Patient");
        return session.Resolve(writer, writer.Root, path).Node.Discriminators;
    }
}
