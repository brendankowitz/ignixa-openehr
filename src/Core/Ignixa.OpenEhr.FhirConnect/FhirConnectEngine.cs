// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// Runs loaded FHIR Connect mappings (contract C-FC@1) in both directions. <see cref="ToFhir"/> maps a typed RM
/// composition to FHIR R4 resources in a collection Bundle; <see cref="ToOpenEhr(ResourceJsonNode, string, ConstructionContext)"/>
/// maps a FHIR R4 resource or Bundle to one composition of an operational template given to the engine. Every value goes
/// through the data-type converters (C-DT@1), and everything that is not carried is an issue. The semantics are listed in
/// the FHIR Connect feature matrix (docs/guides/fhir-connect-feature-matrix.md, "openEHR to FHIR engine (v0.1)" and the
/// FHIR → openEHR sections).
/// </summary>
/// <remarks>The engine keeps no state between calls, and the repository and its templates are immutable, so conversions may run concurrently.</remarks>
public sealed class FhirConnectEngine
{
    private readonly FhirConnectRepository _repository;
    private readonly IDataTypeConverter _converter;
    private readonly ReadOnlyDictionary<string, OperationalTemplate[]> _templates;
    private readonly ToOpenEhrSettings _settings;

    /// <summary>Creates an engine without operational templates: it maps to FHIR, and every FHIR → openEHR conversion fails with <c>template-not-found</c>.</summary>
    /// <param name="repository">The loaded mappings.</param>
    /// <param name="converter">The data-type converter; <see cref="DataTypeConverter"/> when null.</param>
    public FhirConnectEngine(FhirConnectRepository repository, IDataTypeConverter? converter = null)
        : this(repository, converter, [], null)
    {
    }

    /// <summary>Creates an engine that also maps FHIR to openEHR, into compositions of <paramref name="templates"/>.</summary>
    /// <param name="repository">The loaded mappings.</param>
    /// <param name="converter">The data-type converter; <see cref="DataTypeConverter"/> when null.</param>
    /// <param name="templates">
    /// The operational templates the caller authorizes, indexed by their exact (ordinal) <see cref="OperationalTemplate.TemplateId"/>.
    /// Two templates with one id are kept: a conversion to that id is then <c>ambiguous-template</c>, never the last one given.
    /// The collection is copied; the templates themselves are immutable.
    /// </param>
    /// <param name="settings">The FHIR → openEHR settings; <see cref="ToOpenEhrSettings.Default"/> when null.</param>
    /// <exception cref="ArgumentException"><paramref name="templates"/> holds a null template.</exception>
    public FhirConnectEngine(FhirConnectRepository repository, IDataTypeConverter? converter, IReadOnlyCollection<OperationalTemplate> templates, ToOpenEhrSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(templates);
        _repository = repository;
        _converter = converter ?? new DataTypeConverter();
        _settings = settings ?? ToOpenEhrSettings.Default;
        var index = new Dictionary<string, List<OperationalTemplate>>(StringComparer.Ordinal);
        foreach (var template in templates)
        {
            if (template is null)
            {
                throw new ArgumentException("The template collection holds a null template.", nameof(templates));
            }

            if (!index.TryGetValue(template.TemplateId, out var sameId))
            {
                index[template.TemplateId] = sameId = [];
            }

            sameId.Add(template);
        }

        _templates = new(index.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray(), StringComparer.Ordinal));
    }

    /// <summary>
    /// Maps <paramref name="composition"/> with the root context of <paramref name="templateId"/> to a FHIR R4 collection Bundle.
    /// </summary>
    /// <returns>
    /// The Bundle, possibly empty, with the worst fidelity and all issues. A per-value C-DT fatal (an
    /// <see cref="Fidelity.Unmapped"/> conversion) or a writer refusal of a converted value or primitive constant
    /// is reported as a positioned warning without the clinical value. Fidelity is <see cref="Fidelity.Unmapped"/>;
    /// other values are still mapped. Only an engine-level fatal, such as failure to resolve the root context,
    /// makes the returned result's <see cref="FhirConnectResult{T}.Value"/> null.
    /// </returns>
    /// <exception cref="OperationCanceledException"><see cref="ToFhirContext.CancellationToken"/> was cancelled.</exception>
    public FhirConnectResult<JsonObject> ToFhir(Composition composition, string templateId, ToFhirContext context)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(templateId);
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();

        if (context.ConversionOptions.FhirVersion != FhirVersion.R4)
        {
            var issue = new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFhirVersion,
                "The openEHR to FHIR engine requires R4 conversion options.", string.Empty, 0, 0, string.Empty);
            return new FhirConnectResult<JsonObject>(null, Fidelity.Unmapped, [issue]);
        }

        var run = new ToFhirRun(composition, _converter, context, _repository.MaxDepth);
        JsonObject? bundle = null;
        if (_repository.TryGetRootContextByTemplateId(templateId, out var resolved, out var ambiguity))
        {
            bundle = run.Run(resolved);
        }
        else
        {
            run.Issues.Add(ambiguity ?? new FhirConnectIssue(
                FhirConnectIssueSeverity.Fatal,
                FhirConnectIssueCodes.TemplateNotFound,
                $"no root context maps the template id '{MessageText.Excerpt(templateId)}'",
                string.Empty,
                0,
                0,
                string.Empty));
        }

        FhirConnectIssue[] issues = [.. run.Issues];
        var fatal = issues.Any(issue => issue.Severity == FhirConnectIssueSeverity.Fatal);
        var fidelity = fatal || run.HasUnmappedValue || issues.Any(issue => issue.Code is FhirConnectIssueCodes.ResourceWithheld
            or FhirConnectIssueCodes.UnresolvedReference or FhirConnectIssueCodes.IncompleteExtension or FhirConnectIssueCodes.FhirDepthLimit) ? Fidelity.Unmapped
            : issues.Length > 0 ? Fidelity.Lossy
            : Fidelity.Lossless;
        return new FhirConnectResult<JsonObject>(fatal ? null : bundle, fidelity, issues);
    }

    /// <summary>
    /// Maps <paramref name="source"/>, a FHIR R4 resource or Bundle, with the root context and the operational template of
    /// <paramref name="templateId"/> to one composition (C-FC@1); the same as
    /// <see cref="ToOpenEhr(ResourceJsonNode, string, ConstructionContext, CancellationToken)"/> without cancellation.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public FhirConnectResult<Composition> ToOpenEhr(ResourceJsonNode source, string templateId, ConstructionContext context) =>
        ToOpenEhr(source, templateId, context, CancellationToken.None);

    /// <summary>
    /// Maps <paramref name="source"/>, a FHIR R4 resource or Bundle, with the root context and the operational template of
    /// <paramref name="templateId"/> to one composition (C-FC@1). The tree is measured as given: a node the caller parsed
    /// lazily is expanded when measured, so bounding the parse of untrusted text is the caller's responsibility; a host
    /// serving untrusted requests uses <see cref="ToOpenEhr(ReadOnlyMemory{byte}, FhirVersion?, string, ConstructionContext, CancellationToken)"/>.
    /// </summary>
    /// <param name="source">The source; it must be tagged <see cref="FhirVersion.R4"/> (an untagged node is not assumed to be R4). It is never changed.</param>
    /// <param name="templateId">Selects both the root context and the operational template, ordinally.</param>
    /// <param name="context">
    /// The caller's composition metadata. Its <see cref="ConstructionContext.TemplateId"/> must equal <paramref name="templateId"/>
    /// ordinally. A mapped value of a construction-context field wins over the caller's; nothing implicit (locale, time or
    /// identifier) is added.
    /// </param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>
    /// The composition with the worst fidelity and every issue. A value that cannot be converted or written is omitted with
    /// a positioned, value-free issue and <see cref="Fidelity.Unmapped"/>; other values are still mapped. The value is null
    /// exactly when an engine-level issue is fatal: an unknown or ambiguous root context or template, a mismatched
    /// <see cref="ConstructionContext.TemplateId"/>, a source not tagged R4, a start model without a FHIR resource type, or a
    /// composition that the builder or template validation rejects (no composition is returned then, even when some values
    /// were good).
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public FhirConnectResult<Composition> ToOpenEhr(ResourceJsonNode source, string templateId, ConstructionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ToOpenEhr(() => FhirSourceReader.Read(source, cancellationToken, new SourceProtection(_settings.CarriedSecurityLabels)), templateId, context, cancellationToken);
    }

    /// <summary>
    /// Maps a source supplied as raw UTF-8 JSON, as a host receives it (the raw ingress of C-FC@1, used by
    /// <c>$toopenehr</c>): before any DOM is built, one forward <see cref="Utf8JsonReader"/> pass checks the raw size,
    /// the compact size, the nesting and the number of JSON values against the per-call source limits, so input past a
    /// limit is refused without allocating for it. Otherwise as <see cref="ToOpenEhr(ResourceJsonNode, string, ConstructionContext, CancellationToken)"/>.
    /// </summary>
    /// <param name="utf8Json">One JSON value; only whitespace may follow it. Keep the memory unchanged until the call returns.</param>
    /// <param name="fhirVersion">The release the caller asserts; only <see cref="FhirVersion.R4"/> is read.</param>
    /// <param name="templateId">Selects both the root context and the operational template, ordinally.</param>
    /// <param name="context">The caller's composition metadata; its template id must equal <paramref name="templateId"/>.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public FhirConnectResult<Composition> ToOpenEhr(ReadOnlyMemory<byte> utf8Json, FhirVersion? fhirVersion, string templateId, ConstructionContext context, CancellationToken cancellationToken = default) =>
        ToOpenEhr(() => FhirSourceReader.Read(utf8Json, fhirVersion, cancellationToken, new SourceProtection(_settings.CarriedSecurityLabels)), templateId, context, cancellationToken);

    /// <summary>
    /// Maps a source supplied as a <see cref="JsonElement"/>: its raw UTF-8 is measured and read as
    /// <see cref="ToOpenEhr(ReadOnlyMemory{byte}, FhirVersion?, string, ConstructionContext, CancellationToken)"/> reads raw input.
    /// Only the element's own bytes are measured, not the <see cref="JsonDocument"/> that holds it: the caller parsed
    /// that document, so bounding its size, depth and value count is the caller's responsibility. A host serving
    /// untrusted requests passes the request body to the <see cref="ReadOnlyMemory{T}"/> overload instead.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="json"/> is the default (undefined) element.</exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public FhirConnectResult<Composition> ToOpenEhr(JsonElement json, FhirVersion? fhirVersion, string templateId, ConstructionContext context, CancellationToken cancellationToken = default)
    {
        if (json.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The JSON element has no value.", nameof(json));
        }

        return ToOpenEhr(() => FhirSourceReader.Read(json, fhirVersion, cancellationToken, new SourceProtection(_settings.CarriedSecurityLabels)), templateId, context, cancellationToken);
    }

    private FhirConnectResult<Composition> ToOpenEhr(Func<FhirSource> read, string templateId, ConstructionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        // Checked before the source is read: none of them depends on it, and a refused call reads nothing. No message
        // quotes the template id.
        List<FhirConnectIssue> fatals = [];
        if (!string.Equals(context.TemplateId, templateId, StringComparison.Ordinal))
        {
            fatals.Add(Fatal(FhirConnectIssueCodes.InvalidValue, "the construction context names another template than the conversion, so nothing is converted"));
        }

        var contexts = _repository.FindRootContextsByTemplateId(templateId);
        if (contexts.Count != 1)
        {
            fatals.Add(contexts.Count == 0
                ? Fatal(FhirConnectIssueCodes.TemplateNotFound, "no root context maps the template id, so nothing is converted")
                : contexts[0].File.Fatal(FhirConnectIssueCodes.AmbiguousTemplate, "/context/template/id",
                    $"the template id is mapped by {contexts.Count} root contexts, so none is chosen and nothing is converted"));
        }

        var templates = _templates.GetValueOrDefault(templateId) ?? [];
        if (templates.Length != 1)
        {
            fatals.Add(templates.Length == 0
                ? Fatal(FhirConnectIssueCodes.TemplateNotFound, "no operational template with the template id was given to the engine, so nothing is converted")
                : Fatal(FhirConnectIssueCodes.AmbiguousTemplate, $"{templates.Length} operational templates given to the engine have the template id, so none is chosen and nothing is converted"));
        }

        if (fatals.Count > 0)
        {
            return new FhirConnectResult<Composition>(null, Fidelity.Unmapped, fatals);
        }

        var source = read();
        Composition? composition = null;
        if (!source.HasFatal)
        {
            var run = new ToOpenEhrRun(source, templates[0], _converter, _settings.ConversionOptions, _repository.MaxDepth, cancellationToken);
            composition = run.Run(contexts[0], context);
        }

        var root = source.AdmittedRoot();
        return new FhirConnectResult<Composition>(source.HasFatal ? null : composition, source.Fidelity, source.Issues)
        {
            SourceRoot = root,
            Subject = root is null ? null : source.EstablishedSubject,
        };
    }

    // The call's own fatals: the arguments and the engine's mappings and templates, never the source (F130).
    private static FhirConnectIssue Fatal(string code, string message) =>
        new(FhirConnectIssueSeverity.Fatal, code, message, string.Empty, 0, 0, string.Empty) { Category = FhirConnectIssueCategory.Configuration };
}
