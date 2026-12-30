// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// One openEHR to FHIR conversion: walks a context's start model over one composition and writes the resources into
/// a collection Bundle. This part starts the walk: it finds the start archetype, applies the hierarchy split and
/// creates the top-level resources; the other parts run mappings, conditions and values.
/// </summary>
/// <remarks>
/// <para>
/// The walk is sequential and deterministic: mappings run in model order, openEHR matches in document order, and no
/// id is generated (ids come only from <see cref="ToFhirContext.ResourceIdProvider"/>). Every problem becomes an issue in
/// <see cref="Issues"/>; nothing throws except programmer errors and cancellation, which is checked before each
/// top-level resource.
/// </para>
/// <para>One instance per conversion; not thread-safe.</para>
/// </remarks>
internal sealed partial class ToFhirRun
{
    private static readonly ArchetypePath RootPath = ArchetypePath.Parse("/").Path!;
    private static readonly ArchetypePath ContentPath = ArchetypePath.Parse("content").Path!;
    private static readonly ArchetypePath ItemsPath = ArchetypePath.Parse("items").Path!;

    private readonly IDataTypeConverter _converter;
    private readonly ToFhirContext _context;
    private readonly FhirBundleBuilder _bundle;
    private readonly OpenEhrSelector _selector = new();
    private readonly SecurityPaths _security = new();
    private readonly RmSelection _root;
    private readonly string? _compositionUid;
    private readonly HashSet<(EffectiveModel Model, string Problem)> _reportedModelProblems = [];
    private readonly HashSet<(ResolvedContext Context, EffectiveModel Model, string Occurrence)> _enteredModels = [];
    private readonly Dictionary<(string Mapping, string Source), int> _invocations = [];
    private readonly int _maxDepth;
    private int _depth;
    private bool _depthReported;

    /// <param name="maxDepth">The deepest nesting of mapping frames (<see cref="FhirConnectLoadOptions.MaxDepth"/> of the load).</param>
    public ToFhirRun(Composition composition, IDataTypeConverter converter, ToFhirContext context, int maxDepth)
    {
        _converter = converter;
        _context = context;
        _maxDepth = maxDepth;
        _bundle = new FhirBundleBuilder(Issues);
        _root = PathReader.Select(composition, RootPath)[0];
        _compositionUid = composition.Uid?.Value;
    }

    /// <summary>Gets every issue of the conversion, in the order found; the writers and the Bundle builder add to it too.</summary>
    public IssueSink Issues { get; } = new();

    /// <summary>Runs the start model of <paramref name="context"/> and returns the Bundle.</summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public JsonObject Run(ResolvedContext context)
    {
        _security.Classify(context);
        RunStart(context);
        return _bundle.Build();
    }

    private void RunStart(ResolvedContext context)
    {
        var model = context.Start;
        if (model.Spec.Unidirectional == MappingDirection.FhirToOpenEhr)
        {
            ReportModel(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "the start model maps fhir->openehr only, so nothing is converted to FHIR");
            return;
        }

        if (model.Spec.FhirStructureDefinition is not { } structureDefinition)
        {
            ReportModel(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedConstruct, model, "the start model has no fhirConfig.structureDefinition, so no resource type is known");
            return;
        }

        var resourceType = structureDefinition[(structureDefinition.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
        foreach (var archetype in StartArchetypes(model))
        {
            var startBindings = OccurrenceBindings.None.Bind(archetype);
            if (!Holds(model.Preprocessor?.OpenEhrCondition, archetype, archetype, archetype, startBindings, model.Name, fhirPath: null))
            {
                continue;
            }

            // The start frame is registered like a slot entry, so a slot back to the start model at this occurrence is refused
            // before it can run the body a second time.
            var entry = (context, model, archetype.Path.Text);
            _enteredModels.Add(entry);
            try
            {
                if (resourceType == "Bundle")
                {
                    RunBundleStart(context, model, archetype, startBindings);
                }
                else if (!RunResourceStart(context, model, archetype, resourceType, startBindings))
                {
                    return;
                }
            }
            finally
            {
                _enteredModels.Remove(entry);
            }
        }
    }

    /// <summary>A Bundle start model (blood pressure): its <c>reference</c> mappings add the Bundle's entries.</summary>
    private void RunBundleStart(ResolvedContext context, EffectiveModel model, RmSelection archetype, OccurrenceBindings startBindings)
    {
        // Without split.fhir the hierarchy is the inbound side's and has nothing to apply here.
        if (model.Preprocessor?.Hierarchy is { Fhir: not null })
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "a hierarchy split on a Bundle start model is not applied; its reference mappings create the entries");
        }

        var bundle = new BundlePosition(_bundle, BundleSite.Bundle);
        ExecuteAll(model.Mappings, new MappingScope(context, archetype, archetype, bundle, bundle, startBindings, ModelIdentity(context, model)));
    }

    /// <summary>One top-level resource per hierarchy occurrence, or one for the archetype; false when the resource type is unknown (fatal).</summary>
    private bool RunResourceStart(ResolvedContext context, EffectiveModel model, RmSelection archetype, string resourceType, OccurrenceBindings startBindings)
    {
        var identityPath = ModelIdentity(context, model);
        foreach (var occurrence in SplitOccurrences(model, archetype, startBindings))
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            var occurrenceKey = (occurrence ?? archetype).Path.Text;
            var (logicalId, fullUrl) = IdentityFor(identityPath, occurrenceKey);
            var writer = _bundle.AddEngineEntry(resourceType, new FhirWriteOrigin($"model '{model.Name}'", model.Base.Location, model.Name, occurrenceKey), logicalId, fullUrl);
            if (writer is null)
            {
                return false;
            }

            var root = new WriterPosition(writer, writer.Root);
            var bindings = occurrence is null ? startBindings : startBindings.Bind(occurrence);
            ExecuteAll(model.Mappings, new MappingScope(context, archetype, archetype, root, root, bindings, identityPath));
        }

        return true;
    }

    /// <summary>
    /// The occurrences a <c>preprocessor.hierarchy</c> with <c>split.fhir.create: resource</c> selects below
    /// <paramref name="archetype"/>; a single null (no split) when the model has none, it declares no <c>split.fhir</c>
    /// (the inbound side's hierarchy of a bidirectional model, silently), it selects nothing, or it is not a resource
    /// split (reported).
    /// </summary>
    private IReadOnlyList<RmSelection?> SplitOccurrences(EffectiveModel model, RmSelection archetype, OccurrenceBindings bindings)
    {
        if (model.Preprocessor?.Hierarchy is not { Fhir: not null } hierarchy)
        {
            return [null];
        }

        if (hierarchy.Fhir is not { Path: null } split || !string.Equals(split.Create, "resource", StringComparison.OrdinalIgnoreCase)
            || hierarchy.With.Fhir is not (null or "$resource"))
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "only a hierarchy split with fhir '$resource' and split.fhir.create 'resource' (no path) is supported; the model is not split");
            return [null];
        }

        if (split.Unique.Count > 0)
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "split.fhir.unique is not supported; one resource is created per occurrence instead of per distinct value");
        }

        if (OpenEhrPathSpec.Parse(hierarchy.With.OpenEhr, out var error) is not { } spec)
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, model, $"the hierarchy openEHR path does not parse ({error}); the model is not split");
            return [null];
        }

        var occurrences = SelectFrom(spec, archetype, archetype, bindings, out var unresolved);
        if (unresolved is not null)
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, model, $"the hierarchy openEHR path names '{unresolved}', which the nodes it reaches do not have; the model is not split");
        }

        return occurrences.Count == 0 ? [null] : [.. occurrences];
    }

    /// <summary>The nodes of the start model's archetype: the composition itself, or content items (through sections) in document order.</summary>
    private List<RmSelection> StartArchetypes(EffectiveModel model)
    {
        var archetypeId = model.Spec.OpenEhrArchetype;
        if (_root.Node is Locatable { ArchetypeNodeId: var rootId } && rootId == archetypeId)
        {
            return [_root];
        }

        List<RmSelection> found = [];
        Stack<RmSelection> pending = [];
        var truncated = false;
        PushChildren(_root, ContentPath);
        while (pending.TryPop(out var child))
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            if (child.Node is Locatable locatable && locatable.ArchetypeNodeId == archetypeId)
            {
                found.Add(child);
            }

            if (child.Node is Section { Items.Count: > 0 })
            {
                if (child.Path.Segments.Length < _maxDepth)
                {
                    PushChildren(child, ItemsPath);
                }
                else if (!truncated)
                {
                    truncated = true;
                    Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, model.Name, model.Base.Location,
                        $"start discovery skips section contents past MaxDepth ({_maxDepth})", fhirPath: null, child.Path.Text);
                }
            }
        }

        if (found.Count == 0 && !truncated)
        {
            ReportModel(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, model, "the composition holds no node of the start model's archetype, so nothing is converted");
        }

        return found;

        void PushChildren(RmSelection parent, ArchetypePath attribute)
        {
            var children = PathReader.Select(parent, attribute);
            for (var i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>The caller's id and fullUrl for a top-level resource; a UUID id without a fullUrl gets <c>urn:uuid:</c>.</summary>
    private (string? LogicalId, string? FullUrl) IdentityFor(string? mappingName, string sourcePath)
    {
        if (mappingName is null || _context.ResourceIdProvider is not { } provider)
        {
            return (null, null);
        }

        var key = (mappingName, sourcePath);
        var ordinal = _invocations[key] = _invocations.GetValueOrDefault(key) + 1;
        var occurrenceKey = $"{sourcePath}#{ordinal.ToString(CultureInfo.InvariantCulture)}";
        if (provider(new ResourceIdRequest(_compositionUid, mappingName, occurrenceKey)) is not { } identity)
        {
            return (null, null);
        }

        var fullUrl = identity.FullUrl ?? (Guid.TryParseExact(identity.LogicalId, "D", out _) ? FhirBundleBuilder.UuidFullUrl(identity.LogicalId) : null);
        return (identity.LogicalId, fullUrl);
    }

    private string? ModelIdentity(ResolvedContext context, EffectiveModel model) => _context.ResourceIdProvider is null
        ? null : $"{Uri.EscapeDataString(context.Name)}/{Uri.EscapeDataString(model.Name)}/";

    private void ReportModelOnce(FhirConnectIssueSeverity severity, string code, EffectiveModel model, string message)
    {
        if (_reportedModelProblems.Add((model, message)) || Issues.Guard is not null)
        {
            ReportModel(severity, code, model, message);
        }
    }

    private void ReportModel(FhirConnectIssueSeverity severity, string code, EffectiveModel model, string message) =>
        Issues.Add(new FhirConnectIssue(severity, code, $"model '{model.Name}': {message}", model.Base.Location.File, model.Base.Location.Line, model.Base.Location.Column, string.Empty));
}
