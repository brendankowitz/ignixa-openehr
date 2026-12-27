// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Acceptance (guards): two tenants hold the template id <c>cache_test.v1</c> with different OPTs, the CNF
/// <c>cache.opt</c> (an ADMIN_ENTRY with an ordinal) and <c>cache_updated.opt</c> (an EVALUATION with a quantity). Each
/// tenant's web template, example and formatted create and read use its own OPT: EHRbase's readback of the CNF cache
/// composition its own OPT accepted commits and reads back in that tenant, and is refused by the other, as EHRbase
/// refused it there (stacks A and C), for a field the other OPT does not have; and nothing of one tenant is found from another.
/// </summary>
public sealed class SdtTenantIsolationAcceptanceTests(SdtAcceptanceHost host) : IClassFixture<SdtAcceptanceHost>
{
    private const string TemplateId = "cache_test.v1";
    private const string NoSuchTemplate = "The tenant has no template with this template id.";
    private const string UnknownKey = "Invalid: The body has a field the template does not have. (unknown-key)";

    [Fact]
    public async Task GivenOneTemplateIdWithAnotherOptInEachTenant_WhenEachTenantsWebTemplateIsRequested_ThenItIsOfItsOwnOpt()
    {
        (TenantId admin, TenantId evaluation) = await ProvisionAsync();

        EntryTypes(await WebTemplateAsync(admin)).ShouldBe(["ADMIN_ENTRY"]);
        EntryTypes(await WebTemplateAsync(evaluation)).ShouldBe(["EVALUATION"]);
    }

    [Theory]
    [InlineData(SdtShape.Flat)]
    [InlineData(SdtShape.Structured)]
    public async Task GivenOneTemplateIdWithAnotherOptInEachTenant_WhenEachTenantsCaptureIsPostedAndRead_ThenItIsCommittedAndReadWithItsOwnOpt(SdtShape shape)
    {
        (TenantId admin, TenantId evaluation) = await ProvisionAsync();

        foreach ((TenantId tenant, string wire, string entry) in (IEnumerable<(TenantId, string, string)>)
            [(admin, Wire(AdminCapture(), shape), "ADMIN_ENTRY"), (evaluation, Wire(EvaluationCapture(), shape), "EVALUATION")])
        {
            Guid ehrId = await host.CreateEhrAsync(tenant);

            VersionView created = (await CreateAsync(tenant, ehrId, shape, Encoding.UTF8.GetBytes(wire))).Value.Version;

            CompositionDocument canonical = await ReadAsync(tenant, ehrId, created.Uid, new CompositionOutput.CanonicalJson());
            ContentTypes(canonical).ShouldBe([entry]);
            CompositionDocument read = await ReadAsync(tenant, ehrId, created.Uid, shape == SdtShape.Flat ? new CompositionOutput.Flat() : new CompositionOutput.Structured());
            VersionView again = (await CreateAsync(tenant, ehrId, shape, read.Content)).Value.Version;
            Canonical(await ReadAsync(tenant, ehrId, again.Uid, new CompositionOutput.CanonicalJson())).ShouldBe(Canonical(canonical));
        }
    }

    [Theory]
    [InlineData(SdtShape.Flat)]
    [InlineData(SdtShape.Structured)]
    public async Task GivenOneTemplateIdWithAnotherOptInEachTenant_WhenOneTenantsCaptureIsPostedToTheOther_ThenItIsRefusedForAFieldItsTemplateDoesNotHave(SdtShape shape)
    {
        (TenantId admin, TenantId evaluation) = await ProvisionAsync();

        OpenEhrResult<FormattedCompositionView> intoEvaluation = await CreateAsync(
            evaluation, await host.CreateEhrAsync(evaluation), shape, Encoding.UTF8.GetBytes(Wire(AdminCapture(), shape)));
        OpenEhrResult<FormattedCompositionView> intoAdmin = await CreateAsync(
            admin, await host.CreateEhrAsync(admin), shape, Encoding.UTF8.GetBytes(Wire(EvaluationCapture(), shape)));

        OracleRoundTripRun.Describe(intoEvaluation.Problem).ShouldBe(UnknownKey);
        OracleRoundTripRun.Describe(intoAdmin.Problem).ShouldBe(UnknownKey);
    }

    [Fact]
    public async Task GivenOneTemplateIdWithAnotherOptInEachTenant_WhenEachTenantsExampleIsPostedToIt_ThenItIsCommitted()
    {
        (TenantId admin, TenantId evaluation) = await ProvisionAsync();

        foreach (TenantId tenant in (TenantId[])[admin, evaluation])
        {
            OpenEhrResult<VersionView> created = await TemplateExampleAcceptanceTests.PostAsync(
                host, tenant, await host.CreateEhrAsync(tenant), TemplateId, "flat", await ExampleAsync(tenant, "flat"));

            created.IsSuccess.ShouldBeTrue();
        }
    }
    [Fact]
    public async Task GivenACompositionAndATemplateOfOneTenant_WhenReadFromAnother_ThenNotFound()
    {
        (TenantId admin, _) = await ProvisionAsync();
        TenantId other = host.NewTenant();
        Guid ehrId = await host.CreateEhrAsync(admin);
        VersionView created = (await TemplateExampleAcceptanceTests.PostAsync(host, admin, ehrId, TemplateId, "flat", await ExampleAsync(admin, "flat"))).Value;

        foreach (CompositionOutput output in (CompositionOutput[])[new CompositionOutput.CanonicalJson(), new CompositionOutput.Flat(), new CompositionOutput.Structured()])
        {
            (await host.SendAsync(new GetSdtCompositionQuery(other, ehrId, created.Uid.Value!, null, output))).Problem
                .ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
        }

        (await host.SendAsync(new GetWebTemplateQuery(other, TemplateId))).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
        (await host.SendAsync(new GetTemplateExampleQuery(other, TemplateId, null, null, new CompositionOutput.Flat()))).Problem
            .ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
    }

    // EHRbase's readbacks of the CNF cache compositions: each accepted only where its own OPT held the template id.
    private static OracleCompositionCase AdminCapture() =>
        OracleCompositionCases.Accepted(OracleCompositionCases.StackA).Single(c => c.Case.StartsWith("cache_composition.xml-", StringComparison.Ordinal));

    private static OracleCompositionCase EvaluationCapture() =>
        OracleCompositionCases.Accepted(OracleCompositionCases.StackC).Single(c => c.Case.StartsWith("cache_composition_updated.xml-", StringComparison.Ordinal));

    private static string Wire(OracleCompositionCase capture, SdtShape shape) => shape == SdtShape.Flat ? capture.FlatJson : capture.StructuredJson;

    private static string[] EntryTypes(WebTemplateDocument webTemplate)
    {
        JsonNode tree = JsonNode.Parse(webTemplate.Content.Span)!["tree"]!;
        return [.. tree["children"]!.AsArray().Select(child => child!["rmType"]!.GetValue<string>()).Where(type => type is "ADMIN_ENTRY" or "EVALUATION")];
    }

    private static string[] ContentTypes(CompositionDocument canonical) =>
        [.. JsonNode.Parse(canonical.Content.Span)!["content"]!.AsArray().Select(item => item!["_type"]!.GetValue<string>())];

    private static string Canonical(CompositionDocument canonical) =>
        CanonicalComparer.WithoutRootUid(CanonicalComparer.Typed(Encoding.UTF8.GetString(canonical.Content.Span))).ToJsonString();

    private async Task<(TenantId Admin, TenantId Evaluation)> ProvisionAsync()
    {
        TenantId admin = host.NewTenant();
        TenantId evaluation = host.NewTenant();
        (await host.UploadAsync(admin, CnfFixtures.TemplateXml("valid_templates/minimal/cache.opt"))).TemplateId.ShouldBe(TemplateId);
        (await host.UploadAsync(evaluation, CnfFixtures.TemplateXml("valid_templates/minimal/cache_updated.opt"))).TemplateId.ShouldBe(TemplateId);
        return (admin, evaluation);
    }

    private async Task<WebTemplateDocument> WebTemplateAsync(TenantId tenant) => (await host.SendAsync(new GetWebTemplateQuery(tenant, TemplateId))).Value;

    private async Task<CompositionDocument> ExampleAsync(TenantId tenant, string form) =>
        (await host.SendAsync(new GetTemplateExampleQuery(tenant, TemplateId, null, null, TemplateExampleAcceptanceTests.Output(form)))).Value.Document;

    private async Task<CompositionDocument> ReadAsync(TenantId tenant, Guid ehrId, Rm.ObjectVersionId uid, CompositionOutput output) =>
        (await host.SendAsync(new GetSdtCompositionQuery(tenant, ehrId, uid.Value!, null, output))).Value.Document!;

    private Task<OpenEhrResult<FormattedCompositionView>> CreateAsync(TenantId tenant, Guid ehrId, SdtShape shape, ReadOnlyMemory<byte> body) =>
        host.SendAsync(new CreateFormattedCompositionCommand(tenant, ehrId, new SdtBody(TemplateId, shape, body), AuditInput.Empty, new CompositionOutput.None()));
}
