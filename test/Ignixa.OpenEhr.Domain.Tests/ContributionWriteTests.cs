// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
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

    [Fact]
    public void GivenAWriteWithoutExpectedTemplates_WhenRead_ThenTheyAreNotStated()
    {
        Contribution([CompositionCreate(Guid.NewGuid())]).ExpectedTemplates.ShouldBeNull();
    }

    [Fact]
    public void GivenContributionWithAFolderVersion_WhenConstructed_ThenItRequiresAModifiableEhr()
    {
        // is_modifiable governs everything in the EHR but its EHR_STATUS, the directory included.
        ContributionWrite created = Contribution([FolderVersion(Guid.NewGuid(), VersionOperation.Create)]);
        ContributionWrite deleted = Contribution([FolderVersion(Guid.NewGuid(), VersionOperation.Delete)]);
        ContributionWrite withStatus = Contribution([EhrStatusUpdate(Guid.NewGuid()), FolderVersion(Guid.NewGuid(), VersionOperation.Update)]);

        created.RequiresModifiableEhr.ShouldBeTrue();
        deleted.RequiresModifiableEhr.ShouldBeTrue();
        withStatus.RequiresModifiableEhr.ShouldBeTrue();
    }

    [Fact]
    public void GivenTwoFolderVersions_WhenConstructed_ThenThrowsBecauseAnEhrHasOneDirectory()
    {
        Should.Throw<ArgumentException>(
                () => Contribution([FolderVersion(Guid.NewGuid(), VersionOperation.Create), FolderVersion(Guid.NewGuid(), VersionOperation.Update)]))
            .ParamName.ShouldBe("versions");
        (Contribution([CompositionCreate(Guid.NewGuid())]) with { ExpectedTemplates = null }).ExpectedTemplates.ShouldBeNull();
    }

    [Fact]
    public void GivenExpectedTemplates_WhenTheCallersMapChangesAfterInit_ThenTheWriteKeepsWhatWasGiven()
    {
        TemplateRevision vitals = TemplateRevision.Of("<vitals/>");
        Dictionary<string, TemplateRevision> source = new(StringComparer.Ordinal) { ["vitals"] = vitals };
        ContributionWrite write = Contribution([CompositionCreate(Guid.NewGuid())]) with { ExpectedTemplates = source };

        source["vitals"] = TemplateRevision.Of("<changed/>");
        source["other"] = TemplateRevision.Of("<other/>");

        write.ExpectedTemplates.ShouldNotBeNull().ShouldBe([new KeyValuePair<string, TemplateRevision>("vitals", vitals)]);
    }

    [Fact]
    public void GivenExpectedTemplates_WhenCastToAMutableDictionaryAndChanged_ThenTheChangeIsRejected()
    {
        TemplateRevision vitals = TemplateRevision.Of("<vitals/>");
        ContributionWrite write = Contribution([CompositionCreate(Guid.NewGuid())]) with
        {
            ExpectedTemplates = new Dictionary<string, TemplateRevision> { ["vitals"] = vitals },
        };
        var exposed = (IDictionary<string, TemplateRevision>)write.ExpectedTemplates!;

        Should.Throw<NotSupportedException>(() => exposed["vitals"] = TemplateRevision.Of("<changed/>"));
        Should.Throw<NotSupportedException>(() => exposed.Add("other", vitals));

        write.ExpectedTemplates!["vitals"].ShouldBe(vitals);
        write.ExpectedTemplates.Count.ShouldBe(1);
    }

    [Fact]
    public void GivenExpectedTemplatesKeyedCaseInsensitively_WhenCopied_ThenTheCopyComparesTemplateIdsOrdinally()
    {
        TemplateRevision vitals = TemplateRevision.Of("<vitals/>");
        ContributionWrite write = Contribution([CompositionCreate(Guid.NewGuid())]) with
        {
            ExpectedTemplates = new Dictionary<string, TemplateRevision>(StringComparer.OrdinalIgnoreCase) { ["Vitals"] = vitals },
        };

        write.ExpectedTemplates!.ContainsKey("Vitals").ShouldBeTrue();
        write.ExpectedTemplates.ContainsKey("vitals").ShouldBeFalse();
        write.ExpectedTemplates.ContainsKey("Vitals ").ShouldBeFalse();
    }

    [Fact]
    public void GivenExpectedTemplatesWithANullRevision_WhenInitialised_ThenItThrowsArgumentException()
    {
        ContributionWrite write = Contribution([CompositionCreate(Guid.NewGuid())]);

        Should.Throw<ArgumentException>(() => write with { ExpectedTemplates = new Dictionary<string, TemplateRevision> { ["vitals"] = null! } });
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

    private static VersionWrite FolderVersion(Guid objectUid, VersionOperation operation)
    {
        bool isCreate = operation == VersionOperation.Create;
        bool isDelete = operation == VersionOperation.Delete;
        return new(
            VersionedObjectKind.Folder,
            objectUid,
            operation,
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", isCreate ? 1 : 2),
            isCreate ? null : ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            new AuditDetails(),
            isDelete ? OpenEhrTerms.LifecycleDeleted : OpenEhrTerms.Complete,
            Time,
            isDelete ? null : new Folder());
    }
}
