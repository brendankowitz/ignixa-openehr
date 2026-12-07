// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
        write.RequiresModifiableEhr.ShouldBeFalse();
    }

    [Fact]
    public void GivenExistingEhrContributionRequiringAModifiableEhr_WhenConstructed_ThenTheRequirementIsKept()
    {
        var write = new ContributionWrite(
            Guid.NewGuid(), EhrId, new AuditDetails(), Time, [CompositionCreate(Guid.NewGuid())], requiresModifiableEhr: true);

        write.RequiresModifiableEhr.ShouldBeTrue();
    }

    [Fact]
    public void GivenNewEhrRequiringAModifiableEhr_WhenConstructed_ThenThrowsBecauseANewEhrHasNoPriorStatus()
    {
        Should.Throw<ArgumentException>(
                () => new ContributionWrite(
                    Guid.NewGuid(),
                    EhrId,
                    new AuditDetails(),
                    Time,
                    [EhrStatusCreate(Guid.NewGuid())],
                    new NewEhrWrite(EhrId, "sys", Time),
                    requiresModifiableEhr: true))
            .ParamName.ShouldBe("requiresModifiableEhr");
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
}
