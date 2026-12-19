// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Tags;

/// <summary>
/// How the target requests read <c>uid_based_id</c>: as the composition GET does, so the same values are valid, invalid
/// or a uid that cannot exist, and the refusals follow the order EHR, then target, then key.
/// </summary>
public sealed class ItemTagUidBasedIdTests : ItemTagTestBase
{
    private const VersionedObjectKind Composition = VersionedObjectKind.Composition;
    private const VersionedObjectKind Status = VersionedObjectKind.EhrStatus;
    private const string NoComposition = "The EHR has no composition with this uid.";
    private const string NoStatus = "The EHR has no EHR_STATUS with this uid.";

    [Fact]
    public async Task GivenAnUpperCaseObjectUid_WhenTagsAreSetAndGot_ThenTheyAreThoseOfTheSameVersionedObject()
    {
        Fixture f = await CreateFixtureAsync();

        (await SetAsync(f.EhrId, Composition, f.Composition.ToUpperInvariant(), In("k"))).Value.ShouldBe([f.CompositionView("k")]);

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("k")]);
    }

    [Fact]
    public async Task GivenAVersionUidWithAnUpperCaseObjectId_WhenTagsAreSetAndGot_ThenTheyAreThoseOfThatVersionNamedCanonically()
    {
        Fixture f = await CreateFixtureAsync();
        string upper = ApplicationHarness.WithUpperCaseObjectId(ObjectVersionId.Parse(f.CompositionVersionOne)).Value!;

        (await SetAsync(f.EhrId, Composition, upper, In("k"))).Value.ShouldBe([f.CompositionVersionView("k")]);

        (await GetAsync(f.EhrId, Composition, f.CompositionVersionOne)).Value.ShouldBe([f.CompositionVersionView("k")]);
    }

    [Theory]
    [InlineData("not-a-uid")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a::b")]
    [InlineData("1.2.840.10008")]
    public async Task GivenAValueThatIsNeitherAVersionUidNorAVersionedObjectUid_WhenUsed_ThenInvalidEvenForAnUnknownEhr(string uidBasedId)
    {
        var unknownEhr = Guid.NewGuid();
        const string Expected = "uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";

        ShouldBeInvalid((await GetAsync(unknownEhr, Composition, uidBasedId)).Problem, Expected);
        ShouldBeInvalid((await SetAsync(unknownEhr, Status, uidBasedId, In("k"))).Problem, Expected);
        ShouldBeInvalid((await DeleteAsync(unknownEhr, Composition, uidBasedId, "k")).Problem, Expected);
    }

    [Theory]
    [InlineData("a::b::c")]
    [InlineData("11111111-2222-4333-8444-555555555555::sys::0")]
    [InlineData("11111111-2222-4333-8444-555555555555::::1")]
    [InlineData("11111111-2222-4333-8444-555555555555::sys::1::x")]
    public async Task GivenAMalformedVersionUid_WhenUsed_ThenInvalidEvenForAnUnknownEhr(string uidBasedId)
    {
        var unknownEhr = Guid.NewGuid();
        const string Expected = "uid_based_id is not a valid version uid (uuid::system_id::version).";

        ShouldBeInvalid((await GetAsync(unknownEhr, Composition, uidBasedId)).Problem, Expected);
        ShouldBeInvalid((await SetAsync(unknownEhr, Composition, uidBasedId, In("k"))).Problem, Expected);
        ShouldBeInvalid((await DeleteAsync(unknownEhr, Status, uidBasedId, "k")).Problem, Expected);
    }

    [Fact]
    public async Task GivenAUidThatCannotNameAStoredTarget_WhenUsed_ThenItIsNotFoundAfterTheEhrCheck()
    {
        Fixture f = await CreateFixtureAsync();
        var known = Guid.Parse(f.Composition);
        string[] cannotExist =
        [
            $"{f.Composition}::ext",
            $"{f.Composition:N}::ext",
            $"{known:N}::sys::1",
            $"{f.Composition}::{ApplicationHarness.SystemIdA}::1.1.1",
            "1.2.840.10008::sys::1",
            $"{Guid.NewGuid()}",
            $"{Guid.NewGuid()}::{ApplicationHarness.SystemIdA}::1",
            $"{f.Composition}::{ApplicationHarness.SystemIdA}::9",
            $"{f.Composition}::{ApplicationHarness.SystemIdA.ToUpperInvariant()}::1",
        ];

        foreach (string uid in cannotExist)
        {
            var notFound = new OpenEhrProblem.NotFound(NoComposition);
            (await GetAsync(f.EhrId, Composition, uid)).Problem.ShouldBe(notFound, uid);
            (await SetAsync(f.EhrId, Composition, uid, In("k"))).Problem.ShouldBe(notFound, uid);
            (await DeleteAsync(f.EhrId, Composition, uid, "k")).Problem.ShouldBe(notFound, uid);

            var unknownEhr = Guid.NewGuid();
            (await GetAsync(unknownEhr, Composition, uid)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr), uid);
            (await SetAsync(unknownEhr, Composition, uid, In("k"))).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr), uid);
            (await DeleteAsync(unknownEhr, Composition, uid, "k")).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr), uid);
        }

        (await ListEhrAsync(f.EhrId)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAUidOfTheOtherKind_WhenUsed_ThenNotFoundNamingTheRequestedKind()
    {
        Fixture f = await CreateFixtureAsync();

        (await GetAsync(f.EhrId, Status, f.Composition)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoStatus));
        (await GetAsync(f.EhrId, Status, f.CompositionVersionOne)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoStatus));
        (await SetAsync(f.EhrId, Status, f.Composition, In("k"))).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoStatus));
        (await DeleteAsync(f.EhrId, Status, f.Composition, "k")).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoStatus));
        (await GetAsync(f.EhrId, Composition, f.Status)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await GetAsync(f.EhrId, Composition, f.StatusVersionOne)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await SetAsync(f.EhrId, Composition, f.Status, In("k"))).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await DeleteAsync(f.EhrId, Composition, f.StatusVersionOne, "k")).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
    }

    [Fact]
    public async Task GivenACompositionOfAnotherEhr_WhenUsed_ThenNotFound()
    {
        Fixture f = await CreateFixtureAsync();
        Fixture other = await CreateFixtureAsync();

        (await GetAsync(f.EhrId, Composition, other.Composition)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await GetAsync(f.EhrId, Composition, other.CompositionVersionOne)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await SetAsync(f.EhrId, Composition, other.Composition, In("k"))).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await GetAsync(other.EhrId, Composition, other.Composition)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUnknownEhrAndAnUnknownTarget_WhenUsed_ThenTheEhrIsReportedFirst()
    {
        var unknownEhr = Guid.NewGuid();
        string unknownUid = Guid.NewGuid().ToString("D");

        (await GetAsync(unknownEhr, Composition, unknownUid)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
        (await SetAsync(unknownEhr, Composition, unknownUid, In("k"))).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
        (await DeleteAsync(unknownEhr, Composition, unknownUid, "k")).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
        (await ListEhrAsync(unknownEhr)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
    }

    [Fact]
    public async Task GivenAnUnknownTargetAndAnUnknownKey_WhenDeleted_ThenTheTargetIsReportedFirst()
    {
        Fixture f = await CreateFixtureAsync();

        (await DeleteAsync(f.EhrId, Composition, Guid.NewGuid().ToString("D"), "absent")).Problem
            .ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
    }

    [Fact]
    public async Task GivenAnInvalidUidAndAnInvalidBody_WhenSet_ThenOnlyTheUidIsReported()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await SetAsync(f.EhrId, Composition, "not-a-uid", In(null));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.Count.ShouldBe(1);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors[0].ShouldStartWith("uid_based_id");
    }

    [Fact]
    public async Task GivenAnInvalidBodyAndAnUnknownEhrOrTarget_WhenSet_ThenTheBodyIsReported()
    {
        Fixture f = await CreateFixtureAsync();
        const string Expected = "tags[0]: The key is required and must not be empty.";

        ShouldBeInvalid((await SetAsync(Guid.NewGuid(), Composition, f.Composition, In(string.Empty))).Problem, Expected);
        ShouldBeInvalid((await SetAsync(f.EhrId, Composition, Guid.NewGuid().ToString("D"), In(string.Empty))).Problem, Expected);
        ShouldBeInvalid((await SetAsync(f.EhrId, Composition, $"{f.Composition}::ext", In(string.Empty))).Problem, Expected);
    }
}
