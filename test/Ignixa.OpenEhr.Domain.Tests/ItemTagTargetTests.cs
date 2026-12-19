// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ItemTagTargetTests
{
    private static readonly Guid Uid = Guid.Parse("0c1d8f2a-3b4c-4d5e-8f60-71829304a5b6");

    [Fact]
    public void GivenNoVersionUid_WhenConstructed_ThenItNamesTheVersionedObject()
    {
        var target = new ItemTagTarget(VersionedObjectKind.Composition, Uid);

        target.Kind.ShouldBe(VersionedObjectKind.Composition);
        target.VersionedObjectUid.ShouldBe(Uid);
        target.VersionUid.ShouldBeNull();
        target.TrunkVersion.ShouldBeNull();
    }

    [Fact]
    public void GivenAVersionUidOfTheObject_WhenConstructed_ThenItNamesThatVersion()
    {
        var target = new ItemTagTarget(VersionedObjectKind.EhrStatus, Uid, $"{Uid:D}::sys.example::7");

        target.Kind.ShouldBe(VersionedObjectKind.EhrStatus);
        target.VersionUid.ShouldBe("0c1d8f2a-3b4c-4d5e-8f60-71829304a5b6::sys.example::7");
        target.TrunkVersion.ShouldBe(7);
    }

    [Theory]
    [InlineData("not a version uid")]
    [InlineData("")]
    [InlineData("0c1d8f2a-3b4c-4d5e-8f60-71829304a5b6")]
    [InlineData("0c1d8f2a-3b4c-4d5e-8f60-71829304a5b6::sys::1.1.1")]
    [InlineData("0C1D8F2A-3B4C-4D5E-8F60-71829304A5B6::sys::1")]
    [InlineData("0c1d8f2a3b4c4d5e8f6071829304a5b6::sys::1")]
    [InlineData("11111111-2222-4333-8444-555555555555::sys::1")]
    public void GivenAVersionUidThatIsNotATrunkVersionOfTheObjectInLowerCaseDForm_WhenConstructed_ThenItThrowsArgumentException(string versionUid)
    {
        Should.Throw<ArgumentException>(() => new ItemTagTarget(VersionedObjectKind.Composition, Uid, versionUid))
            .ParamName.ShouldBe("versionUid");
    }

    [Fact]
    public void GivenAnUndefinedKind_WhenConstructed_ThenItThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => new ItemTagTarget((VersionedObjectKind)99, Uid))
            .ParamName.ShouldBe("kind");
    }

    [Fact]
    public void GivenTheFolderKind_WhenConstructed_ThenItThrowsArgumentExceptionSinceOnlyCompositionsAndEhrStatusesAreTagged()
    {
        Should.Throw<ArgumentException>(() => new ItemTagTarget(VersionedObjectKind.Folder, Uid))
            .ParamName.ShouldBe("kind");
    }

    [Fact]
    public void GivenTwoTargetsWithTheSameValues_WhenCompared_ThenTheyAreEqualAndShareAHashCode()
    {
        var one = new ItemTagTarget(VersionedObjectKind.Composition, Uid, $"{Uid:D}::sys::2");
        var two = new ItemTagTarget(VersionedObjectKind.Composition, Uid, $"{Uid:D}::sys::2");

        two.ShouldBe(one);
        two.GetHashCode().ShouldBe(one.GetHashCode());
        new ItemTagTarget(VersionedObjectKind.Composition, Uid).ShouldNotBe(one);
        new ItemTagTarget(VersionedObjectKind.EhrStatus, Uid, $"{Uid:D}::sys::2").ShouldNotBe(one);
    }
}
