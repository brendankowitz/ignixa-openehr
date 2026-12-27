// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// The VERSIONED_COMPOSITION persistence invariant on the simplified-format writes: a FLAT or STRUCTURED update, and a
/// simplified-format contribution's update, whose composition's category is of the other persistence than the version it
/// follows is <see cref="OpenEhrProblem.Unprocessable"/>, nothing committed. The template permits both categories, so only
/// the invariant refuses.
/// </summary>
public sealed class FormattedCompositionInvariantTests
{
    private const string PersistenceChanged =
        "The composition's category differs in persistence from that of its latest version with content: an update keeps a composition persistent, or keeps it not persistent.";

    private static readonly string AnyCategory =
        OptText.ReplaceFirst(OptXml, "<code_list>433</code_list>", "<code_list>433</code_list><code_list>431</code_list>");

    private readonly FormattedCompositionFixture _fixture = new();

    [Fact]
    public async Task GivenAnEventComposition_WhenUpdatedWithAPersistentFlatBody_ThenUnprocessableAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync(Persistent(false));
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, FlatBody(Persistent(true)));

        ShouldBeUnprocessable(result, PersistenceChanged);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenAPersistentComposition_WhenUpdatedWithAnEventStructuredBody_ThenUnprocessableAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync(Persistent(true));

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, StructuredBody("Event again"));

        ShouldBeUnprocessable(result, PersistenceChanged);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenAPersistentComposition_WhenUpdatedWithAPersistentFlatBody_ThenTheUpdateIsCommitted()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync(Persistent(true));

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, FlatBody(Persistent(true, "Still persistent")));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Version.Uid.TrunkVersion.ShouldBe(2);
    }

    [Fact]
    public async Task GivenASimplifiedContributionWhoseSecondVersionChangesThePersistence_WhenCommitted_ThenUnprocessableLabelledAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync(Persistent(true));
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await ContributionHandler().HandleAsync(
            new CommitSdtContributionCommand(
                Tenant,
                ehr.EhrId,
                SdtTemplateId,
                SdtShape.Flat,
                [
                    new SdtContributionVersion(FlatBody(Persistent(false, "Valid sibling")), null, ApplicationHarness.ChangeType("249")),
                    new SdtContributionVersion(FlatBody(Persistent(false, "Event again")), first.Uid, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        ShouldBeUnprocessable(result, $"versions[1]: {PersistenceChanged}");
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    private static void ShouldBeUnprocessable<T>(OpenEhrResult<T> result, params string[] errors)
        where T : notnull
    {
        result.IsSuccess.ShouldBeFalse("the update was committed");
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(errors);
    }

    private static Dictionary<string, string> Persistent(bool persistent, string name = "Test composition")
    {
        Dictionary<string, string> fields = FlatFields(name);
        fields[$"{SdtTemplateId}/category|code"] = persistent ? "431" : "433";
        fields[$"{SdtTemplateId}/category|value"] = persistent ? "persistent" : "event";
        return fields;
    }

    private async Task<(EhrView Ehr, VersionView First)> CreateFirstAsync(Dictionary<string, string> fields)
    {
        EhrView ehr = await _fixture.ProvisionAsync(AnyCategory);
        OpenEhrResult<FormattedCompositionView> created = await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(fields), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None);
        created.IsSuccess.ShouldBeTrue(created.IsSuccess ? null : created.Problem.ToString());
        return (ehr, created.Value.Version);
    }

    private Task<OpenEhrResult<FormattedCompositionView>> UpdateAsync(EhrView ehr, VersionView preceding, SdtBody body) =>
        _fixture.UpdateHandler().HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(preceding.Uid.ObjectIdPart), preceding.Uid, body, AuditInput.Empty, new CompositionOutput.Flat()),
            CancellationToken.None);

    private CommitSdtContributionHandler ContributionHandler() =>
        new(
            _fixture.App.Store,
            _fixture.App.Store,
            _fixture.App.Store,
            _fixture.App.UnitOfWork,
            _fixture.App.SystemIds,
            _fixture.App.Options,
            _fixture.App.Time,
            _fixture.App.Templates,
            _fixture.App.CodeMemberships,
            new FlatFormat(),
            new StructuredFormat(),
            _fixture.SdtOptions);

    private async Task ShouldBeLatestAsync(EhrView ehr, ObjectVersionId expected)
    {
        VersionRecord latest = (await _fixture.App.Store.GetLatestVersionAsync(Tenant, ehr.EhrId, Guid.Parse(expected.ObjectIdPart), CancellationToken.None))
            .ShouldNotBeNull();
        latest.Uid.Value.ShouldBe(expected.Value);
    }
}
