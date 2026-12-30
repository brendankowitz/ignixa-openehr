// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// One FHIR → openEHR conversion: walks a context's start model over one admitted source (<see cref="FhirSource"/>),
/// stages the converted values in an <see cref="OpenEhrWritePlan"/> and builds and validates one composition. This part
/// selects the start resources and the start site, enters models (start and slots) with their preprocessor, and builds;
/// the other parts run mappings, conditions, values and event times.
/// </summary>
/// <remarks>
/// <para>
/// The walk is sequential and deterministic: mappings run in model order and FHIR matches in source order; no time,
/// locale or identifier is invented. Every problem is a positioned, value-free issue of the source's diagnostics;
/// nothing throws except programmer errors and cancellation. Frames (<see cref="InboundFrame"/>) are immutable and passed
/// down, so no mapping sees another's "current" occurrence.
/// </para>
/// <para>
/// Each FHIR match that drives an openEHR repetition enters one <see cref="OpenEhrScope"/> frame: a start resource, a
/// hierarchy occurrence, and a match of a mapping whose own target node repeats (see <c>Drive</c>). A match whose target
/// is a singleton, or a node an enclosing frame already drives (or drives below), re-enters the existing occurrence.
/// </para>
/// <para>One instance per conversion; not thread-safe. It keeps no state once the call returns.</para>
/// </remarks>
internal sealed partial class ToOpenEhrRun
{
    private const string StartRead = "start";

    private static readonly ArchetypePath CompositionRoot = ArchetypePath.Parse("/").Path!;

    private readonly FhirSource _source;
    private readonly OperationalTemplate _template;
    private readonly OpenEhrWritePlan _plan;
    private readonly IDataTypeConverter _converter;
    private readonly ConversionOptions _options;
    private readonly int _maxDepth;
    private readonly CancellationToken _cancellationToken;
    private readonly HashSet<(ResolvedContext Context, EffectiveModel Model, string OpenEhr, string Source)> _enteredModels = [];
    private readonly HashSet<(string File, int Line, int Column, string Problem)> _reportedOnce = [];

    // The source resource of every frame entered (start, hierarchy, mapping), by scope identity: the resource whose
    // occurrence drives what the frame owns, as opposed to $resource, the resource generating the model.
    private readonly Dictionary<string, SourceElement> _frameSources = new(StringComparer.Ordinal);
    private int _depth;

    /// <param name="maxDepth">The deepest nesting of mapping frames (<see cref="FhirConnectLoadOptions.MaxDepth"/> of the load, at most 64).</param>
    public ToOpenEhrRun(FhirSource source, OperationalTemplate template, IDataTypeConverter converter, ConversionOptions options, int maxDepth, CancellationToken cancellationToken)
    {
        _source = source;
        _template = template;
        _plan = new OpenEhrWritePlan(template, source.Diagnostics);
        _converter = converter;
        _options = options;
        _maxDepth = Math.Min(maxDepth, SourceLimits.MaxDepth);
        _cancellationToken = cancellationToken;
    }

    private SourceDiagnostics Diagnostics => _source.Diagnostics;

    /// <summary>Maps the source with the start model of <paramref name="context"/> and builds the composition.</summary>
    /// <returns>The validated composition, or null when an issue is fatal.</returns>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public Composition? Run(ResolvedContext context, ConstructionContext caller)
    {
        var model = context.Start;
        if (StartType(model) is not { } type)
        {
            return null;
        }

        if (model.Spec.Unidirectional == MappingDirection.OpenEhrToFhir)
        {
            ReportModel(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "the start model maps openehr->fhir only, so no source is converted");
        }
        else if (!_source.IsRefused)
        {
            // A source refused as a whole (mixed subjects, a size or depth limit) is not walked at all: no mapping, not
            // even one that reads nothing or writes a constant, runs over it, so only the caller's metadata is built.
            RunStart(context, model, type);
        }

        _cancellationToken.ThrowIfCancellationRequested();
        CompleteEvents();
        if (Diagnostics.HasFatal)
        {
            return null;
        }

        ReportPartyFallbacks(caller);
        ReportCoverage();
        return _plan.Build(caller, _cancellationToken);
    }

    /// <summary>
    /// The FHIR resource type the start model reads (the last segment of its <c>fhirConfig.structureDefinition</c>): a
    /// concrete R4 resource type, or <c>Bundle</c>. Without one nothing can be selected, which is fatal.
    /// </summary>
    private string? StartType(EffectiveModel model)
    {
        var type = model.Spec.FhirStructureDefinition is { } definition ? definition[(definition.LastIndexOf('/', StringComparison.Ordinal) + 1)..] : null;
        if (type is not null && R4Schema.IsConcreteResource(type))
        {
            return type;
        }

        ReportModel(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedConstruct, model, type is null
            ? "the start model has no fhirConfig.structureDefinition, so no source resource type is known"
            : "the start model's fhirConfig.structureDefinition is not a concrete FHIR R4 resource type, so no source resource can be selected");
        return null;
    }

    /// <summary>
    /// Runs the start model once per start resource: the source Bundle (real, or the virtual one around a bare resource)
    /// for a Bundle start, otherwise each read entry of the start type in wire order, each its own start frame driving the
    /// start site, so separate reports get separate occurrences and share singletons only where their values agree.
    /// </summary>
    private void RunStart(ResolvedContext context, EffectiveModel model, string type)
    {
        var origin = ModelOrigin(model);
        if (StartSite(model, origin) is not { } archetype || _plan.Resolve(archetype, origin) is not { } site)
        {
            return;
        }

        IReadOnlyList<SourceResource> starts = type == "Bundle" ? [_source.Root.Owner] : [.. _source.Entries.Where(entry => entry.ResourceType == type)];
        for (var i = 0; i < starts.Count; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (_source.WorkSpent)
            {
                return;
            }

            var start = starts[i];
            if (Withheld(start.Element, origin))
            {
                continue;
            }
            var scope = type == "Bundle" ? OpenEhrScope.Root : OpenEhrScope.Root.Enter(site, StartRead, i);
            var frame = new InboundFrame(context, model, archetype, archetype, start.Element, start.Element, ReferenceTrail.Empty.Enter(start), scope, NestedRootStart: false);
            if (!ReferenceEquals(scope, OpenEhrScope.Root))
            {
                // Only a frame that drives an occurrence owns it. The synthetic root of a Bundle start drives nothing, so
                // an event no frame drives is owned by the resource its first value was read from, never the Bundle.
                _frameSources[scope.Identity] = start.Element;
            }

            // The start frame is registered like a slot entry, so a slot back to the start model here is refused.
            var entry = (context, model, archetype.Text, start.Element.Element.Location);
            _enteredModels.Add(entry);
            try
            {
                RunModel(frame, origin);
            }
            finally
            {
                _enteredModels.Remove(entry);
            }
        }
    }

    /// <summary>
    /// The site of the start model's archetype in the template (its <c>spec.openEhrConfig.archetype</c>): the composition
    /// itself, or the one filled archetype root with that id. None or several are reported and nothing is converted; a
    /// first site is never guessed.
    /// </summary>
    private ArchetypePath? StartSite(EffectiveModel model, SourceReadOrigin origin)
    {
        var archetypeId = model.Spec.OpenEhrArchetype;
        if (string.Equals(archetypeId, _template.Definition.ArchetypeId, StringComparison.Ordinal))
        {
            return CompositionRoot;
        }

        // The template is the caller's, already parsed within the template parser's own bounds, so the search is linear
        // in what the caller holds; it charges nothing to the source's budgets.
        List<string> sites = [];
        if (archetypeId is not null)
        {
            FindSites(_template.Definition, string.Empty);
        }

        if (sites.Count == 1 && ArchetypePath.TryParse(sites[0], out var site))
        {
            return site;
        }

        ReportModel(FhirConnectIssueSeverity.Warning, sites.Count > 1 ? FhirConnectIssueCodes.UnsupportedConstruct : FhirConnectIssueCodes.UnresolvedPath, model,
            sites.Count == 0 ? "the template holds no node of the start model's archetype, so no source is converted"
            : "the template holds several nodes of the start model's archetype and none is chosen, so no source is converted");
        return null;

        // Depth first, in document order.
        void FindSites(CObject node, string path)
        {
            foreach (var attribute in node.Children)
            {
                foreach (var child in attribute.Children)
                {
                    if (child is ArchetypeSlot or ArchetypeInternalRef)
                    {
                        continue;
                    }

                    var id = child is CArchetypeRoot root ? root.ArchetypeId : child.NodeId;
                    var childPath = $"{path}/{attribute.RmAttributeName}{(string.IsNullOrEmpty(id) ? string.Empty : $"[{id}]")}";
                    if (child is CArchetypeRoot { ArchetypeId: var rootId } && rootId == archetypeId)
                    {
                        sites.Add(childPath);
                    }

                    FindSites(child, childPath);
                }
            }
        }
    }

    /// <summary>
    /// Runs a model entered at <paramref name="frame"/> (a start resource or a slot): its <c>preprocessor.fhirCondition</c>
    /// filters the entered resource, and its hierarchy anchors one occurrence per hierarchy match before its mappings run.
    /// </summary>
    private void RunModel(InboundFrame frame, SourceReadOrigin origin)
    {
        var model = frame.Model;
        if (model.Preprocessor?.FhirCondition is { } condition
            && !Holds(condition, new SourceMatch(frame.FhirRoot, frame.Trail), frame, frame.FhirRoot, origin))
        {
            return;
        }

        foreach (var anchored in Anchors(frame, origin))
        {
            if (_source.WorkSpent)
            {
                return;
            }

            ExecuteAll(model.Mappings, anchored);
        }
    }

    /// <summary>
    /// The frames a model's <c>preprocessor.hierarchy</c> anchors: one per match of its FHIR path (default
    /// <c>$resource</c>), each driving the deepest repeating node of its openEHR path that no enclosing frame drives yet
    /// (one clinical event per source driving the split; inside a slot whose event is already driven, the existing one).
    /// Resource splitting on the FHIR side is not an instruction to create more resources inbound. A selector that matches
    /// nothing anchors nothing, so the model's mappings do not run; a hierarchy whose openEHR path cannot be resolved
    /// (reported) refuses the model rather than flattening it. An openEHR-side split (<c>split.openehr</c>) is not
    /// supported: it is reported, and the anchoring by <c>hierarchy.with</c> still applies.
    /// </summary>
    private IReadOnlyList<InboundFrame> Anchors(InboundFrame frame, SourceReadOrigin origin)
    {
        if (frame.Model.Preprocessor?.Hierarchy is not { With.OpenEhr: { } openEhr } hierarchy)
        {
            return [frame];
        }

        if (hierarchy.OpenEhr is not null)
        {
            ReportModelOnce(frame.Model, FhirConnectIssueCodes.UnsupportedConstruct, "preprocessor.hierarchy.split.openehr is not supported and is not applied; the hierarchy's anchoring still is");
        }

        if (Compose(openEhr, frame, origin) is not { } path || _plan.Resolve(path, origin with { OpenEhrPath = path.Text }) is not { } target)
        {
            return [];
        }

        var fhirPath = hierarchy.With.Fhir ?? "$resource";
        if (ReadForDispatch(fhirPath, frame, origin, out _) is not { } matches)
        {
            return [];
        }

        var anchor = AnchorOf(target, frame.Scope, origin);
        var read = ReadIdentity(origin, fhirPath, frame);
        List<InboundFrame> frames = [];
        for (var i = 0; i < matches.Count; i++)
        {
            var scope = anchor is null ? frame.Scope : frame.Scope.Enter(anchor, read, i);
            if (anchor is not null)
            {
                _frameSources[scope.Identity] = SourceOf(matches[i].Element);
            }
            frames.Add(frame with { FhirRoot = matches[i].Element, Trail = matches[i].Trail, Scope = scope });
        }

        return frames;
    }

    // The deepest repeating node on the target's route, unless an enclosing frame already drives it or a node below it.
    private OpenEhrTarget? AnchorOf(OpenEhrTarget target, OpenEhrScope scope, SourceReadOrigin origin)
    {
        for (var i = target.Steps.Length - 1; i >= 0; i--)
        {
            if (target.Steps[i].Repeatable)
            {
                return scope.Covers([.. target.Steps.Take(i + 1)]) ? null : Prefix(target.Path, i + 1) is { } prefix ? _plan.Resolve(prefix, origin) : null;
            }
        }

        return null;
    }

    /// <summary>The first <paramref name="count"/> segments of an absolute path, as a path of their own.</summary>
    private static ArchetypePath? Prefix(ArchetypePath path, int count) =>
        count == 0 ? CompositionRoot
        : ArchetypePath.TryParse("/" + string.Join("/", path.Segments.Take(count).Select(segment => path.Text.Substring(segment.Span.Start, segment.Span.Length))), out var prefix) ? prefix : null;

    private static SourceReadOrigin ModelOrigin(EffectiveModel model) => new(model.Name, model.Base.Location);

    // A model's own diagnostics (its direction, start type, start site, hierarchy) are about the mappings and the template.
    private void ReportModel(FhirConnectIssueSeverity severity, string code, EffectiveModel model, string message, Fidelity fidelity = Fidelity.Unmapped) =>
        Diagnostics.Add(severity, FhirConnectIssueCategory.Configuration, code, $"model '{model.Name}': {message}", null, fidelity, ModelOrigin(model));

    private void ReportModelOnce(EffectiveModel model, string code, string message)
    {
        if (_reportedOnce.Add((model.Base.Location.File, model.Base.Location.Line, model.Base.Location.Column, message)))
        {
            ReportModel(FhirConnectIssueSeverity.Warning, code, model, message, Fidelity.Lossy);
        }
    }
}
