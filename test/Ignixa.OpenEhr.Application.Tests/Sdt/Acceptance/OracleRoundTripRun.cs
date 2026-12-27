// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Commits every accepted EHRbase fixture, FLAT and STRUCTURED, through the mediator into a fresh EHR and reads it back in
/// all four representations, once for the class: stack A's cases in a tenant holding the stack A primary uploads, stack
/// C's in a tenant holding exactly the variant OPTs they name. Each create and read that fails is recorded, by case and
/// step, rather than thrown, so one test reports every failure; a refused create is kept apart, with its problem.
/// </summary>
public sealed class OracleRoundTripRun : IAsyncLifetime
{
    private static readonly string[] Outputs = ["json", "xml", "flat", "structured"];

    private readonly List<OracleRoundTrip> _roundTrips = [];
    private readonly List<string> _failures = [];
    private readonly List<(OracleCompositionCase Case, SdtShape Shape, string Problem)> _createRefusals = [];

    public OracleRoundTripRun()
    {
        Host = new SdtAcceptanceHost();
    }

    public SdtAcceptanceHost Host { get; }

    public IReadOnlyList<OracleRoundTrip> RoundTrips => _roundTrips;

    /// <summary>Gets each fixture whose create the server refused, with the problem.</summary>
    public IReadOnlyList<(OracleCompositionCase Case, SdtShape Shape, string Problem)> CreateRefusals => _createRefusals;

    /// <summary>Gets one line per other failed step: the case, the format, the step and the problem.</summary>
    public IReadOnlyList<string> Failures => _failures;

    public TimeSpan Elapsed { get; private set; }

    public async Task InitializeAsync()
    {
        var clock = Stopwatch.StartNew();
        foreach ((string stack, IReadOnlyList<string> templates) in (IEnumerable<(string, IReadOnlyList<string>)>)
            [(OracleCompositionCases.StackA, OracleCompositionCases.PrimaryTemplates()), (OracleCompositionCases.StackC, OracleCompositionCases.VariantTemplates())])
        {
            TenantId tenant = Host.NewTenant();
            foreach (string template in templates)
            {
                await Host.UploadAsync(tenant, CnfFixtures.TemplateXml(template));
            }

            foreach (OracleCompositionCase oracleCase in OracleCompositionCases.Accepted(stack))
            {
                foreach (SdtShape shape in (SdtShape[])[SdtShape.Flat, SdtShape.Structured])
                {
                    if (await RoundTripAsync(tenant, oracleCase, shape) is { } roundTrip)
                    {
                        _roundTrips.Add(roundTrip);
                    }
                }
            }
        }

        Elapsed = clock.Elapsed;
    }

    public Task DisposeAsync()
    {
        Host.Dispose();
        return Task.CompletedTask;
    }

    private static CompositionOutput Output(string name) => name switch
    {
        "json" => new CompositionOutput.CanonicalJson(),
        "xml" => new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2),
        "flat" => new CompositionOutput.Flat(),
        _ => new CompositionOutput.Structured(),
    };

    private async Task<OracleRoundTrip?> RoundTripAsync(TenantId tenant, OracleCompositionCase oracleCase, SdtShape shape)
    {
        string label = $"{oracleCase} {shape}";
        string wire = shape == SdtShape.Flat ? oracleCase.FlatJson : oracleCase.StructuredJson;
        Guid ehrId = await Host.CreateEhrAsync(tenant);
        OpenEhrResult<FormattedCompositionView> created = await CreateAsync(tenant, ehrId, oracleCase.TemplateId, shape, Encoding.UTF8.GetBytes(wire));
        if (!created.IsSuccess)
        {
            _createRefusals.Add((oracleCase, shape, Describe(created.Problem)));
            return null;
        }

        string versionUid = created.Value.Version.Uid.Value!;
        var documents = new Dictionary<string, CompositionDocument>(StringComparer.Ordinal);
        var readWarnings = new Dictionary<string, ImmutableArray<SdtWarningCount>>(StringComparer.Ordinal);
        foreach (string output in Outputs)
        {
            OpenEhrResult<SdtCompositionView> read = await Host.SendAsync(new GetSdtCompositionQuery(tenant, ehrId, versionUid, null, Output(output)));
            if (!read.IsSuccess || read.Value.Document is null)
            {
                _failures.Add($"{label}: read {output} {(read.IsSuccess ? "without a document" : Describe(read.Problem))}");
                return null;
            }

            documents[output] = read.Value.Document;
            readWarnings[output] = read.Value.Warnings;
        }

        JsonObject? flatReread = await RereadAsync(tenant, ehrId, oracleCase.TemplateId, SdtShape.Flat, documents["flat"], label);
        JsonObject? structuredReread = await RereadAsync(tenant, ehrId, oracleCase.TemplateId, SdtShape.Structured, documents["structured"], label);
        if (flatReread is null || structuredReread is null)
        {
            return null;
        }

        OpenEhrResult<WebTemplateDocument> webTemplate = await Host.SendAsync(new GetWebTemplateQuery(tenant, oracleCase.TemplateId));
        JsonObject ours = CanonicalComparer.Typed(Text(documents["json"]));
        JsonObject oracle = CanonicalComparer.Typed(oracleCase.CanonicalJson);
        return new OracleRoundTrip
        {
            Case = oracleCase,
            Shape = shape,
            WireFields = OracleWireField.Of(JsonNode.Parse(wire, documentOptions: new JsonDocumentOptions { MaxDepth = 512 })!, shape),
            CreateWarnings = created.Value.Warnings,
            WebTemplateWarnings = webTemplate.Value.Warnings,
            ReadWarnings = readWarnings,
            VersionUid = versionUid,
            Ours = ours,
            Oracle = oracle,
            Differences = CanonicalComparer.Diff(ours, oracle),
            OursFromXml = JsonNode.Parse(OpenEhrJson.Serialize(OpenEhrXml.Deserialize(Text(documents["xml"]), "COMPOSITION")))!.AsObject(),
            FlatReread = flatReread,
            StructuredReread = structuredReread,
        };
    }

    // Commits a FLAT or STRUCTURED answer, unchanged, as a new composition of the same EHR and reads it back as canonical JSON.
    private async Task<JsonObject?> RereadAsync(TenantId tenant, Guid ehrId, string templateId, SdtShape shape, CompositionDocument document, string label)
    {
        OpenEhrResult<FormattedCompositionView> created = await CreateAsync(tenant, ehrId, templateId, shape, document.Content);
        if (!created.IsSuccess)
        {
            _failures.Add($"{label}: re-create from the {shape} answer {Describe(created.Problem)}");
            return null;
        }

        OpenEhrResult<SdtCompositionView> read = await Host.SendAsync(
            new GetSdtCompositionQuery(tenant, ehrId, created.Value.Version.Uid.Value!, null, new CompositionOutput.CanonicalJson()));
        return CanonicalComparer.Typed(Text(read.Value.Document!));
    }

    private Task<OpenEhrResult<FormattedCompositionView>> CreateAsync(TenantId tenant, Guid ehrId, string templateId, SdtShape shape, ReadOnlyMemory<byte> body) =>
        Host.SendAsync(new CreateFormattedCompositionCommand(tenant, ehrId, new SdtBody(templateId, shape, body), AuditInput.Empty, new CompositionOutput.None()));

    /// <summary>The problem with its errors, which name paths and rules, never values.</summary>
    public static string Describe(OpenEhrProblem problem) => problem switch
    {
        OpenEhrProblem.Invalid invalid => "Invalid: " + string.Join(" | ", invalid.Errors),
        OpenEhrProblem.Unprocessable unprocessable => "Unprocessable: " + string.Join(" | ", unprocessable.Errors),
        _ => problem.ToString(),
    };

    private static string Text(CompositionDocument document) => Encoding.UTF8.GetString(document.Content.Span);
}
