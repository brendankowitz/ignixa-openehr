// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

public class RmCollectionFactoryTests
{
    [Fact]
    public void GivenRegisteredListAndHashShapes_WhenCreatingContainers_ThenTheExactStorageTypeIsUsed()
    {
        var attributes = RmTypeRegistry.All.SelectMany(type => type.Attributes)
            .Where(attribute => attribute.ContainerType is "List" or "Hash")
            .DistinctBy(attribute => attribute.ClrType);

        foreach (var attribute in attributes)
        {
            var first = RmCollectionFactory.Create(attribute).ShouldNotBeNull();
            var second = RmCollectionFactory.Create(attribute).ShouldNotBeNull();
            first.GetType().ShouldBe(attribute.ClrType);
            first.Count.ShouldBe(0);
            first.ShouldNotBeSameAs(second);
        }
    }

    [Fact]
    public void GivenRmCollections_WhenCopying_ThenTheTypedContainersAndTheirValuesAreIndependent()
    {
        var identifier = new DvIdentifier { Id = "original" };
        var party = new PartyIdentified { Identifiers = [identifier] };
        var extract = new GenericContentItem { OtherDetails = new Dictionary<string, string> { ["format"] = "original" } };
        var multimedia = new DvMultimedia { Data = [7, 8] };

        var copiedParty = Copy(party);
        var copiedExtract = Copy(extract);
        var copiedMultimedia = Copy(multimedia);
        identifier.Id = "changed";
        party.Identifiers.Clear();
        extract.OtherDetails["format"] = "changed";
        multimedia.Data[0] = 0;

        copiedParty.Identifiers!.ShouldHaveSingleItem().Id.ShouldBe("original");
        copiedExtract.OtherDetails!["format"].ShouldBe("original");
        copiedMultimedia.Data.ShouldBe(new byte[] { 7, 8 });
    }

    private static T Copy<T>(T source)
        where T : class
    {
        var copier = new RmInputCopy(null);
        copier.TryCopy(source, DiagnosticPath.Root, out var result).ShouldBeTrue();
        return result.ShouldBeOfType<T>();
    }
}
