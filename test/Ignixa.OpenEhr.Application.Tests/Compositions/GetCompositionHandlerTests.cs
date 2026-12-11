// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

public sealed class GetCompositionHandlerTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenTwoVersions_WhenGettingByVersionedObjectId_ThenLatestIsReturned()
    {
        (EhrView ehr, VersionView first, VersionView second) = await CreateTwoVersionsAsync();

        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(second.Uid.Value);
        (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart.ToUpperInvariant())).Value.Uid.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenGettingByVersionUid_ThenThatVersionIsReturned()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();

        VersionView version = (await GetAsync(ehr.EhrId, first.Uid.ToString())).Value;

        version.Uid.Value.ShouldBe(first.Uid.Value);
        version.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Test composition");
    }

    [Fact]
    public async Task GivenTwoVersions_WhenGettingAtTimes_ThenTheVersionCurrentAtEachTimeIsReturned()
    {
        (EhrView ehr, VersionView first, VersionView second) = await CreateTwoVersionsAsync();
        string objectId = first.Uid.ObjectIdPart;

        (await GetAsync(ehr.EhrId, objectId, first.TimeCommitted)).Value.Uid.Value.ShouldBe(first.Uid.Value);
        (await GetAsync(ehr.EhrId, objectId, second.TimeCommitted.AddTicks(-1))).Value.Uid.Value.ShouldBe(first.Uid.Value);
        (await GetAsync(ehr.EhrId, objectId, second.TimeCommitted)).Value.Uid.Value.ShouldBe(second.Uid.Value);
        (await GetAsync(ehr.EhrId, objectId, second.TimeCommitted.AddDays(1))).Value.Uid.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenTimeBeforeCreation_WhenGettingAtTime_ThenNotFound()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart, first.TimeCommitted.AddMilliseconds(-1));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenVersionUidAndTime_WhenGetting_ThenInvalid()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, first.Uid.ToString(), first.TimeCommitted);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Theory]
    [InlineData("not-a-uid")]
    [InlineData("")]
    [InlineData("1.2.840.10008")]
    public async Task GivenUnparseableOrNonGuidId_WhenGetting_ThenInvalid(string uidBasedId)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Theory]
    [InlineData("{0}::ignixa-openehr::bogus")]
    [InlineData("{0}::ignixa-openehr::")]
    [InlineData("{0}::::1")]
    [InlineData("{0}::ignixa-openehr::1::extra")]
    public async Task GivenTwoSeparatorsThatDoNotFormAVersionUid_WhenGetting_ThenInvalidRatherThanTheLatestVersion(string format)
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string uidBasedId = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, first.Uid.ObjectIdPart);

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    public static TheoryData<string> RefusedUuidSpellings() => new() { "nLower", "nUpper", "braced", "parenthesised", "x", "leadingSpace", "trailingSpace" };

    public static TheoryData<string> AcceptedUuidSpellings() => new() { "dLower", "dUpper" };

    [Theory]
    [MemberData(nameof(RefusedUuidSpellings))]
    public async Task GivenAUuidInAnySpellingButTheHyphenatedOne_WhenGettingByBareUid_ThenInvalid(string spelling)
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string uidBasedId = Spell(Guid.Parse(first.Uid.ObjectIdPart), spelling);

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.IsSuccess.ShouldBeFalse();
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    [Theory]
    [MemberData(nameof(AcceptedUuidSpellings))]
    public async Task GivenAUuidInTheHyphenatedFormInEitherCase_WhenGettingByBareUid_ThenTheCompositionIsReturned(string spelling)
    {
        (EhrView ehr, VersionView first, VersionView second) = await CreateTwoVersionsAsync();
        string uidBasedId = Spell(Guid.Parse(first.Uid.ObjectIdPart), spelling);

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.Value.Uid.Value.ShouldBe(second.Uid.Value);
    }

    public static TheoryData<string> HyphenlessUuidSpellings() => new() { "nLower", "nUpper" };

    [Theory]
    [MemberData(nameof(HyphenlessUuidSpellings))]
    public async Task GivenAVersionUidWhoseObjectIdIsNotHyphenated_WhenGetting_ThenNotFound(string spelling)
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string uidBasedId = $"{Spell(Guid.Parse(first.Uid.ObjectIdPart), spelling)}::ignixa-openehr::1";

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.IsSuccess.ShouldBeFalse();
        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [MemberData(nameof(AcceptedUuidSpellings))]
    public async Task GivenAVersionUidWhoseObjectIdIsHyphenatedInEitherCase_WhenGetting_ThenThatVersionIsReturned(string spelling)
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string uidBasedId = $"{Spell(Guid.Parse(first.Uid.ObjectIdPart), spelling)}::ignixa-openehr::1";

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, uidBasedId);

        result.Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenVersionedObjectIdWithAnExtension_WhenGetting_ThenNotFoundSinceOnlyABareUuidNamesAComposition()
    {
        (EhrView ehr, VersionView first, VersionView second) = await CreateTwoVersionsAsync();

        OpenEhrResult<VersionView> latest = await GetAsync(ehr.EhrId, $"{second.Uid.ObjectIdPart}::some-extension");
        OpenEhrResult<VersionView> systemIdAsExtension = await GetAsync(ehr.EhrId, $"{first.Uid.ObjectIdPart}::ignixa-openehr");
        OpenEhrResult<VersionView> atTime = await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, $"{first.Uid.ObjectIdPart}::some-extension", first.TimeCommitted),
            CancellationToken.None);

        latest.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        systemIdAsExtension.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        atTime.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    public static TheoryData<string> ExtendedUuidRootSpellings() => new() { "nLower", "nUpper", "dLower" };

    [Theory]
    [MemberData(nameof(ExtendedUuidRootSpellings))]
    public async Task GivenExtendedHierObjectIdWithUuidRoot_WhenGetting_ThenNotFound(string spelling)
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string root = Spell(Guid.Parse(first.Uid.ObjectIdPart), spelling);

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, $"{root}::some.ext");

        result.IsSuccess.ShouldBeFalse();
        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The EHR has no composition with this uid.");
    }

    [Fact]
    public async Task GivenExtendedHierObjectIdWithBracedUuidRoot_WhenGetting_ThenInvalid()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();
        string root = Spell(Guid.Parse(first.Uid.ObjectIdPart), "braced");

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, $"{root}::some.ext");

        result.IsSuccess.ShouldBeFalse();
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    [Fact]
    public async Task GivenVersionedObjectIdWithAnExtensionAndAnUnknownEhr_WhenGetting_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        (await GetAsync(ehrId, "a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f::some-extension")).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenGettingLatest_ThenSuccessIsDeletedWithoutData()
    {
        (EhrView ehr, VersionView first, VersionView second) = await CreateTwoVersionsAsync();
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, second.Uid);

        VersionView version = (await GetAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Value;

        version.IsDeleted.ShouldBeTrue();
        version.Data.ShouldBeNull();
        version.Uid.Value.ShouldBe(deleted.Uid.Value);
        (await GetAsync(ehr.EhrId, second.Uid.ToString())).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInVersionUid_WhenGetting_ThenThatVersionIsReturned()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, ApplicationHarness.WithUpperCaseObjectId(first.Uid).Value!);

        result.Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenUnknownIds_WhenGetting_ThenNotFound()
    {
        (EhrView ehr, VersionView first, _) = await CreateTwoVersionsAsync();

        (await GetAsync(ehr.EhrId, "a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehr.EhrId, $"{first.Uid.ObjectIdPart}::ignixa-openehr::9")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehr.EhrId, $"{first.Uid.ObjectIdPart}::other-system::1")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehr.EhrId, $"{first.Uid.ObjectIdPart}::IGNIXA-OPENEHR::1")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenTheEhrStatusId_WhenGettingItAsAComposition_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        (await GetAsync(ehr.EhrId, ehr.EhrStatus.Uid.ObjectIdPart)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehr.EhrId, ehr.EhrStatus.Uid.ToString())).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenCompositionOfEhrA_WhenGettingItThroughEhrB_ThenNotFound()
    {
        (EhrView ehrA, VersionView first, _) = await CreateTwoVersionsAsync();
        EhrView ehrB = await _app.CreateEhrAsync(Tenant);

        (await GetAsync(ehrB.EhrId, first.Uid.ObjectIdPart)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehrB.EhrId, first.Uid.ToString())).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(ehrA.EhrId, first.Uid.ToString())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenGetting_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        (await GetAsync(ehrId, "a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f")).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    private async Task<(EhrView Ehr, VersionView First, VersionView Second)> CreateTwoVersionsAsync()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Advance(TimeSpan.FromMinutes(1));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        _app.Time.Advance(TimeSpan.FromMinutes(1));
        VersionView second = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        _app.Time.Advance(TimeSpan.FromMinutes(1));
        return (ehr, first, second);
    }

    private static string Spell(Guid uuid, string spelling) => spelling switch
    {
        "braced" => uuid.ToString("B"),
        "parenthesised" => uuid.ToString("P"),
        "x" => uuid.ToString("X"),
        "leadingSpace" => " " + uuid.ToString("D"),
        "trailingSpace" => uuid.ToString("D") + " ",
        "dLower" => uuid.ToString("D"),
        "dUpper" => uuid.ToString("D").ToUpperInvariant(),
        "nLower" => uuid.ToString("N"),
        "nUpper" => uuid.ToString("N").ToUpperInvariant(),
        _ => throw new ArgumentOutOfRangeException(nameof(spelling), spelling, "Unknown UUID spelling."),
    };

    private Task<OpenEhrResult<VersionView>> GetAsync(Guid ehrId, string uidBasedId, DateTimeOffset? atTime = null) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, uidBasedId, atTime), CancellationToken.None);
}