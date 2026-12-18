// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>The administrative replace and delete template requests over the in-memory store.</summary>
public sealed class TemplateLifecycleHandlerTests
{
    private const string TemplateId = "ignixa_lifecycle.en.v1";
    private const string NotSupported = "This server's storage cannot replace or delete templates.";
    private const string NoSuchTemplate = "The tenant has no template with this template id.";
    private const string OtherTemplateId = "The template's template id is not the template id of the request.";
    private const string ReplaceInUse = "The template is used by stored compositions, so it cannot be replaced.";
    private const string DeleteInUse = "The template is used by stored compositions, so it cannot be deleted.";
    private const string NotKnown = "/archetype_details/template_id: The composition's template is not known.";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly TenantId Other = ApplicationHarness.TenantB;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Revised = Original + "\n<!-- revised -->";

    // A replacement the test composition breaks: its uid must be absent, and the commit assigns one.
    private static readonly string Breaking = OptText.TestTemplate(
        TemplateId,
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{OptText.Interval(0, 0)}</existence></attributes>");

    private readonly ApplicationHarness _app = new();
    private readonly ReplaceTemplateHandler _replace;
    private readonly DeleteTemplateHandler _delete;

    public TemplateLifecycleHandlerTests()
    {
        _replace = Replace(_app.Store, _app.UnitOfWork);
        _delete = Delete(_app.Store, _app.UnitOfWork);
    }

    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenReplaced_ThenTheNewMetadataIsAnsweredAndReadsReturnTheNewText()
    {
        await UploadAsync(Tenant, Original);
        _app.Time.Advance(TimeSpan.FromTicks((TimeSpan.TicksPerMinute * 3) + 4567));

        TemplateView view = (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Revised), CancellationToken.None)).Value;

        view.TemplateId.ShouldBe(TemplateId);
        view.CreatedTimestamp.ShouldBe(new DateTimeOffset(2026, 12, 7, 10, 3, 0, TimeSpan.Zero));
        TemplateDocument stored = (await _app.GetTemplate.HandleAsync(new GetTemplateQuery(Tenant, TemplateId), CancellationToken.None)).Value;
        stored.OptXml.ShouldBe(Revised);
        stored.Template.ShouldBe(view);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenATemplate_WhenReplacedByItsOwnText_ThenTheStoredMetadataIsAnsweredAndNothingIsWritten(bool referenced)
    {
        TemplateView uploaded = await UploadAsync(Tenant, Original);
        if (referenced)
        {
            (await CreateAsync(Tenant, await _app.CreateEhrAsync(Tenant))).IsSuccess.ShouldBeTrue();
        }

        _app.Time.Advance(TimeSpan.FromMinutes(5));

        OpenEhrResult<TemplateView> result = await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Original), CancellationToken.None);

        result.Value.ShouldBe(uploaded);
        (await StoredAsync(Tenant)).CreatedTimestamp.ShouldBe(uploaded.CreatedTimestamp);
    }

    [Fact]
    public async Task GivenAReplacementTheCompositionBreaks_WhenACompositionIsCommittedAfterIt_ThenItIsValidatedAgainstTheReplacement()
    {
        await UploadAsync(Tenant, Original);
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        (await _app.Templates.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Breaking), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        // The handler itself refreshed the catalog: no commit needs the revision precondition's retry to see the new text.
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None))!.Revision.ShouldBe(TemplateRevision.Of(Breaking));
        int commits = _app.UnitOfWork.Commits.Count;
        OpenEhrResult<VersionView> result = await CreateAsync(Tenant, ehr);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldEndWith("(existence)");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenATemplateAStoredCompositionUses_WhenReplacedOrDeleted_ThenAlreadyExistsAndItIsKept()
    {
        await UploadAsync(Tenant, Original);
        (await CreateAsync(Tenant, await _app.CreateEhrAsync(Tenant))).IsSuccess.ShouldBeTrue();

        (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Revised), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ReplaceInUse));
        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(DeleteInUse));

        (await StoredAsync(Tenant)).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenNoSuchTemplate_WhenReplacedOrDeleted_ThenNotFoundAndNothingIsStored()
    {
        (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Original), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));

        (await _app.Store.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnOptThatIsNotAValidTemplate_WhenReplacing_ThenInvalidWithTheUploadsTextBeforeTheTemplateIsLookedUp()
    {
        OpenEhrResult<TemplateView> result = await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, "<not-an-opt"), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("The template is not a valid OPT 1.4 document");
    }

    [Theory]
    [InlineData("ignixa_lifecycle.en.v1 ")]
    [InlineData("IGNIXA_LIFECYCLE.en.v1")]
    [InlineData("another.en.v1")]
    public async Task GivenAnOptNamingAnotherTemplateId_WhenReplacing_ThenInvalidAndTheStoredTemplateIsKept(string requested)
    {
        await UploadAsync(Tenant, Original);

        OpenEhrResult<TemplateView> result = await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, requested, Revised), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([OtherTemplateId]);
        (await StoredAsync(Tenant)).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenDeleted_ThenItsMetadataIsAnsweredItIsGoneAndACompositionNamingItIsRefused()
    {
        TemplateView uploaded = await UploadAsync(Tenant, Original);
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        (await _app.Templates.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();

        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None)).Value.ShouldBe(uploaded);

        // The handler itself evicted the catalog's entry.
        (await _app.Templates.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
        (await _app.GetTemplate.HandleAsync(new GetTemplateQuery(Tenant, TemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
        (await CreateAsync(Tenant, ehr)).Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotKnown]);
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheLifecyclePort_WhenReplacingOrDeleting_ThenNotSupportedBeforeAnythingIsReadOrTheFieldsAreGuarded()
    {
        var store = new CountingTemplateStore(_app.Store);

        (await Replace(store, _app.UnitOfWork).HandleAsync(new ReplaceTemplateCommand(Tenant, null!, null!), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));
        (await Delete(store, _app.UnitOfWork).HandleAsync(new DeleteTemplateCommand(Tenant, null!), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));

        store.Reads.ShouldBeEmpty();
        store.Adds.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatDoesNotEnforceTemplateRevisions_WhenReplacingOrDeleting_ThenNotSupportedAndNothingIsCalled()
    {
        ITemplateStore store = Substitute.For<ITemplateStore, ITemplateLifecycle>();
        IOpenEhrUnitOfWork unenforced = Substitute.For<IOpenEhrUnitOfWork>();

        (await Replace(store, unenforced).HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, "<not-an-opt"), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));
        (await Delete(store, unenforced).HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));

        store.ReceivedCalls().ShouldBeEmpty();
        unenforced.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenantsUsedOnlyInTheOther_WhenReplacedAndDeletedInThisTenant_ThenTheOtherTenantsIsUntouched()
    {
        await UploadAsync(Tenant, Original);
        await UploadAsync(Other, Original);
        (await CreateAsync(Other, await _app.CreateEhrAsync(Other))).IsSuccess.ShouldBeTrue();

        (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Revised), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        (await StoredAsync(Other)).OptXml.ShouldBe(Original);
        (await _replace.HandleAsync(new ReplaceTemplateCommand(Other, TemplateId, Revised), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ReplaceInUse));
        (await _app.Templates.GetWithRevisionAsync(Other, TemplateId, CancellationToken.None))!.Revision.ShouldBe(TemplateRevision.Of(Original));
    }

    [Fact]
    public async Task GivenATemplateOnlyInTheOtherTenant_WhenReplacedOrDeletedInThisTenant_ThenNotFound()
    {
        await UploadAsync(Other, Original);

        (await _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Revised), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));

        (await StoredAsync(Other)).OptXml.ShouldBe(Original);
    }

    private ReplaceTemplateHandler Replace(ITemplateStore store, IOpenEhrUnitOfWork unitOfWork) =>
        new(store, unitOfWork, _app.Time, _app.Templates, _app.Options);

    private DeleteTemplateHandler Delete(ITemplateStore store, IOpenEhrUnitOfWork unitOfWork) => new(store, unitOfWork, _app.Templates);

    private async Task<TemplateView> UploadAsync(TenantId tenantId, string optXml) =>
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(tenantId, optXml), CancellationToken.None)).Value;

    private async Task<TemplateRecord> StoredAsync(TenantId tenantId) =>
        (await _app.Store.GetAsync(tenantId, TemplateId, CancellationToken.None)).ShouldNotBeNull();

    private Task<OpenEhrResult<VersionView>> CreateAsync(TenantId tenantId, EhrView ehr) =>
        _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(tenantId, ehr.EhrId, OpenEhrTestRm.Composition(templateId: TemplateId), AuditInput.Empty), CancellationToken.None);
}
