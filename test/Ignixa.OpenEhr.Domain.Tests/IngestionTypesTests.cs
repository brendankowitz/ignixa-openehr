// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class IngestionTypesTests
{
    [Theory]
    [InlineData("", "Observation", "1")]
    [InlineData("fhir", "", "1")]
    [InlineData("fhir", "Observation", "")]
    public void GivenEmptyPart_WhenSourceResourceKeyConstructed_ThenThrows(string endpoint, string type, string logicalId)
    {
        Should.Throw<ArgumentException>(() => new SourceResourceKey(endpoint, type, logicalId));
    }

    [Fact]
    public void GivenEmptyVersionId_WhenSourceVersionKeyConstructed_ThenThrows()
    {
        var resource = new SourceResourceKey("fhir", "Observation", "1");

        Should.Throw<ArgumentException>(() => new SourceVersionKey(resource, string.Empty));
    }

    [Fact]
    public void GivenAssociationForAnotherResource_WhenIngestionWriteConstructed_ThenThrows()
    {
        var receipt = new SourceVersionKey(new SourceResourceKey("fhir", "Observation", "1"), "1");
        var association = new SourceAssociation(
            new SourceResourceKey("fhir", "Observation", "2"), Guid.NewGuid(), Guid.NewGuid());

        Should.Throw<ArgumentException>(() => new IngestionWrite(receipt, association, null));
    }

    [Fact]
    public void GivenAssociationForTheReceiptResource_WhenIngestionWriteConstructed_ThenSucceeds()
    {
        var resource = new SourceResourceKey("fhir", "Observation", "1");
        var association = new SourceAssociation(resource, Guid.NewGuid(), Guid.NewGuid());

        var write = new IngestionWrite(new SourceVersionKey(resource, "1"), association, null);

        write.Association.ShouldBe(association);
    }

    [Fact]
    public void GivenNoPreconditionStated_WhenIngestionWriteConstructed_ThenExpectedAssociationIsNull()
    {
        var write = new IngestionWrite(new SourceVersionKey(new SourceResourceKey("fhir", "Observation", "1"), "1"), null, null);

        write.ExpectedAssociation.ShouldBeNull();
    }

    [Fact]
    public void GivenExpectedAssociationForAnotherResource_WhenSet_ThenThrows()
    {
        var receipt = new SourceVersionKey(new SourceResourceKey("fhir", "Observation", "1"), "1");
        var other = new SourceAssociation(new SourceResourceKey("fhir", "Observation", "2"), Guid.NewGuid(), Guid.NewGuid());
        var write = new IngestionWrite(receipt, null, null);

        Should.Throw<ArgumentException>(() => new IngestionWrite(receipt, null, null)
        {
            ExpectedAssociation = new AssociationPrecondition(other),
        });
        Should.Throw<ArgumentException>(() => write with { ExpectedAssociation = new AssociationPrecondition(other) });
    }

    [Fact]
    public void GivenExpectedAssociationForTheReceiptResourceOrNone_WhenSet_ThenItIsKept()
    {
        var resource = new SourceResourceKey("fhir", "Observation", "1");
        var current = new SourceAssociation(resource, Guid.NewGuid(), Guid.NewGuid());
        var write = new IngestionWrite(new SourceVersionKey(resource, "2"), null, null)
        {
            ExpectedAssociation = new AssociationPrecondition(current),
        };

        write.ExpectedAssociation.ShouldBe(new AssociationPrecondition(current));
        (write with { ExpectedAssociation = AssociationPrecondition.NoneExists }).ExpectedAssociation!.Expected.ShouldBeNull();
    }
}
