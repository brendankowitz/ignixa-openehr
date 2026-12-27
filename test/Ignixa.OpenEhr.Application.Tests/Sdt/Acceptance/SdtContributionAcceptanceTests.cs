// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Acceptance (guards): SDT contributions through the mediator, in each shape, with EHRbase's FLAT and STRUCTURED
/// readbacks of four <c>minimal_observation.en.v1</c> cases as the payloads. One contribution creates a composition,
/// modifies another and deletes a third; a second modifies the new one and deletes the modified one; each version is the
/// next of its object and reads back as the same payload committed alone would. A contribution whose last version does not
/// decode is refused, labelled with that version, and writes nothing.
/// </summary>
public sealed class SdtContributionAcceptanceTests(SdtAcceptanceHost host) : IClassFixture<SdtAcceptanceHost>
{
    private const string TemplateId = "minimal_observation.en.v1";
    private const string Template = "valid_templates/minimal/minimal_observation.opt";
    private const string SystemId = "ignixa-openehr";
    private const string Deleted = "deleted";

    public static TheoryData<SdtShape> Shapes() => [SdtShape.Flat, SdtShape.Structured];

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task GivenCreateModifyAndDeleteInOneContributionThenASecond_WhenCommitted_ThenEachVersionIsTheNextOfItsObjectAndReadsBackAsItsPayload(SdtShape shape)
    {
        (TenantId tenant, Guid ehrId, string[] payloads) = await ProvisionAsync(shape);
        VersionView x = await CreateAsync(tenant, ehrId, shape, payloads[0]);
        VersionView y = await CreateAsync(tenant, ehrId, shape, payloads[1]);

        SdtContributionView first = await CommitAsync(
            tenant,
            ehrId,
            shape,
            new SdtContributionVersion(Body(shape, payloads[2]), null, Change("249")),
            new SdtContributionVersion(Body(shape, WithoutUid(shape, payloads[3])), x.Uid, Change("251")),
            new SdtContributionVersion(null, y.Uid, Change("523")));

        IReadOnlyList<ContributionVersionRef> versions = first.Contribution.Versions;
        ObjectVersionId z = versions[0].Uid;
        versions.Select(v => (v.Kind, v.Uid.TrunkVersion)).ShouldBe(
            [(VersionedObjectKind.Composition, 1), (VersionedObjectKind.Composition, 2), (VersionedObjectKind.Composition, 2)]);
        versions[1].Uid.Value.ShouldBe($"{x.Uid.ObjectIdPart}::{SystemId}::2");
        versions[2].Uid.Value.ShouldBe($"{y.Uid.ObjectIdPart}::{SystemId}::2");
        (await LatestAsync(tenant, ehrId, z)).ShouldBe((z.Value!, await AloneAsync(shape, payloads[2])));
        (await LatestAsync(tenant, ehrId, x.Uid)).ShouldBe((versions[1].Uid.Value!, await AloneAsync(shape, payloads[3])));
        (await LatestAsync(tenant, ehrId, y.Uid)).ShouldBe((versions[2].Uid.Value!, Deleted));
        (await host.SendAsync(new GetContributionQuery(tenant, ehrId, first.Contribution.Uid))).Value.Versions.Select(v => v.Uid.Value)
            .ShouldBe(versions.Select(v => v.Uid.Value));

        SdtContributionView second = await CommitAsync(
            tenant,
            ehrId,
            shape,
            new SdtContributionVersion(Body(shape, WithoutUid(shape, payloads[0])), z, Change("251")),
            new SdtContributionVersion(null, versions[1].Uid, Change("523")));

        second.Contribution.Versions.Select(v => v.Uid.Value).ShouldBe([$"{z.ObjectIdPart}::{SystemId}::2", $"{x.Uid.ObjectIdPart}::{SystemId}::3"]);
        (await LatestAsync(tenant, ehrId, z)).ShouldBe(($"{z.ObjectIdPart}::{SystemId}::2", await AloneAsync(shape, payloads[0])));
        (await LatestAsync(tenant, ehrId, x.Uid)).ShouldBe(($"{x.Uid.ObjectIdPart}::{SystemId}::3", Deleted));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task GivenAContributionWhoseLastVersionDoesNotDecode_WhenCommitted_ThenItIsRefusedForThatVersionAndNothingIsWritten(SdtShape shape)
    {
        (TenantId tenant, Guid ehrId, string[] payloads) = await ProvisionAsync(shape);
        VersionView x = await CreateAsync(tenant, ehrId, shape, payloads[0]);
        string before = await AloneAsync(shape, payloads[0]);
        Guid contributionUid = Guid.Parse("6f4a2b9e-1c3d-4e5f-8a7b-9c0d1e2f3a4b");

        OpenEhrResult<SdtContributionView> result = await host.SendAsync(new CommitSdtContributionCommand(
            tenant,
            ehrId,
            TemplateId,
            shape,
            [
                new SdtContributionVersion(Body(shape, payloads[1]), null, Change("249")),
                new SdtContributionVersion(Body(shape, WithoutUid(shape, payloads[2])), x.Uid, Change("251")),
                new SdtContributionVersion(Body(shape, WithUnknownNode(shape, payloads[3])), null, Change("249")),
            ],
            AuditInput.Empty,
            contributionUid));

        OracleRoundTripRun.Describe(result.Problem).ShouldStartWith("Invalid: versions[2]: ");
        (await host.SendAsync(new GetContributionQuery(tenant, ehrId, contributionUid))).Problem
            .ShouldBe(new OpenEhrProblem.NotFound("The EHR has no contribution with this uid."));
        (await LatestAsync(tenant, ehrId, x.Uid)).ShouldBe((x.Uid.Value!, before));
    }

    private static AuditInput Change(string code) => ApplicationHarness.ChangeType(code);

    private static SdtBody Body(SdtShape shape, string json) => new(TemplateId, shape, Encoding.UTF8.GetBytes(json));

    // An update's payload names the object it updates or no uid; EHRbase's readbacks carry its placeholder, so it is removed.
    private static string WithoutUid(SdtShape shape, string json)
    {
        JsonObject root = JsonNode.Parse(json)!.AsObject();
        (shape == SdtShape.Flat ? root.Remove("minimal/_uid") : root["minimal"]!.AsObject().Remove("_uid")).ShouldBeTrue();
        return root.ToJsonString();
    }

    private static string WithUnknownNode(SdtShape shape, string json)
    {
        JsonObject root = JsonNode.Parse(json)!.AsObject();
        if (shape == SdtShape.Flat)
        {
            root["minimal/no_such_node"] = "x";
        }
        else
        {
            root["minimal"]!["no_such_node"] = new JsonArray("x");
        }

        return root.ToJsonString();
    }

    private async Task<(TenantId Tenant, Guid EhrId, string[] Payloads)> ProvisionAsync(SdtShape shape)
    {
        TenantId tenant = host.NewTenant();
        await host.UploadAsync(tenant, CnfFixtures.TemplateXml(Template));
        string[] payloads =
        [
            .. OracleCompositionCases.Accepted(OracleCompositionCases.StackA)
                .Where(c => c.TemplateId == TemplateId)
                .OrderBy(c => c.Case, StringComparer.Ordinal)
                .Take(4)
                .Select(c => shape == SdtShape.Flat ? c.FlatJson : c.StructuredJson),
        ];
        payloads.Distinct().Count().ShouldBe(4);
        return (tenant, await host.CreateEhrAsync(tenant), payloads);
    }

    private async Task<VersionView> CreateAsync(TenantId tenant, Guid ehrId, SdtShape shape, string json)
    {
        OpenEhrResult<FormattedCompositionView> created = await host.SendAsync(
            new CreateFormattedCompositionCommand(tenant, ehrId, Body(shape, json), AuditInput.Empty, new CompositionOutput.None()));
        return created.Value.Version;
    }

    private async Task<SdtContributionView> CommitAsync(TenantId tenant, Guid ehrId, SdtShape shape, params SdtContributionVersion[] versions)
    {
        OpenEhrResult<SdtContributionView> result = await host.SendAsync(
            new CommitSdtContributionCommand(tenant, ehrId, TemplateId, shape, versions, AuditInput.Empty));
        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : OracleRoundTripRun.Describe(result.Problem));
        return result.Value;
    }

    // The latest version of the object, with its canonical JSON without the root uid, or "deleted".
    private async Task<(string Uid, string Content)> LatestAsync(TenantId tenant, Guid ehrId, ObjectVersionId anyVersion)
    {
        SdtCompositionView view = (await host.SendAsync(
            new GetSdtCompositionQuery(tenant, ehrId, anyVersion.ObjectIdPart, null, new CompositionOutput.CanonicalJson()))).Value;
        return (view.Version.Uid.Value!, view.Version.IsDeleted ? Deleted : Content(view.Document!));
    }

    // The canonical JSON, without the root uid, of the payload committed alone to a fresh EHR of another tenant.
    private async Task<string> AloneAsync(SdtShape shape, string json)
    {
        TenantId tenant = host.NewTenant();
        await host.UploadAsync(tenant, CnfFixtures.TemplateXml(Template));
        Guid ehrId = await host.CreateEhrAsync(tenant);
        VersionView created = await CreateAsync(tenant, ehrId, shape, json);
        return (await LatestAsync(tenant, ehrId, created.Uid)).Content;
    }

    private static string Content(CompositionDocument document) =>
        CanonicalComparer.WithoutRootUid(CanonicalComparer.Typed(Encoding.UTF8.GetString(document.Content.Span))).ToJsonString();
}
