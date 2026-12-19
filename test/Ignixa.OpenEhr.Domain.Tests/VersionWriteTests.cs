// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class VersionWriteTests
{
    private static readonly Guid ObjectUid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Time = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GivenValidCreate_WhenConstructed_ThenKeepsValues()
    {
        VersionWrite write = Create(VersionOperation.Create, Version(1), null, new Composition());

        write.Operation.ShouldBe(VersionOperation.Create);
        write.ExpectedPrecedingVersionUid.ShouldBeNull();
        write.Uid.Value.ShouldBe($"{ObjectUid:D}::sys::1");
    }

    [Fact]
    public void GivenCreateWithExpectedPreceding_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, Version(1), Version(1), new Composition()));
    }

    [Fact]
    public void GivenCreateWithTrunkVersionAboveOne_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, Version(2), null, new Composition()));
    }

    [Fact]
    public void GivenUpdateWithoutExpectedPreceding_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Update, Version(2), null, new Composition()));
    }

    [Fact]
    public void GivenOperationWithoutData_WhenConstructedAsCreateOrUpdate_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, Version(1), null, null));
        Should.Throw<ArgumentException>(() => Create(VersionOperation.Update, Version(2), Version(1), null));
    }

    [Fact]
    public void GivenDeleteWithData_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Delete, Version(2), Version(1), new Composition(), OpenEhrTerms.LifecycleDeleted));
    }

    [Fact]
    public void GivenDeleteWithoutDeletedLifecycleState_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Delete, Version(2), Version(1), null, OpenEhrTerms.Complete));
    }

    [Fact]
    public void GivenUpdateWithDeletedLifecycleState_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Update, Version(2), Version(1), new Composition(), OpenEhrTerms.LifecycleDeleted));
    }

    [Fact]
    public void GivenValidDelete_WhenConstructed_ThenHasNoData()
    {
        VersionWrite write = Create(
            VersionOperation.Delete, Version(2), Version(1), null, OpenEhrTerms.LifecycleDeleted);

        write.Data.ShouldBeNull();
    }

    [Fact]
    public void GivenDataOfAnotherKind_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, Version(1), null, new EhrStatus(), kind: VersionedObjectKind.Composition));
    }

    [Theory]
    [InlineData("patients", null)]
    [InlineData(null, "p-1")]
    [InlineData("patients", "")]
    [InlineData("", "p-1")]
    public void GivenEhrStatusWithAHalfSpecifiedExternalRef_WhenConstructed_ThenThrows(string? @namespace, string? id)
    {
        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, Version(1), null, Status(@namespace, id)))
            .ParamName.ShouldBe("data");
    }

    [Fact]
    public void GivenVersionUidOfAnotherObject_WhenConstructed_ThenThrows()
    {
        ObjectVersionId other = ObjectVersionId.Create(Guid.NewGuid().ToString("D"), "sys", 1);

        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, other, null, new Composition()));
    }

    // The same UUID spelled otherwise: the RM reads the hyphenless N form as an internet id, and stores compare uids
    // ordinally, so only the canonical lower-case D form may become a stored version uid.
    [Theory]
    [InlineData("N")]
    [InlineData("upper-D")]
    public void GivenVersionUidWhoseObjectIdIsNotTheCanonicalDForm_WhenConstructed_ThenThrowsArgumentException(string spelling)
    {
        var objectUid = Guid.Parse("abcdef01-2345-6789-abcd-ef0123456789");
        string objectId = spelling == "N" ? objectUid.ToString("N") : objectUid.ToString("D").ToUpperInvariant();
        ObjectVersionId uid = ObjectVersionId.Create(objectId, "sys", 1);

        Should.Throw<ArgumentException>(
                () => new VersionWrite(
                    VersionedObjectKind.Composition,
                    objectUid,
                    VersionOperation.Create,
                    uid,
                    null,
                    new AuditDetails(),
                    OpenEhrTerms.Complete,
                    Time,
                    new Composition()))
            .ParamName.ShouldBe("uid");
    }

    [Fact]
    public void GivenBranchVersionUid_WhenConstructed_ThenThrows()
    {
        ObjectVersionId branch = ObjectVersionId.Parse($"{ObjectUid:D}::sys::1.1.1");

        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, branch, null, new Composition()))
            .ParamName.ShouldBe("uid");
    }

    [Fact]
    public void GivenBranchExpectedPrecedingVersionUid_WhenConstructed_ThenThrows()
    {
        ObjectVersionId branch = ObjectVersionId.Parse($"{ObjectUid:D}::sys::1.1.1");

        Should.Throw<ArgumentException>(() => Create(VersionOperation.Update, Version(2), branch, new Composition()))
            .ParamName.ShouldBe("expectedPrecedingVersionUid");
    }

    [Fact]
    public void GivenCallersUidsMutatedAfterConstruction_WhenTheWriteIsRead_ThenItKeepsTheValidatedUids()
    {
        ObjectVersionId uid = Version(2);
        ObjectVersionId preceding = Version(1);
        VersionWrite write = Create(VersionOperation.Update, uid, preceding, new Composition());

        uid.Value = $"{Guid.NewGuid():D}::sys::7";
        preceding.Value = "not a version id";

        write.Uid.Value.ShouldBe($"{ObjectUid:D}::sys::2");
        write.ExpectedPrecedingVersionUid!.Value.ShouldBe($"{ObjectUid:D}::sys::1");
    }

    [Fact]
    public void GivenUidsReadFromTheWrite_WhenTheReaderMutatesThem_ThenTheWriteKeepsTheValidatedUids()
    {
        VersionWrite write = Create(VersionOperation.Update, Version(2), Version(1), new Composition());

        write.Uid.Value = $"{Guid.NewGuid():D}::sys::7";
        write.ExpectedPrecedingVersionUid!.Value = "not a version id";

        write.Uid.Value.ShouldBe($"{ObjectUid:D}::sys::2");
        write.ExpectedPrecedingVersionUid!.Value.ShouldBe($"{ObjectUid:D}::sys::1");
    }

    [Fact]
    public void GivenMalformedVersionUid_WhenConstructed_ThenThrowsArgumentException()
    {
        var malformed = new ObjectVersionId { Value = "nonsense" };

        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, malformed, null, new Composition()))
            .ParamName.ShouldBe("uid");
    }

    [Fact]
    public void GivenMalformedVersionUid_WhenConstructed_ThenTheMessageDoesNotEchoTheUid()
    {
        var malformed = new ObjectVersionId { Value = "secret-malformed-uid" };

        ArgumentException exception = Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, malformed, null, new Composition()));

        exception.ParamName.ShouldBe("uid");
        exception.Message.ShouldNotContain("secret-malformed-uid");
    }

    [Fact]
    public void GivenBranchVersionUid_WhenConstructed_ThenTheMessageDoesNotEchoTheUid()
    {
        ObjectVersionId branch = ObjectVersionId.Parse($"{ObjectUid:D}::sys-secret::1.1.1");

        ArgumentException exception = Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, branch, null, new Composition()));

        exception.ParamName.ShouldBe("uid");
        exception.Message.ShouldNotContain("sys-secret");
        exception.Message.ShouldNotContain(ObjectUid.ToString("D"));
    }

    [Fact]
    public void GivenUpdateWithoutExpectedPreceding_WhenConstructed_ThenTheParameterNameIsThePublicOne()
    {
        Should.Throw<ArgumentException>(() => Create(VersionOperation.Update, Version(2), null, new Composition()))
            .ParamName.ShouldBe("expectedPrecedingVersionUid");
    }

    [Fact]
    public void GivenDeleteOfAnEhrStatus_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
                () => Create(
                    VersionOperation.Delete, Version(2), Version(1), null, OpenEhrTerms.LifecycleDeleted, kind: VersionedObjectKind.EhrStatus))
            .ParamName.ShouldBe("operation");
    }

    [Fact]
    public void GivenAFolderCreateAndUpdate_WhenConstructed_ThenTheyKeepTheFolder()
    {
        var folder = new Folder();

        VersionWrite created = Create(VersionOperation.Create, Version(1), null, folder, kind: VersionedObjectKind.Folder);
        VersionWrite updated = Create(VersionOperation.Update, Version(2), Version(1), folder, kind: VersionedObjectKind.Folder);

        created.Kind.ShouldBe(VersionedObjectKind.Folder);
        created.Data.ShouldBeSameAs(folder);
        updated.Data.ShouldBeSameAs(folder);
    }

    [Fact]
    public void GivenAFolderDelete_WhenConstructed_ThenItIsAllowedAndHasNoData()
    {
        VersionWrite deleted = Create(
            VersionOperation.Delete, Version(2), Version(1), null, OpenEhrTerms.LifecycleDeleted, kind: VersionedObjectKind.Folder);

        deleted.Operation.ShouldBe(VersionOperation.Delete);
        deleted.Data.ShouldBeNull();
    }

    [Fact]
    public void GivenFolderDataUnderAnotherKindOrOtherDataUnderTheFolderKind_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
                () => Create(VersionOperation.Create, Version(1), null, new Folder(), kind: VersionedObjectKind.Composition))
            .ParamName.ShouldBe("data");
        Should.Throw<ArgumentException>(
                () => Create(VersionOperation.Create, Version(1), null, new Composition(), kind: VersionedObjectKind.Folder))
            .ParamName.ShouldBe("data");
    }

    private static ObjectVersionId Version(int trunk) => ObjectVersionId.Create(ObjectUid.ToString("D"), "sys", trunk);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void GivenOperationNotDefinedInTheEnum_WhenConstructed_ThenThrowsArgumentException(int operation)
    {
        Should.Throw<ArgumentException>(
            () => Create((VersionOperation)operation, Version(2), Version(1), new Composition()));
    }

    private static EhrStatus Status(string? @namespace, string? id) =>
        new()
        {
            Subject = new PartySelf
            {
                ExternalRef = new PartyRef { Namespace = @namespace, Type = "PERSON", Id = new GenericId { Value = id, Scheme = "test" } },
            },
        };

    private static VersionWrite Create(
        VersionOperation operation,
        ObjectVersionId uid,
        ObjectVersionId? expectedPreceding,
        Locatable? data,
        string lifecycleState = OpenEhrTerms.Complete,
        VersionedObjectKind? kind = null)
    {
        VersionedObjectKind effectiveKind =
            kind ?? (data is EhrStatus ? VersionedObjectKind.EhrStatus : VersionedObjectKind.Composition);
        return new VersionWrite(
            effectiveKind, ObjectUid, operation, uid, expectedPreceding, new AuditDetails(), lifecycleState, Time, data);
    }
}
