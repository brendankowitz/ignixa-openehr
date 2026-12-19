// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class CommitResultTests
{
    [Fact]
    public void GivenTheResultHierarchy_WhenItsKindsAreListed_ThenTheyAreExactlyTheCommittedCaseAndTheFailedPreconditions()
    {
        // Pins the closed hierarchy so adding a kind is a deliberate contract change that every switch over it must handle
        // (ContributionCommitter.Map and the FHIR committer's).
        Type[] kinds = typeof(CommitResult)
            .GetNestedTypes()
            .Where(type => typeof(CommitResult).IsAssignableFrom(type))
            .ToArray();

        kinds.Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal).ShouldBe(
        [
            "AlreadyDeleted", "AssociationConflict", "Committed", "ContributionAlreadyExists", "DirectoryAlreadyExists", "EhrAlreadyExists", "EhrNotFound",
            "EhrNotModifiable", "KindMismatch", "NotLatest", "ReceiptAlreadyCommitted", "SourcePurged", "SubjectAlreadyLinked", "SubjectLinkMismatch",
            "TemplateChanged", "VersionConflict", "VersionedObjectAlreadyExists", "VersionedObjectNotFound",
        ]);
        kinds.ShouldAllBe(type => type.IsSealed);
    }

    [Fact]
    public void GivenTwoSourcePurgedResults_WhenCompared_ThenTheyAreEqualExactlyWhenTheirSourcesAre()
    {
        var source = new Ingestion.SourceResourceKey("https://fhir.example/r4", "Observation", "obs-1");

        new CommitResult.SourcePurged(source).ShouldBe(new CommitResult.SourcePurged(new Ingestion.SourceResourceKey("https://fhir.example/r4", "Observation", "obs-1")));
        new CommitResult.SourcePurged(source).ShouldNotBe(new CommitResult.SourcePurged(new Ingestion.SourceResourceKey("https://fhir.example/r4", "Observation", "obs-2")));

    }

    [Fact]
    public void GivenAPurgedSourceRefusal_WhenItsExceptionIsBuilt_ThenItsMessageIsFixedAndNamesNoSource()
    {
        new Purge.SourcePurgedException().Message.ShouldBe("The FHIR source was physically deleted from this server; nothing was recorded for it.");
        new Purge.SourcePurgedException().ShouldBeAssignableTo<InvalidOperationException>();
    }

    [Fact]
    public void GivenTwoTemplateChangedResults_WhenCompared_ThenTheyAreEqualExactlyWhenTheTemplateIdsAreOrdinallyEqual()
    {
        new CommitResult.TemplateChanged("vitals").ShouldBe(new CommitResult.TemplateChanged("vitals"));
        new CommitResult.TemplateChanged("vitals").ShouldNotBe(new CommitResult.TemplateChanged("Vitals"));
    }
}
