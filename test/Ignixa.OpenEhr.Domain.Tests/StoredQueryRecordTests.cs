// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class StoredQueryRecordTests
{
    private static readonly QualifiedQueryName Name = QualifiedQueryName.Parse("org.openehr::compositions");
    private static readonly QueryVersion Version = new(1, 0, 0);

    [Fact]
    public void GivenValidValues_WhenConstructed_ThenThePropertiesAreThem()
    {
        var saved = new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);

        var record = new StoredQueryRecord(Name, Version, "AQL", "SELECT e/ehr_id/value FROM EHR e", saved);

        record.Name.ShouldBe(Name);
        record.Version.ShouldBe(Version);
        record.QueryType.ShouldBe("AQL");
        record.Q.ShouldBe("SELECT e/ehr_id/value FROM EHR e");
        record.Saved.ShouldBe(saved);
    }

    [Theory]
    [InlineData("", "SELECT 1")]
    [InlineData("AQL", "")]
    public void GivenAnEmptyTypeOrQuery_WhenConstructed_ThenItThrows(string queryType, string q)
    {
        Should.Throw<ArgumentException>(() => new StoredQueryRecord(Name, Version, queryType, q, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void GivenNullArguments_WhenConstructed_ThenItThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => new StoredQueryRecord(null!, Version, "AQL", "SELECT 1", DateTimeOffset.UnixEpoch));
        Should.Throw<ArgumentNullException>(() => new StoredQueryRecord(Name, Version, null!, "SELECT 1", DateTimeOffset.UnixEpoch));
        Should.Throw<ArgumentNullException>(() => new StoredQueryRecord(Name, Version, "AQL", null!, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void GivenTwoRecordsWithTheSameValues_WhenCompared_ThenTheyAreEqual()
    {
        var one = new StoredQueryRecord(Name, Version, "AQL", "SELECT 1", DateTimeOffset.UnixEpoch);
        var two = new StoredQueryRecord(QualifiedQueryName.Parse("org.openehr::compositions"), new QueryVersion(1, 0, 0), "AQL", "SELECT 1", DateTimeOffset.UnixEpoch);

        two.ShouldBe(one);
    }
}
