// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ContributionWriteTests
{
    private static readonly Guid EhrId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset Time = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GivenNoVersions_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => Contribution([]));
    }

    [Fact]
    public void GivenTwoVersionsOfTheSameObject_WhenConstructed_ThenThrows()
    {
        var objectUid = Guid.NewGuid();
        VersionWrite[] versions = [CompositionCreate(objectUid), CompositionUpdate(objectUid)];

        Should.Throw<ArgumentException>(() => Contribution(versions));
    }

    [Fact]
    public void GivenTheVersionsListChangedAfterConstruction_WhenReadingVersions_ThenTheWriteIsUnaffected()
    {
        VersionWrite first = CompositionCreate(Guid.NewGuid());
        List<VersionWrite> versions = [first];
        ContributionWrite write = Contribution(versions);

        versions[0] = CompositionCreate(Guid.NewGuid());
        versions.Add(CompositionCreate(Guid.NewGuid()));

        write.Versions.ShouldBe([first]);
    }

    [Fact]
    public void GivenAWrite_WhenItsVersionsAreCastToAMutableListAndChanged_ThenTheChangeIsRejectedAndTheWriteIsUnaffected()
    {
        VersionWrite first = CompositionCreate(Guid.NewGuid());
        ContributionWrite write = Contribution([first]);
        var exposed = (IList<VersionWrite>)write.Versions;

        Should.Throw<NotSupportedException>(() => exposed[0] = CompositionCreate(first.VersionedObjectUid));

        write.Versions.ShouldBe([first]);
        write.Versions.ShouldNotBeAssignableTo<VersionWrite[]>();
    }

    [Fact]
    public void GivenAStatusOnlyWrite_WhenItsVersionsAreReachedThroughTheNonGenericSyncRoot_ThenNoMutableStorageIsExposed()
    {
        // ReadOnlyCollection and Array.AsReadOnly hand back their backing array as ICollection.SyncRoot; through it a
        // COMPOSITION could be slipped into a write whose RequiresModifiableEhr was derived without one.
        ContributionWrite write = Contribution([EhrStatusUpdate(Guid.NewGuid())]);
        var collection = (ICollection)write.Versions;

        Should.Throw<NotSupportedException>(() => collection.SyncRoot);

        write.RequiresModifiableEhr.ShouldBeFalse();
        write.Versions.ShouldHaveSingleItem().Kind.ShouldBe(VersionedObjectKind.EhrStatus);
    }

    [Fact]
    public void GivenANullVersion_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => Contribution([CompositionCreate(Guid.NewGuid()), null!]))
            .ParamName.ShouldBe("versions");
    }

    [Fact]
    public void GivenVersionsOfDifferentObjects_WhenConstructed_ThenKeepsThemInOrder()
    {
        VersionWrite first = CompositionCreate(Guid.NewGuid());
        VersionWrite second = CompositionCreate(Guid.NewGuid());

        ContributionWrite write = Contribution([first, second]);

        write.Versions.ShouldBe([first, second]);
    }

    [Fact]
    public void GivenEhrStatusCreateWithoutNewEhr_WhenConstructed_ThenThrowsBecauseAnEhrHasOneStatusCreatedWithIt()
    {
        Should.Throw<ArgumentException>(() => Contribution([EhrStatusCreate(Guid.NewGuid())]));
    }

    [Fact]
    public void GivenNewEhrWithoutAnEhrStatusCreate_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Contribution([CompositionCreate(Guid.NewGuid())], new NewEhrWrite(EhrId, "sys", Time)));
    }

    [Fact]
    public void GivenNewEhrForAnotherEhrId_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Contribution([EhrStatusCreate(Guid.NewGuid())], new NewEhrWrite(Guid.NewGuid(), "sys", Time)));
    }

    [Fact]
    public void GivenNewEhrWithOneEhrStatusCreate_WhenConstructed_ThenSucceeds()
    {
        ContributionWrite write = Contribution([EhrStatusCreate(Guid.NewGuid())], new NewEhrWrite(EhrId, "sys", Time));

        write.NewEhr.ShouldNotBeNull().EhrId.ShouldBe(EhrId);
    }

    [Fact]
    public void GivenStatusOnlyContribution_WhenConstructed_ThenItDoesNotRequireAModifiableEhr()
    {
        ContributionWrite existing = Contribution([EhrStatusUpdate(Guid.NewGuid())]);
        ContributionWrite created = Contribution([EhrStatusCreate(Guid.NewGuid())], new NewEhrWrite(EhrId, "sys", Time));

        existing.RequiresModifiableEhr.ShouldBeFalse();
        created.RequiresModifiableEhr.ShouldBeFalse();
    }

    [Fact]
    public void GivenContributionWithACompositionVersion_WhenConstructed_ThenItRequiresAModifiableEhrWhateverElseItHolds()
    {
        ContributionWrite compositionOnly = Contribution([CompositionCreate(Guid.NewGuid())]);
        ContributionWrite withStatus = Contribution([EhrStatusUpdate(Guid.NewGuid()), CompositionUpdate(Guid.NewGuid())]);
        ContributionWrite withNewEhr = Contribution(
            [EhrStatusCreate(Guid.NewGuid()), CompositionCreate(Guid.NewGuid())], new NewEhrWrite(EhrId, "sys", Time));

        compositionOnly.RequiresModifiableEhr.ShouldBeTrue();
        withStatus.RequiresModifiableEhr.ShouldBeTrue();
        withNewEhr.RequiresModifiableEhr.ShouldBeTrue();
    }

    private static ContributionWrite Contribution(IReadOnlyList<VersionWrite> versions, NewEhrWrite? newEhr = null) =>
        new(Guid.NewGuid(), EhrId, new AuditDetails(), Time, versions, newEhr);

    private static VersionWrite CompositionCreate(Guid objectUid) =>
        new(
            VersionedObjectKind.Composition,
            objectUid,
            VersionOperation.Create,
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            null,
            new AuditDetails(),
            OpenEhrTerms.Complete,
            Time,
            new Composition());

    private static VersionWrite CompositionUpdate(Guid objectUid) =>
        new(
            VersionedObjectKind.Composition,
            objectUid,
            VersionOperation.Update,
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 2),
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            new AuditDetails(),
            OpenEhrTerms.Complete,
            Time,
            new Composition());

    private static VersionWrite EhrStatusCreate(Guid objectUid) =>
        new(
            VersionedObjectKind.EhrStatus,
            objectUid,
            VersionOperation.Create,
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            null,
            new AuditDetails(),
            OpenEhrTerms.Complete,
            Time,
            new EhrStatus());

    private static VersionWrite EhrStatusUpdate(Guid objectUid) =>
        new(
            VersionedObjectKind.EhrStatus,
            objectUid,
            VersionOperation.Update,
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 2),
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            new AuditDetails(),
            OpenEhrTerms.Complete,
            Time,
            new EhrStatus());
}
