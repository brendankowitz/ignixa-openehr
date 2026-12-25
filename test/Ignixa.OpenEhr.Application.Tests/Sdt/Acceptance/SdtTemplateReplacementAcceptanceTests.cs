// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Acceptance (guards): a client replaces the template, through the mediator, while a formatted create of a composition of
/// it is between its template check and the store's commit; the in-memory store's revision enforcement refuses that
/// commit. A replacement under which the body still fits is committed on the retry, decoded, checked and rendered against
/// the new revision; one the body no longer fits is the ordinary content refusal, and nothing is stored. The handler-level
/// races, with barriers at each step, are <c>SdtTemplateRevisionRetryTests</c>; these run the same race through the real
/// handler graph.
/// </summary>
public sealed class SdtTemplateReplacementAcceptanceTests : IDisposable
{
    private const string TemplateId = "minimal_observation.en.v1";

    private static readonly string Original = CnfFixtures.TemplateXml("valid_templates/minimal/minimal_observation.opt");

    private readonly SdtAcceptanceHost _host;
    private RecordingUnitOfWork? _recorder;

    public SdtTemplateReplacementAcceptanceTests()
    {
        _host = new SdtAcceptanceHost(SdtAcceptanceHost.TerminologyRows, store => _recorder = new RecordingUnitOfWork(store));
    }

    public static TheoryData<SdtShape> Shapes() => [SdtShape.Flat, SdtShape.Structured];

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task GivenTheTemplateReplacedByConformingTextBeforeTheCommit_WhenCreating_ThenTheRetryCommitsAgainstTheNewRevision(SdtShape shape)
    {
        string revised = Original + "\n<!-- revised -->";
        (TenantId tenant, Guid ehrId) = await ProvisionAsync();
        OpenEhrResult<TemplateView>? replaced = null;
        int before = Recorder.Commits.Count;
        Recorder.BeforeNextCommit(async _ => replaced = await _host.SendAsync(new ReplaceTemplateCommand(tenant, TemplateId, revised)));

        OpenEhrResult<FormattedCompositionView> created = await CreateAsync(tenant, ehrId, shape, new CompositionOutput.Flat());

        replaced.ShouldNotBeNull().IsSuccess.ShouldBeTrue();
        FormattedCompositionView view = created.Value;
        Recorder.Commits.Skip(before).Select(c => c.ExpectedTemplates.ShouldNotBeNull()[TemplateId]).ShouldBe([TemplateRevision.Of(Original), TemplateRevision.Of(revised)]);
        using (JsonDocument flat = JsonDocument.Parse(view.Document.ShouldNotBeNull().Content))
        {
            flat.RootElement.EnumerateObject().Single(field => field.Name.EndsWith("/_uid", StringComparison.Ordinal)).Value.GetString()
                .ShouldBe(view.Version.Uid.Value);
        }

        (await _host.SendAsync(new GetTemplateQuery(tenant, TemplateId))).Value.OptXml.ShouldBe(revised);
        (await _host.SendAsync(new GetSdtCompositionQuery(tenant, ehrId, view.Version.Uid.Value!, null, new CompositionOutput.Structured()))).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task GivenTheTemplateReplacedByOneTheBodyNoLongerFitsBeforeTheCommit_WhenCreating_ThenUnprocessableAndNothingIsStored(SdtShape shape)
    {
        // The body states the event category (433), which the replacement no longer permits.
        string persistent = Original.Replace("<code_list>433</code_list>", "<code_list>431</code_list>", StringComparison.Ordinal);
        persistent.ShouldNotBe(Original);
        (TenantId tenant, Guid ehrId) = await ProvisionAsync();
        int before = Recorder.Commits.Count;
        Recorder.BeforeNextCommit(async _ => (await _host.SendAsync(new ReplaceTemplateCommand(tenant, TemplateId, persistent))).IsSuccess.ShouldBeTrue());

        OpenEhrResult<FormattedCompositionView> created = await CreateAsync(tenant, ehrId, shape, new CompositionOutput.None());

        created.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        Recorder.Commits.Count.ShouldBe(before + 1);
        (await _host.SendAsync(new GetContributionQuery(tenant, ehrId, Recorder.Commits[before].Uid))).Problem
            .ShouldBe(new OpenEhrProblem.NotFound("The EHR has no contribution with this uid."));
    }

    public void Dispose() => _host.Dispose();

    private RecordingUnitOfWork Recorder => _recorder.ShouldNotBeNull();

    private async Task<(TenantId Tenant, Guid EhrId)> ProvisionAsync()
    {
        TenantId tenant = _host.NewTenant();
        await _host.UploadAsync(tenant, Original);
        Guid ehrId = await _host.CreateEhrAsync(tenant);
        return (tenant, ehrId);
    }

    private Task<OpenEhrResult<FormattedCompositionView>> CreateAsync(TenantId tenant, Guid ehrId, SdtShape shape, CompositionOutput output)
    {
        OracleCompositionCase capture = OracleCompositionCases.Accepted(OracleCompositionCases.StackA)
            .First(c => c.Case.StartsWith("minimal_observation_1.composition.json-", StringComparison.Ordinal));
        byte[] body = Encoding.UTF8.GetBytes(shape == SdtShape.Flat ? capture.FlatJson : capture.StructuredJson);
        return _host.SendAsync(new CreateFormattedCompositionCommand(tenant, ehrId, new SdtBody(TemplateId, shape, body), AuditInput.Empty, output));
    }
}
