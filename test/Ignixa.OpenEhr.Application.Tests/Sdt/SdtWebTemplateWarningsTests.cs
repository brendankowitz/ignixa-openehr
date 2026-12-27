// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// The pinned web template's generator warnings reach every simplified-format composition answer: the writes and the
/// contribution count them once per command, with the reads' warnings, in the shared order; the FLAT and STRUCTURED read
/// counts those of the web template it writes with; a deleted version and a canonical read use no web template and report
/// none. A retry reports the successful attempt's web template, never the sum of the attempts'.
/// </summary>
public sealed class SdtWebTemplateWarningsTests
{
    private const string Creation = "249";
    private const string Deletion = "523";

    private static readonly SdtWarningCount DuplicateTermBinding = new("duplicate-term-binding", 1);
    private static readonly SdtWarningCount UnrecognisedCodeReference = new("unrecognised-code-reference", 1);
    private static readonly SdtWarningCount DefaultedTime = new("defaulted-time", 1);

    // The test template with one duplicate-term-binding and one unrecognised-code-reference warning.
    private static readonly string Warned = WebTemplateWarningOpt.Template(SdtTemplateId);

    private readonly FormattedCompositionFixture _fixture = new();

    private ApplicationHarness App => _fixture.App;

    [Fact]
    public async Task GivenATemplateWhoseWebTemplateWarns_WhenItsWebTemplateIsRequested_ThenBothWarningsAreCounted()
    {
        await _fixture.ProvisionAsync(Warned);

        WebTemplateDocument document = (await new GetWebTemplateHandler(App.Templates, App.SdtOptions).HandleAsync(
            new GetWebTemplateQuery(Tenant, SdtTemplateId), CancellationToken.None)).Value;

        document.Warnings.ShouldBe([DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenATemplateWhoseWebTemplateWarns_WhenCreating_ThenTheWebTemplatesWarningsFollowTheReadsInTheSharedOrder(bool minimal)
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        Dictionary<string, string> fields = minimal ? MinimalFlatFields() : FlatFields();

        FormattedCompositionView view = (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(fields), AuditInput.Empty, new CompositionOutput.Flat()),
            CancellationToken.None)).Value;

        view.Warnings.ShouldBe(minimal
            ? [DefaultedTime, DuplicateTermBinding, UnrecognisedCodeReference]
            : [DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Fact]
    public async Task GivenATemplateWhoseWebTemplateWarns_WhenUpdating_ThenTheWebTemplatesWarningsAreReported()
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView first = await CreateAsync(ehr, "First");

        FormattedCompositionView view = (await _fixture.UpdateHandler().HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, StructuredBody("Second"), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value;

        view.Version.Uid.TrunkVersion.ShouldBe(2);
        view.Warnings.ShouldBe([DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Fact]
    public async Task GivenATemplateReplacedBeforeTheCommit_WhenCreating_ThenTheSuccessfulAttemptsWebTemplateIsCountedOnce()
    {
        // The first attempt's revision warns of the binding alone; the retry's warns of both.
        EhrView ehr = await _fixture.ProvisionAsync(WebTemplateWarningOpt.Template(SdtTemplateId, unrecognisedCodeReference: false));
        var recorded = new RecordingUnitOfWork(App.Store);

        FormattedCompositionView view = (await _fixture.CreateHandler(ReplacingOnce(recorded, Warned)).HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(MinimalFlatFields()), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value;

        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        view.Warnings.ShouldBe([DefaultedTime, DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Fact]
    public async Task GivenSeveralPayloadsOfATemplateWhoseWebTemplateWarns_WhenCommitted_ThenItsWarningsAreCountedOnceAndTheReadsSummed()
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView existing = await CreateAsync(ehr, "Existing");

        SdtContributionView view = (await ContributionHandler().HandleAsync(
            Contribution(
                ehr,
                Create(FlatBody(MinimalFlatFields("One"))),
                Create(FlatBody(FlatFields("Two"))),
                new SdtContributionVersion(null, existing.Uid, ApplicationHarness.ChangeType(Deletion)),
                Create(FlatBody(MinimalFlatFields("Three")))),
            CancellationToken.None)).Value;

        view.Contribution.Versions.Count.ShouldBe(4);
        view.Warnings.ShouldBe([new SdtWarningCount("defaulted-time", 2), DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Fact]
    public async Task GivenOnlyDeletions_WhenCommitted_ThenNoWebTemplateIsUsedAndNoWarningsAreReported()
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView existing = await CreateAsync(ehr, "Existing");

        SdtContributionView view = (await ContributionHandler().HandleAsync(
            Contribution(ehr, new SdtContributionVersion(null, existing.Uid, ApplicationHarness.ChangeType(Deletion))), CancellationToken.None)).Value;

        view.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateReplacedBeforeTheCommit_WhenAContributionIsCommitted_ThenTheSuccessfulAttemptsWebTemplateIsCountedOnce()
    {
        EhrView ehr = await _fixture.ProvisionAsync(WebTemplateWarningOpt.Template(SdtTemplateId, unrecognisedCodeReference: false));
        var recorded = new RecordingUnitOfWork(App.Store);

        SdtContributionView view = (await ContributionHandler(ReplacingOnce(recorded, Warned)).HandleAsync(
            Contribution(ehr, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two")))), CancellationToken.None)).Value;

        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        view.Warnings.ShouldBe([DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenACompositionOfATemplateWhoseWebTemplateWarns_WhenGotInASimplifiedFormat_ThenTheWebTemplatesWarningsAreReported(bool structured)
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView created = await CreateAsync(ehr, "Read");
        CompositionOutput output = structured ? new CompositionOutput.Structured() : new CompositionOutput.Flat();

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ObjectIdPart, output)).Value;

        view.Document.ShouldNotBeNull().MediaType.ShouldBe(output.MediaType);
        view.Warnings.ShouldBe([DuplicateTermBinding, UnrecognisedCodeReference]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenACompositionOfATemplateWhoseWebTemplateWarns_WhenGotCanonically_ThenNoWebTemplateIsUsedAndNoWarningsAreReported(bool xml)
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView created = await CreateAsync(ehr, "Read");
        CompositionOutput output = xml ? new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V1) : new CompositionOutput.CanonicalJson();

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ObjectIdPart, output)).Value;

        view.Document.ShouldNotBeNull().MediaType.ShouldBe(output.MediaType);
        view.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenADeletedVersionOfATemplateWhoseWebTemplateWarns_WhenGotAsFlat_ThenNoDocumentAndNoWarningsAreReported()
    {
        EhrView ehr = await _fixture.ProvisionAsync(Warned);
        VersionView created = await CreateAsync(ehr, "Deleted");
        await App.DeleteCompositionAsync(Tenant, ehr.EhrId, created.Uid);

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ObjectIdPart, new CompositionOutput.Flat())).Value;

        view.Version.IsDeleted.ShouldBeTrue();
        view.Document.ShouldBeNull();
        view.Warnings.ShouldBeEmpty();
    }

    private static SdtContributionVersion Create(SdtBody body) => new(body, null, ApplicationHarness.ChangeType(Creation));

    private static CommitSdtContributionCommand Contribution(EhrView ehr, params SdtContributionVersion[] versions) =>
        new(Tenant, ehr.EhrId, SdtTemplateId, SdtShape.Flat, versions, AuditInput.Empty);

    private Task<OpenEhrResult<SdtCompositionView>> GetAsync(EhrView ehr, string uidBasedId, CompositionOutput output) =>
        new GetSdtCompositionHandler(App.GetComposition, App.Templates, new FlatFormat(), new StructuredFormat(), _fixture.SdtOptions, App.Time)
            .HandleAsync(new GetSdtCompositionQuery(Tenant, ehr.EhrId, uidBasedId, null, output), CancellationToken.None);

    private CommitSdtContributionHandler ContributionHandler(IOpenEhrUnitOfWork? unitOfWork = null) =>
        new(
            App.Store,
            App.Store,
            App.Store,
            unitOfWork ?? App.UnitOfWork,
            App.SystemIds,
            App.Options,
            App.Time,
            App.Templates,
            App.CodeMemberships,
            new FlatFormat(),
            new StructuredFormat(),
            _fixture.SdtOptions);

    // Replaces the stored text once, before the first commit, without the catalog knowing, as a replacement on another
    // host would: the store refuses that commit and the command retries under the new revision.
    private InterleavingUnitOfWork ReplacingOnce(IOpenEhrUnitOfWork inner, string optXml)
    {
        bool done = false;
        return new InterleavingUnitOfWork(inner, async () =>
        {
            if (!done)
            {
                done = true;
                var record = new TemplateRecord(
                    SdtTemplateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));
                (await App.Store.ReplaceAsync(Tenant, record, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
            }
        });
    }

    private async Task<VersionView> CreateAsync(EhrView ehr, string name) =>
        (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields(name)), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;
}
