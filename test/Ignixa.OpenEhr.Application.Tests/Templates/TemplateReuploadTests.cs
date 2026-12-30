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

/// <summary>
/// An upload of a template id the tenant already has (<see cref="TemplateUploadOptions.Reupload"/>): the policy,
/// identical or different text, a template stored compositions use or not, and storage that can replace templates or not.
/// </summary>
public sealed class TemplateReuploadTests
{
    private const string TemplateId = "ignixa_reupload.en.v1";
    private const string Taken = "A template with this template id already exists in the tenant.";
    private const string InUse = "A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Different = Original + "\n<!-- revised -->";

    // A different OPT the test composition breaks (its uid must be absent; the commit assigns one).
    private static readonly string Breaking = OptText.TestTemplate(
        TemplateId,
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{OptText.Interval(0, 0)}</existence></attributes>");

    private readonly ApplicationHarness _app = new();

    // Replacement is opt-in; the tests of the Reject policy set it explicitly.
    public TemplateReuploadTests() => _app.UploadOptions.Reupload = TemplateReuploadPolicy.ReplaceUnreferenced;

    [Fact]
    public async Task GivenTheReplaceUnreferencedPolicyAndTheStoredText_WhenUploadedAgain_ThenTheStoredTemplatesViewIsReturnedAndNothingChanges()
    {
        TemplateView first = await UploadAsync(Original);
        _app.Time.Advance(TimeSpan.FromMinutes(5));

        OpenEhrResult<TemplateView> again = await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Original), CancellationToken.None);

        again.Value.ShouldBe(first);
        (await StoredAsync()).ShouldBe(new TemplateRecord(TemplateId, Original, first.Concept, first.ArchetypeId, first.CreatedTimestamp));
    }

    [Fact]
    public async Task GivenTheReplaceUnreferencedPolicyAndAnUnreferencedTemplate_WhenDifferentTextIsUploaded_ThenItReplacesTheTemplateWithANewCreatedTimestamp()
    {
        TemplateView first = await UploadAsync(Original);
        _app.Time.Advance(TimeSpan.FromMinutes(5));

        TemplateView replaced = (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None)).Value;

        replaced.ShouldBe(first with { CreatedTimestamp = first.CreatedTimestamp.AddMinutes(5) });
        (await StoredAsync()).OptXml.ShouldBe(Different);

        // The handler itself refreshed the catalog's entry with the stored text's revision.
        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None))!.Revision.ShouldBe(TemplateRevision.Of(Different));
    }

    [Fact]
    public async Task GivenAReplacementTheCompositionBreaks_WhenACompositionIsCommittedAfterTheUpload_ThenItIsValidatedAgainstTheReplacement()
    {
        await UploadAsync(Original);
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Breaking), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(templateId: TemplateId), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldEndWith("(existence)");
    }

    [Fact]
    public async Task GivenTheReplaceUnreferencedPolicyAndATemplateAStoredCompositionUses_WhenDifferentTextIsUploaded_ThenAlreadyExistsInUseAndItIsKept()
    {
        await UploadAsync(Original);
        await CreateCompositionAsync(Tenant);

        OpenEhrResult<TemplateView> result = await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(InUse));
        (await StoredAsync()).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenTheReplaceUnreferencedPolicyAndATemplateAStoredCompositionUses_WhenTheStoredTextIsUploadedAgain_ThenTheStoredViewIsReturned()
    {
        TemplateView first = await UploadAsync(Original);
        await CreateCompositionAsync(Tenant);

        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Original), CancellationToken.None)).Value.ShouldBe(first);
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheLifecyclePort_WhenDifferentTextIsUploaded_ThenAlreadyExistsTakenNeverNotSupported()
    {
        await UploadAsync(Original);
        UploadTemplateHandler upload = Upload(new CountingTemplateStore(_app.Store), _app.UnitOfWork);

        OpenEhrResult<TemplateView> result = await upload.HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Taken));
        (await StoredAsync()).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatDoesNotEnforceRevisions_WhenDifferentTextIsUploaded_ThenAlreadyExistsTakenAndTheUnitOfWorkIsUnused()
    {
        await UploadAsync(Original);
        IOpenEhrUnitOfWork unenforced = Substitute.For<IOpenEhrUnitOfWork>();

        OpenEhrResult<TemplateView> result = await Upload(_app.Store, unenforced).HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Taken));
        unenforced.ReceivedCalls().ShouldBeEmpty();
        (await StoredAsync()).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenStorageThatCannotReplaceTemplates_WhenTheStoredTextIsUploadedAgain_ThenTheStoredViewIsReturned()
    {
        TemplateView first = await UploadAsync(Original);
        UploadTemplateHandler upload = Upload(new CountingTemplateStore(_app.Store), Substitute.For<IOpenEhrUnitOfWork>());

        (await upload.HandleAsync(new UploadTemplateCommand(Tenant, Original), CancellationToken.None)).Value.ShouldBe(first);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTheRejectPolicy_WhenATakenTemplateIdIsUploadedAgain_ThenAlreadyExistsTakenWhateverTheText(bool identical)
    {
        _app.UploadOptions.Reupload = TemplateReuploadPolicy.Reject;
        await UploadAsync(Original);

        OpenEhrResult<TemplateView> result = await _app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(Tenant, identical ? Original : Different), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Taken));
        (await StoredAsync()).OptXml.ShouldBe(Original);
    }

    [Fact]
    public async Task GivenAnotherUploadOfTheSameNewTextBeforeTheReplacement_WhenUploaded_ThenTheOtherUploadsTemplateIsKeptAndAnswered()
    {
        await UploadAsync(Original);
        _app.Time.Advance(TimeSpan.FromMinutes(5));
        TemplateView? other = null;
        var store = new ScriptedTemplateStore(_app.Store)
        {
            BeforeReplace = async () =>
            {
                // A concurrent upload of the same new text, a little later, replaces the template first.
                _app.Time.Advance(TimeSpan.FromMinutes(5));
                other = await UploadAsync(Different);
            },
        };

        OpenEhrResult<TemplateView> result = await Upload(store, _app.UnitOfWork).HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        // The store decides "already this text" atomically: this upload changes nothing, keeping the other's created_timestamp.
        result.Value.ShouldBe(other.ShouldNotBeNull());
        (await StoredAsync()).CreatedTimestamp.ShouldBe(other.CreatedTimestamp);
    }

    [Fact]
    public async Task GivenAnotherUploadOfTheSameNewTextAndACompositionCommittedAgainstItBeforeTheReplacement_WhenUploaded_ThenItSucceedsUnchanged()
    {
        await UploadAsync(Original);
        TemplateView? other = null;
        var store = new ScriptedTemplateStore(_app.Store)
        {
            BeforeReplace = async () =>
            {
                other = await UploadAsync(Different);
                await CreateCompositionAsync(Tenant);
            },
        };

        OpenEhrResult<TemplateView> result = await Upload(store, _app.UnitOfWork).HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.Value.ShouldBe(other.ShouldNotBeNull());
        (await StoredAsync()).OptXml.ShouldBe(Different);
    }

    [Fact]
    public async Task GivenTheTemplateDeletedBetweenTheAddAndTheReplacement_WhenDifferentTextIsUploaded_ThenItIsAddedAgain()
    {
        await UploadAsync(Original);
        var store = new ScriptedTemplateStore(_app.Store) { BeforeReplace = () => DeleteAsync() };

        OpenEhrResult<TemplateView> result = await Upload(store, _app.UnitOfWork).HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        (await StoredAsync()).OptXml.ShouldBe(Different);
        store.Adds.ShouldBe(2);
    }

    // The one retry is an add, which any competing add wins, whatever its text: the same text as this upload's included.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTheTemplateDeletedAndTakenAgainBeforeTheRetry_WhenDifferentTextIsUploaded_ThenAlreadyExistsTakenAfterOneRetry(bool sameTextAsThisUpload)
    {
        await UploadAsync(Original);
        string third = sameTextAsThisUpload ? Different : Original + "\n<!-- third -->";
        var store = new ScriptedTemplateStore(_app.Store)
        {
            BeforeReplace = async () =>
            {
                // Another request deletes the template and another upload takes the id again before this upload's retry.
                await DeleteAsync();
                (await _app.Store.AddAsync(Tenant, new TemplateRecord(TemplateId, third, "Test", null, _app.Time.GetUtcNow()), CancellationToken.None)).ShouldBeTrue();
            },
            ReplaceAnswersNotFound = true,
        };

        OpenEhrResult<TemplateView> result = await Upload(store, _app.UnitOfWork).HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Taken));
        store.Adds.ShouldBe(2);
        (await StoredAsync()).OptXml.ShouldBe(third);
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenantsUsedOnlyInTheOther_WhenDifferentTextIsUploadedToEach_ThenOnlyTheOtherIsRefused()
    {
        await UploadAsync(Original);
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantB, Original), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        await CreateCompositionAsync(ApplicationHarness.TenantB);

        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Different), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantB, Different), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(InUse));

        (await StoredAsync()).OptXml.ShouldBe(Different);
        (await _app.Store.GetAsync(ApplicationHarness.TenantB, TemplateId, CancellationToken.None))!.OptXml.ShouldBe(Original);
    }

    private UploadTemplateHandler Upload(ITemplateStore store, IOpenEhrUnitOfWork unitOfWork) =>
        new(store, unitOfWork, _app.Time, _app.Templates, _app.Options, _app.UploadOptions);

    private async Task<TemplateView> UploadAsync(string optXml) =>
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None)).Value;

    private async Task<TemplateRecord> StoredAsync() => (await _app.Store.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();

    private async Task DeleteAsync() =>
        (await _app.Store.DeleteAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();

    private async Task CreateCompositionAsync(TenantId tenantId)
    {
        EhrView ehr = await _app.CreateEhrAsync(tenantId);
        (await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(tenantId, ehr.EhrId, OpenEhrTestRm.Composition(templateId: TemplateId), AuditInput.Empty), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
    }

    /// <summary>
    /// Delegates to the in-memory store, running a step once before the next replacement (a concurrent request), and
    /// counting adds. With <see cref="ReplaceAnswersNotFound"/>, the replacement answers what the store holds after the step
    /// as if the template were gone.
    /// </summary>
    private sealed class ScriptedTemplateStore(ITemplateStore inner) : ITemplateStore, ITemplateLifecycle
    {

        public Func<Task>? BeforeReplace { get; set; }

        public bool ReplaceAnswersNotFound { get; init; }

        public int Adds { get; private set; }

        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken)
        {
            Adds++;
            return inner.AddAsync(tenantId, templateRecord, cancellationToken);
        }

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);

        public async Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken)
        {
            if (Take(BeforeReplace, step => BeforeReplace = step) is { } step)
            {
                await step();
            }

            return ReplaceAnswersNotFound
                ? new TemplateChangeResult.NotFound()
                : await ((ITemplateLifecycle)inner).ReplaceAsync(tenantId, replacement, cancellationToken);
        }

        public Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            ((ITemplateLifecycle)inner).DeleteAsync(tenantId, templateId, cancellationToken);

        public Task<TemplateProvisionResult> ProvisionAsync(
            TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken) =>
            ((ITemplateLifecycle)inner).ProvisionAsync(tenantId, owner, templates, cancellationToken);

        public Task<TemplateProtectionResult> ProtectAsync(
            TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken) =>
            ((ITemplateLifecycle)inner).ProtectAsync(tenantId, owner, templates, cancellationToken);

        private static Func<Task>? Take(Func<Task>? step, Action<Func<Task>?> clear)
        {
            clear(null);
            return step;
        }
    }
}
