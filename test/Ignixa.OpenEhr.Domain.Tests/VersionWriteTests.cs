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

    [Fact]
    public void GivenSubjectOnACompositionWrite_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(
            () => Create(VersionOperation.Create, Version(1), null, new Composition(), subject: new SubjectKey("ns", "1")));
    }

    [Fact]
    public void GivenVersionUidOfAnotherObject_WhenConstructed_ThenThrows()
    {
        ObjectVersionId other = ObjectVersionId.Create(Guid.NewGuid().ToString("D"), "sys", 1);

        Should.Throw<ArgumentException>(() => Create(VersionOperation.Create, other, null, new Composition()));
    }

    private static ObjectVersionId Version(int trunk) => ObjectVersionId.Create(ObjectUid.ToString("D"), "sys", trunk);

    private static VersionWrite Create(
        VersionOperation operation,
        ObjectVersionId uid,
        ObjectVersionId? expectedPreceding,
        Locatable? data,
        string lifecycleState = OpenEhrTerms.Complete,
        SubjectKey? subject = null,
        VersionedObjectKind? kind = null)
    {
        VersionedObjectKind effectiveKind =
            kind ?? (data is EhrStatus ? VersionedObjectKind.EhrStatus : VersionedObjectKind.Composition);
        return new VersionWrite(
            effectiveKind, ObjectUid, operation, uid, expectedPreceding, new AuditDetails(), lifecycleState, Time, data, subject);
    }
}
