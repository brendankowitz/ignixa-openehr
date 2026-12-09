// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class VersionRecordTests
{
    [Fact]
    public void GivenDeletedLifecycleState_WhenIsDeleted_ThenTrue()
    {
        CreateRecord(OpenEhrTerms.LifecycleDeleted).IsDeleted.ShouldBeTrue();
    }

    [Theory]
    [InlineData("532")]
    [InlineData("553")]
    public void GivenNonDeletedLifecycleState_WhenIsDeleted_ThenFalse(string lifecycleState)
    {
        CreateRecord(lifecycleState).IsDeleted.ShouldBeFalse();
    }

    private static VersionRecord CreateRecord(string lifecycleState)
    {
        var objectUid = Guid.Parse("11111111-1111-1111-1111-111111111111");
        return new VersionRecord(
            ObjectVersionId.Create(objectUid.ToString("D"), "sys", 1),
            objectUid,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            VersionedObjectKind.Composition,
            1,
            null,
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            new AuditDetails(),
            lifecycleState,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            null);
    }
}
