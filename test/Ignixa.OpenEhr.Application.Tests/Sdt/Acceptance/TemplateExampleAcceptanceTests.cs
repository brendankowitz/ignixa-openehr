// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Acceptance (guards): every CNF <c>valid_templates</c> OPT, which includes every stack A primary upload and stack C
/// variant of the EHRbase captures, uploaded through the mediator to a tenant of its own, answers its web template, and
/// its required input example in all four representations; each representation, posted unchanged (canonical JSON and XML
/// through the canonical create, FLAT and STRUCTURED through the formatted create), commits. A template without a
/// committable example is refused identically in every representation, with exactly the refusal the Sdt example corpus
/// pins for it (<c>TemplateExampleCorpusTests.Refusals</c> in Ignixa.OpenEhr.Sdt.Tests): the server's own validation of
/// the example and its disposable create plan refuses no other CNF template.
/// </summary>
public sealed class TemplateExampleAcceptanceTests(SdtAcceptanceHost host) : IClassFixture<SdtAcceptanceHost>
{
    private static readonly string[] Forms = ["json", "xml", "flat", "structured"];

    /// <summary>The templates without a committable example, with the Invalid error every representation answers.</summary>
    private static readonly Dictionary<string, string> Refusals = new(StringComparer.Ordinal)
    {
        // Pinned by the Sdt example corpus: missing-required, unsatisfiable-constraint and unsupported-template.
        ["valid_templates/removed_optional_elements/minimal_action_removed_language.opt"] =
            "The template's example cannot be constructed: a field the template requires has no value. (missing-required)",
        ["valid_templates/validation/cardinality_of_section.opt"] =
            "The template's example cannot be constructed: a required value or count cannot satisfy the template. (unsatisfiable-constraint)",
        ["valid_templates/validation/clinical_content_validation.opt"] =
            "The template's example cannot be constructed: the template has a route or a constraint no example can meet. (unsupported-template)",
    };

    public static TheoryData<string> Templates() => CnfFixtures.ValidTemplateNames;

    [Fact]
    public void GivenTheOracleUploads_WhenListed_ThenEveryOneIsAValidCnfTemplateThatThisSuiteProvisions()
    {
        CnfFixtures.ValidTemplates.Count.ShouldBe(32);
        OracleCompositionCases.PrimaryTemplates().ShouldBeSubsetOf(CnfFixtures.ValidTemplates);
        OracleCompositionCases.VariantTemplates().ShouldBeSubsetOf(CnfFixtures.ValidTemplates);
        Refusals.Keys.ShouldBeSubsetOf(CnfFixtures.ValidTemplates);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public async Task GivenACnfTemplateUploadedToATenant_WhenItsWebTemplateIsRequested_ThenItIsAnsweredForItsTemplateId(string template)
    {
        TenantId tenant = host.NewTenant();
        TemplateView uploaded = await host.UploadAsync(tenant, CnfFixtures.TemplateXml(template));

        OpenEhrResult<WebTemplateDocument> webTemplate = await host.SendAsync(new GetWebTemplateQuery(tenant, uploaded.TemplateId));

        webTemplate.IsSuccess.ShouldBeTrue(webTemplate.ToString());
        webTemplate.Value.MediaType.ShouldBe("application/openehr.wt+json");
        using JsonDocument document = JsonDocument.Parse(webTemplate.Value.Content);
        document.RootElement.GetProperty("templateId").GetString().ShouldBe(uploaded.TemplateId);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public async Task GivenACnfTemplate_WhenItsExampleIsRequestedInEachRepresentationAndPostedUnchanged_ThenEachCommitsOrAllArePinnedRefusals(string template)
    {
        TenantId tenant = host.NewTenant();
        string templateId = (await host.UploadAsync(tenant, CnfFixtures.TemplateXml(template))).TemplateId;
        WebTemplateDocument webTemplate = (await host.SendAsync(new GetWebTemplateQuery(tenant, templateId))).Value;
        Guid ehrId = await host.CreateEhrAsync(tenant);

        foreach (string form in Forms)
        {
            OpenEhrResult<TemplateExampleDocument> example = await host.SendAsync(new GetTemplateExampleQuery(tenant, templateId, "input", "required", Output(form)));
            if (Refusals.TryGetValue(template, out string? refusal))
            {
                example.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(form).Errors.ShouldBe([refusal], form);
                continue;
            }

            example.IsSuccess.ShouldBeTrue($"{form}: {(example.IsSuccess ? null : OracleRoundTripRun.Describe(example.Problem))}");
            example.Value.Document.MediaType.ShouldBe(Output(form).MediaType);
            foreach (SdtWarningCount generated in webTemplate.Warnings)
            {
                example.Value.Warnings.Single(w => w.Code == generated.Code).Count.ShouldBeGreaterThanOrEqualTo(generated.Count, form);
            }

            OpenEhrResult<VersionView> committed = await PostAsync(tenant, ehrId, templateId, form, example.Value.Document);
            committed.IsSuccess.ShouldBeTrue($"{form}: {(committed.IsSuccess ? null : OracleRoundTripRun.Describe(committed.Problem))}");
        }
    }

    internal static CompositionOutput Output(string form) => form switch
    {
        "json" => new CompositionOutput.CanonicalJson(),
        "xml" => new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2),
        "flat" => new CompositionOutput.Flat(),
        _ => new CompositionOutput.Structured(),
    };

    /// <summary>Posts <paramref name="document"/> unchanged: canonical JSON and XML through the canonical create, FLAT and STRUCTURED through the formatted create.</summary>
    internal static async Task<OpenEhrResult<VersionView>> PostAsync(SdtAcceptanceHost host, TenantId tenant, Guid ehrId, string templateId, string form, CompositionDocument document)
    {
        string text = Encoding.UTF8.GetString(document.Content.Span);
        if (form is "json" or "xml")
        {
            var composition = (Composition)(form == "json" ? OpenEhrJson.Deserialize(text, "COMPOSITION") : OpenEhrXml.Deserialize(text, "COMPOSITION"));
            return await host.SendAsync(new CreateCompositionCommand(tenant, ehrId, composition, AuditInput.Empty));
        }

        var body = new SdtBody(templateId, form == "flat" ? SdtShape.Flat : SdtShape.Structured, document.Content);
        OpenEhrResult<FormattedCompositionView> created = await host.SendAsync(
            new CreateFormattedCompositionCommand(tenant, ehrId, body, AuditInput.Empty, new CompositionOutput.None()));
        return created.Map(view => view.Version);
    }

    private Task<OpenEhrResult<VersionView>> PostAsync(TenantId tenant, Guid ehrId, string templateId, string form, CompositionDocument document) =>
        PostAsync(host, tenant, ehrId, templateId, form, document);
}
