// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Every handler, constructed directly over one <see cref="InMemoryOpenEhrStore"/> and a <see cref="ManualTimeProvider"/>.
/// Tenant 1 uses the default system id; tenant 2 has its own. Both have the template of the test COMPOSITION
/// (<see cref="OpenEhrTestRm.TemplateId"/>) provisioned, and no other.
/// </summary>
public sealed class ApplicationHarness
{
    public const string SystemIdA = "ignixa-openehr";
    public const string SystemIdB = "tenant-two.example";

    public static readonly TenantId TenantA = new(1);
    public static readonly TenantId TenantB = new(2);

    public ApplicationHarness()
        : this(_ => { })
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ApplicationHarness"/> class with options <paramref name="configure"/> changes before any handler is built.</summary>
    public ApplicationHarness(Action<OpenEhrApplicationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Options = new OpenEhrApplicationOptions();
        Options.TenantSystemIds[TenantB.Value] = SystemIdB;
        configure(Options);
        SystemIds = new ConfiguredSystemIdProvider(Options);
        Store = new InMemoryOpenEhrStore();
        UnitOfWork = new RecordingUnitOfWork(Store);
        Time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        Templates = new TemplateCatalog(Store, Options);

        CreateEhr = new CreateEhrHandler(Store, Store, UnitOfWork, SystemIds, Options, Time);
        CreateEhrWithId = new CreateEhrWithIdHandler(Store, Store, UnitOfWork, SystemIds, Options, Time);
        GetEhr = new GetEhrHandler(Store, Store);
        GetEhrBySubject = new GetEhrBySubjectHandler(Store, Store, Store);
        GetEhrStatus = new GetEhrStatusHandler(Store, Store);
        UpdateEhrStatus = new UpdateEhrStatusHandler(Store, Store, UnitOfWork, SystemIds, Options, Time);
        CreateComposition = new CreateCompositionHandler(Store, Store, UnitOfWork, SystemIds, Options, Time, Templates, CodeMemberships);
        UpdateComposition = new UpdateCompositionHandler(Store, Store, UnitOfWork, SystemIds, Options, Time, Templates, CodeMemberships);
        DeleteComposition = new DeleteCompositionHandler(Store, Store, UnitOfWork, SystemIds, Options, Time);
        GetComposition = new GetCompositionHandler(Store, Store);
        GetVersionedObject = new GetVersionedObjectHandler(Store, Store);
        GetRevisionHistory = new GetRevisionHistoryHandler(Store, Store);
        GetVersion = new GetVersionHandler(Store, Store);
        CommitContribution = new CommitContributionHandler(Store, Store, Store, UnitOfWork, SystemIds, Options, Time, Templates, CodeMemberships, DirectoryGuardrails);
        GetContribution = new GetContributionHandler(Store, Store);
        UploadTemplate = new UploadTemplateHandler(Store, UnitOfWork, Time, Templates, Options, UploadOptions);
        ListTemplates = new ListTemplatesHandler(Store);
        GetTemplate = new GetTemplateHandler(Store);
        Aql = new InMemoryAqlExecutor();
        ExecuteAqlQuery = new ExecuteAqlQueryHandler(Aql, Store, Time, new AqlGuardrails(AqlOptions));

        // Every test COMPOSITION (OpenEhrTestRm.Composition) conforms to this template, so both tenants provision it. The
        // in-memory store completes synchronously, so waiting here does not block.
        foreach (TenantId tenant in (TenantId[])[TenantA, TenantB])
        {
            OpenEhrResult<TemplateView> provisioned = UploadTemplate
                .HandleAsync(new UploadTemplateCommand(tenant, OpenEhrTestRm.TemplateOptXml()), CancellationToken.None)
                .GetAwaiter().GetResult();
            _ = provisioned.Value;
        }
    }

    public OpenEhrApplicationOptions Options { get; }

    /// <summary>Gets the upload options of <see cref="UploadTemplate"/>: the default policy unless a test changes it.</summary>
    public TemplateUploadOptions UploadOptions { get; } = new();

    /// <summary>Gets the AQL guardrail options of <see cref="ExecuteAqlQuery"/>: all off.</summary>
    public AqlGuardrailOptions AqlOptions { get; } = new();

    /// <summary>Gets the directory bounds of <see cref="CommitContribution"/>: the defaults.</summary>
    public DirectoryGuardrailOptions DirectoryGuardrails { get; } = new();

    public ConfiguredSystemIdProvider SystemIds { get; }

    public InMemoryOpenEhrStore Store { get; }

    /// <summary>Gets the unit of work every writing handler of the harness commits through.</summary>
    public RecordingUnitOfWork UnitOfWork { get; }

    public ManualTimeProvider Time { get; }

    /// <summary>Gets the Sdt options factory of a host that configures nothing: no terminology rows, the default elapsed-time limit.</summary>
    public SdtFormatOptionsFactory SdtOptions { get; } = new(new SdtSettings(new SdtOptions()), TimeProvider.System);

    /// <summary>Gets the parsed-template catalog over <see cref="Store"/> that the composition writers validate against.</summary>
    public TemplateCatalog Templates { get; }

    /// <summary>Gets the code membership registry of the composition writers: empty, so every tenant is fail-closed.</summary>
    public TenantCodeMembershipRegistry CodeMemberships { get; } = new();

    public CreateEhrHandler CreateEhr { get; }

    public CreateEhrWithIdHandler CreateEhrWithId { get; }

    public GetEhrHandler GetEhr { get; }

    public GetEhrBySubjectHandler GetEhrBySubject { get; }

    public GetEhrStatusHandler GetEhrStatus { get; }

    public UpdateEhrStatusHandler UpdateEhrStatus { get; }

    public CreateCompositionHandler CreateComposition { get; }

    public UpdateCompositionHandler UpdateComposition { get; }

    public DeleteCompositionHandler DeleteComposition { get; }

    public GetCompositionHandler GetComposition { get; }

    public GetVersionedObjectHandler GetVersionedObject { get; }

    public GetRevisionHistoryHandler GetRevisionHistory { get; }

    public GetVersionHandler GetVersion { get; }

    public CommitContributionHandler CommitContribution { get; }

    public GetContributionHandler GetContribution { get; }

    public UploadTemplateHandler UploadTemplate { get; }

    public ListTemplatesHandler ListTemplates { get; }

    public GetTemplateHandler GetTemplate { get; }

    /// <summary>Gets the in-memory AQL executor, which executes no AQL (every query is not supported, for the store).</summary>
    public InMemoryAqlExecutor Aql { get; }

    public ExecuteAqlQueryHandler ExecuteAqlQuery { get; }

    public static DvCodedText OpenEhrCoded(string code, string rubric) =>
        new()
        {
            Value = rubric,
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = OpenEhrTerms.TerminologyId }, CodeString = code },
        };

    public static AuditInput ChangeType(string code, string rubric = "any rubric") => new(ChangeType: OpenEhrCoded(code, rubric));

    /// <summary>Returns <paramref name="uid"/> with its object id (a GUID) in upper case, as a client may send it.</summary>
    public static ObjectVersionId WithUpperCaseObjectId(ObjectVersionId uid) =>
        ObjectVersionId.Create(uid.ObjectIdPart.ToUpperInvariant(), uid.CreatingSystemId, uid.TrunkVersion);

    public async Task<EhrView> CreateEhrAsync(TenantId tenantId, EhrStatus? status = null)
    {
        OpenEhrResult<EhrView> result = await CreateEhr.HandleAsync(
            new CreateEhrCommand(tenantId, status, AuditInput.Empty), CancellationToken.None);
        return result.Value;
    }

    public async Task<VersionView> CreateCompositionAsync(TenantId tenantId, Guid ehrId, string name = "Test composition")
    {
        OpenEhrResult<VersionView> result = await CreateComposition.HandleAsync(
            new CreateCompositionCommand(tenantId, ehrId, DataLayer.TestSupport.OpenEhrTestRm.Composition(name), AuditInput.Empty),
            CancellationToken.None);
        return result.Value;
    }

    public async Task<VersionView> UpdateCompositionAsync(
        TenantId tenantId, Guid ehrId, ObjectVersionId preceding, string name = "Updated composition")
    {
        OpenEhrResult<VersionView> result = await UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                tenantId,
                ehrId,
                Guid.Parse(preceding.ObjectIdPart),
                preceding,
                DataLayer.TestSupport.OpenEhrTestRm.Composition(name),
                AuditInput.Empty),
            CancellationToken.None);
        return result.Value;
    }

    public async Task<VersionView> DeleteCompositionAsync(TenantId tenantId, Guid ehrId, ObjectVersionId preceding)
    {
        OpenEhrResult<VersionView> result = await DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(tenantId, ehrId, preceding, AuditInput.Empty), CancellationToken.None);
        return result.Value;
    }
}