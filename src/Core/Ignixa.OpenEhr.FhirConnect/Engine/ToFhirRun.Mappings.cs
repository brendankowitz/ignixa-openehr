// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The mapping walk: openEHR matches, FHIR targets, references, slots and <c>followedBy</c>.</summary>
internal sealed partial class ToFhirRun
{
    private void ExecuteAll(IReadOnlyList<Mapping> mappings, MappingScope scope, string edge = "", SecurityGuard? outer = null, bool nested = false, bool securityOnly = false)
    {
        if (mappings.Count == 0)
        {
            return;
        }

        // A failure before dispatch protects the owners inferred for the entire mapping. After dispatch, bind
        // again at the actual child root and protect only unfinished paths, not an already completed label.
        // Top-level mappings are independent; siblings inside a security-path mapping share its pending writes.
        SecurityTargets[]? remaining = null;
        if (nested && mappings.Count > 1)
        {
            remaining = new SecurityTargets[mappings.Count];
            for (var i = mappings.Count - 1; i > 0; i--)
            {
                remaining[i - 1] = remaining[i] | _security.For(scope.Context, mappings[i]);
            }
        }

        Dictionary<string, int>? siblings = null;
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            var targets = _security.For(scope.Context, mapping);
            if (securityOnly && (targets.Resource & scope.Resource.SecuritySite) == 0 && (targets.Root & scope.FhirRoot.SecuritySite) == 0)
            {
                continue;
            }

            var frame = scope;
            if (scope.IdentityPath is { } parent)
            {
                siblings ??= new(StringComparer.Ordinal);
                var ordinal = siblings[mapping.Name] = siblings.GetValueOrDefault(mapping.Name) + 1;
                var name = Uri.EscapeDataString(mapping.Name).Replace(".", "%2E", StringComparison.Ordinal);
                var suffix = ordinal == 1 ? string.Empty : $"[{ordinal.ToString(CultureInfo.InvariantCulture)}]";
                frame = scope with { IdentityPath = parent + edge + name + suffix };
            }

            var pending = remaining is null ? outer : SecurityGuard.Bind(remaining[i], scope, outer);
            var previous = Issues.Guard;
            Issues.Guard = SecurityGuard.Bind(targets, scope, pending);
            try
            {
                Execute(mapping, frame, pending);
            }
            finally
            {
                Issues.Guard = previous;
            }
        }
    }

    /// <summary>
    /// Runs one mapping: for each openEHR match that passes its <c>openehrCondition</c>, resolves its FHIR target,
    /// writes (a reference, a slot, manual constants or the converted value) and runs its <c>followedBy</c> with
    /// <c>$openehrRoot</c> and <c>$fhirRoot</c> bound to that match and target. <c>fhir-&gt;openehr</c> mappings do not apply.
    /// A mapping frame nested deeper than the load's MaxDepth is not run; the first such frame is reported.
    /// </summary>
    private void Execute(Mapping mapping, MappingScope scope, SecurityGuard? pending)
    {
        if (mapping.Unidirectional == MappingDirection.FhirToOpenEhr
            || CompositionSlot.ShouldSkip(scope.NestedRootStart, mapping, scope.Context.Models))
        {
            return;
        }

        if (_depth >= _maxDepth)
        {
            if (!_depthReported || Issues.Guard is not null)
            {
                _depthReported = true;
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, mapping.Name, mapping.Location, $"the mappings nest deeper than MaxDepth ({_maxDepth}), so this mapping and any other past that depth are not applied", scope.FhirRoot.PathText, scope.OpenEhrRoot.Path.Text);
            }

            return;
        }

        _depth++;
        try
        {
            using var attribution = Issues.Attribute(mapping.Name, null);
            var matches = Matches(mapping, scope, out var source);
            if (source is null)
            {
                return;
            }

            if (mapping.With.Value is not null && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null && mapping.Manual.Count == 0)
            {
                ExecuteConstant(mapping, scope, matches, source, pending);
                return;
            }

            foreach (var match in matches)
            {
                if (Holds(mapping.OpenEhrCondition, match, scope.Archetype, scope.OpenEhrRoot, scope.Bindings, mapping.Name, mapping.With.Fhir))
                {
                    using var occurrence = Issues.Attribute(mapping.Name, match.Path.Text);
                    ExecuteOccurrence(mapping, match, scope, pending);
                }
            }
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>
    /// A mapping with a <c>with.value</c> constant (and no reference, slot or manual), as openFHIR's ToFhirMappingEngine
    /// runs it (core at 554a83b5):
    /// <list type="bullet">
    /// <item>Event slices (lines 343-376): when the path reaches events (and the FHIR path is not an <c>effective</c>),
    /// openFHIR iterates per event slice, writes the constant at a new target for each and runs the children there.</item>
    /// <item>Omitted source path (lines 365-387): with no <c>with.openehr</c> the target is instantiated once at the
    /// preceding occurrence, the constant written, and the children run.</item>
    /// <item>Otherwise the hardcoded branch (lines 243-246 and 412-415) writes the constant once per invocation, at the
    /// first match whose condition holds, without running children; a leaf whose explicit path finds no data writes it
    /// once at the preceding occurrence. With children and no data nothing is written (lines 393-397).</item>
    /// </list>
    /// An invalid path (it does not parse, or names an RM attribute that does not exist) is reported and writes nothing.
    /// </summary>
    private void ExecuteConstant(Mapping mapping, MappingScope scope, IReadOnlyList<RmSelection> matches, OpenEhrPathSpec source, SecurityGuard? pending)
    {
        bool HoldsAt(RmSelection match) => Holds(mapping.OpenEhrCondition, match, scope.Archetype, scope.OpenEhrRoot, scope.Bindings, mapping.Name, mapping.With.Fhir);

        if (matches.Count == 0 && Issues.Guard is not null)
        {
            // Absent data does not authorize a protected constant (a label written unconditionally), so unlike an
            // ordinary leaf it is not written at the preceding occurrence. No label is then required either.
            ReportSkip(mapping.Name, mapping.Location, "the openEHR path selects no data, and a protected constant is written only at matching data, so nothing is written", mapping.With.Fhir, scope.OpenEhrRoot.Path.Text);
            return;
        }

        if (mapping.With.Fhir?.Contains("effective", StringComparison.Ordinal) != true
            && OpenEhrSelector.IsEventPath(AnchorOf(source, scope.Archetype, scope.OpenEhrRoot), source.Relative))
        {
            foreach (var match in matches.Where(HoldsAt))
            {
                using var slice = Issues.Attribute(mapping.Name, match.Path.Text);
                ExecuteOccurrence(mapping, match, scope, pending);
            }

            return;
        }

        var omittedSource = string.IsNullOrEmpty(mapping.With.OpenEhr);
        var at = matches.Count > 0 ? matches.FirstOrDefault(HoldsAt)
            : mapping.FollowedBy.Count == 0 && HoldsAt(scope.OpenEhrRoot) ? scope.OpenEhrRoot : null;
        if (at is not null)
        {
            using var occurrence = Issues.Attribute(mapping.Name, at.Path.Text);
            ExecuteOccurrence(mapping, at, scope, pending, runChildren: omittedSource);
        }
    }

    private IReadOnlyList<RmSelection> Matches(Mapping mapping, MappingScope scope, out OpenEhrPathSpec? source)
    {
        source = null;
        if (OpenEhrPathSpec.Parse(mapping.With.OpenEhr, out var error) is not { } spec)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, mapping.Name, mapping.Location, $"the openEHR path does not parse ({error})", mapping.With.Fhir, mapping.With.OpenEhr);
            return [];
        }

        var matches = SelectFrom(spec, scope.Archetype, scope.OpenEhrRoot, scope.Bindings, out var unresolved);
        if (unresolved is not null)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, mapping.Name, mapping.Location, $"the openEHR path {OpenEhrSelector.Describe(unresolved)}", mapping.With.Fhir, mapping.With.OpenEhr);
            return [];
        }

        source = spec;
        return matches;
    }

    private void ExecuteOccurrence(Mapping mapping, RmSelection match, MappingScope scope, SecurityGuard? pending, bool runChildren = true)
    {
        if (TypeGuardExcludes(mapping, scope, out var guardPath, out var guardType, out var undecidable))
        {
            // The populated type proves the mapping inapplicable, so a label it would write is not required: the skip is
            // reported without failing an armed security guard. A guard that cannot decide lets the mapping run.
            ReportSkip(mapping.Name, mapping.Location, $"openFHIR's fhirCondition type guard skips the mapping: its targetRoot holds a {guardType}, not one of its criteria", guardPath, match.Path.Text);
            return;
        }

        if (undecidable)
        {
            // Not a proven exclusion: reported through the guarded path, so a pending label withholds its owner, and the
            // mapping is not applied under a guard that was never evaluated.
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, mapping.Location, "the fhirCondition type guard's targetRoot is not a path the openEHR to FHIR writer can read, so the guard cannot be evaluated and the mapping is not applied", guardPath, match.Path.Text);
            return;
        }

        if (mapping.FollowedBy.Count == 0 && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null && mapping.Manual.Count == 0)
        {
            WriteAtTarget(mapping.With.Fhir, scope, mapping.Name, mapping.Location, match.Path.Text, cache: null, target =>
            {
                if (mapping.With.Value is { } constant)
                {
                    WriteWithValue(mapping, constant, target, match.Path.Text);
                }
                else if (mapping.Type != MappingType.None && target.SecuritySite != SecuritySite.Meta && !WriteValue(mapping, match, target, isLeaf: true))
                {
                    Issues.Guard?.Fail(OriginOf(mapping.Name, mapping.Location, match.Path.Text), target.PathText);
                }
            });
            return;
        }

        var target = ResolveTarget(mapping.With.Fhir, scope, mapping.Name, mapping.Location, match.Path.Text, cache: null,
            referenceLeaf: mapping.Reference is not null && mapping.With.Fhir?.EndsWith(".reference", StringComparison.Ordinal) == true);
        if (target is null)
        {
            return;
        }

        var inner = scope with { OpenEhrRoot = match, FhirRoot = target, Bindings = scope.Bindings.Bind(match) };
        var after = pending;
        if (runChildren && (mapping.Reference is not null || mapping.SlotArchetype is not null || mapping.SlotContext is not null || mapping.Manual.Count > 0))
        {
            SecurityTargets following = default;
            foreach (var child in mapping.FollowedBy)
            {
                following |= _security.For(scope.Context, child);
            }

            after = SecurityGuard.Bind(following, inner, pending);
        }

        if (mapping.Reference is { } reference)
        {
            ExecuteReference(mapping, reference, match, target, inner, after);
        }
        else if (mapping.SlotArchetype is { } slotArchetype)
        {
            // A resolved context guarantees every slot names one of its models or sub-contexts (ResolvedContext).
            var model = scope.Context.TryResolveSlotArchetype(slotArchetype, out var slotted) ? slotted
                : throw new InvalidOperationException($"slotArchetype '{slotArchetype}' is not a model of context '{scope.Context.Name}'.");
            EnterModel(model, scope.Context, mapping, match, inner, after);
        }
        else if (mapping.SlotContext is { } slotContext)
        {
            var subContext = scope.Context.TryResolveSlotContext(slotContext, out var resolved) ? resolved
                : throw new InvalidOperationException($"slotContext '{slotContext}' is not a sub-context of context '{scope.Context.Name}'.");
            EnterModel(subContext.Start, subContext, mapping, match, inner, after);
        }
        else if (mapping.Manual.Count > 0)
        {
            WriteManual(mapping, match, inner, after);
        }
        else if (mapping.With.Value is { } constant)
        {
            WriteWithValue(mapping, constant, target, match.Path.Text);
        }
        else if (mapping.Type != MappingType.None && target.SecuritySite != SecuritySite.Meta
            && !WriteValue(mapping, match, target, isLeaf: mapping.FollowedBy.Count == 0))
        {
            Issues.Guard?.Fail(OriginOf(mapping.Name, mapping.Location, match.Path.Text), target.PathText);
        }

        ExecuteAll(mapping.FollowedBy, inner, ".followedBy.", pending, nested: true, securityOnly: !runChildren);
    }

    /// <summary>
    /// A <c>reference</c>: a Bundle entry when the target is <c>Bundle.entry.resource</c>, otherwise a resource contained
    /// in the resource being written, which the target Reference then points at (replacing what the Reference held).
    /// <c>reference.mappings</c> run with <c>$fhirRoot</c> at the new resource; <c>$resource</c> stays the resource being
    /// written, as in openFHIR (core ToFhirMappingEngine.java:484-490 at 554a83b5: children of a mapping get the new
    /// root as their generating root and keep the parent's generating resource). A slot entered from there rebinds
    /// <c>$resource</c> to its target (see <see cref="EnterModel"/>).
    /// </summary>
    private void ExecuteReference(Mapping mapping, ReferenceMapping reference, RmSelection match, FhirPosition target, MappingScope inner, SecurityGuard? pending)
    {
        var origin = OriginOf(mapping.Name, mapping.Location, match.Path.Text);
        WriterPosition resource;
        switch (target)
        {
            case BundlePosition { Site: BundleSite.EntryResource }:
                _context.CancellationToken.ThrowIfCancellationRequested();
                var (logicalId, fullUrl) = IdentityFor(inner.IdentityPath, match.Path.Text);
                if (_bundle.AddEngineEntry(reference.ResourceType, origin, logicalId, fullUrl) is not { } entry)
                {
                    return;
                }

                resource = new WriterPosition(entry, entry.Root);
                if (inner.Resource is BundlePosition collection)
                {
                    inner = inner with { Resource = collection with { InlineEntry = entry } };
                }

                break;
            case WriterPosition position:
                if (position.Writer.CreateContained(reference.ResourceType, origin) is not { } contained
                    || !position.Writer.SetReference(position.Target, contained, replaceContent: true))
                {
                    return;
                }

                resource = new WriterPosition(position.Writer, contained.Root);
                break;
            default:
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, mapping.Location, $"a reference in a Bundle can only add an entry at Bundle.entry.resource, not at {target.PathText}", target.PathText, match.Path.Text);
                return;
        }

        ExecuteAll(reference.Mappings, inner with { FhirRoot = resource }, ".reference.", pending, nested: true);
    }

    /// <summary>
    /// A <c>slotArchetype</c> or <c>slotContext</c>: runs <paramref name="model"/> with <c>$archetype</c> at the slot node.
    /// A hierarchy split of the slotted model does not create resources (the slot writes into the current one); when it
    /// selects exactly one occurrence that occurrence stays bound, otherwise the split is reported and not applied.
    /// A slot that re-enters a model (in the same context) at the occurrence that model is already mapping would never
    /// end; it is reported and not applied. Entering the model again at another occurrence (a nested cluster) is allowed.
    /// </summary>
    private void EnterModel(EffectiveModel model, ResolvedContext context, Mapping slot, RmSelection match, MappingScope inner, SecurityGuard? pending)
    {
        if (model.Spec.Unidirectional == MappingDirection.FhirToOpenEhr)
        {
            return;
        }

        var entry = (context, model, match.Path.Text);
        if (!_enteredModels.Add(entry))
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, slot.Name, slot.Location, $"the slot re-enters model '{model.Name}' at the occurrence it is already mapping, so it is not applied again", inner.FhirRoot.PathText, match.Path.Text);
            return;
        }

        try
        {
            RunEnteredModel(model, context, slot, match, inner, pending);
        }
        finally
        {
            _enteredModels.Remove(entry);
        }
    }

    private void RunEnteredModel(EffectiveModel model, ResolvedContext context, Mapping slot, RmSelection match, MappingScope inner, SecurityGuard? pending)
    {
        if (model.Spec.OpenEhrArchetype is { } archetypeId && (match.Node as Locatable)?.ArchetypeNodeId != archetypeId)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, slot.Name, slot.Location, $"the slot holds a {match.RmTypeName} of another archetype than model '{model.Name}' maps, so the model is not applied", inner.FhirRoot.PathText, match.Path.Text);
            return;
        }

        if (!Holds(model.Preprocessor?.OpenEhrCondition, match, match, match, inner.Bindings, model.Name, fhirPath: null))
        {
            return;
        }

        var bindings = inner.Bindings;
        var split = SplitOccurrences(model, match, bindings);
        if (split is [{ } single])
        {
            bindings = bindings.Bind(single);
        }
        else if (split.Count > 1)
        {
            ReportModelOnce(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, model, "the hierarchy split selects several occurrences inside a slot, where it cannot create resources; it is not applied");
        }

        // openFHIR resolves $resource of a model entered through a slot at the slot's target (core ToFhirInstantiator.java:64-69
        // with HelpersCreator.java:192 at 554a83b5), which inside reference.mappings is the referenced resource.
        ExecuteAll(model.Mappings, inner with
        {
            Context = context, Archetype = match, OpenEhrRoot = match, Resource = inner.FhirRoot, Bindings = bindings,
            IdentityPath = ModelIdentity(context, model),
            NestedRootStart = slot.SlotContext is not null && context.Document.Scope == ContextScope.Root,
        }, outer: pending, nested: true);
    }

    /// <summary>
    /// openFHIR's limited fhirCondition type guard (core BidirectionalMappingEngine.java:74-82 and 99-128 at 554a83b5): a
    /// mapping without non-manual children is skipped when its condition has operator <c>type</c> and the first populated
    /// occurrence at the condition's <c>targetRoot</c>, in the output written so far, has a type that is not among the
    /// criteria (FHIRPath <c>targetRoot[0].type().name</c>). A valid path that reaches nothing passes, as in openFHIR.
    /// A targetRoot the writer's path grammar cannot read (a function such as <c>first()</c>, legitimate for the FHIRPath
    /// read of the other direction) is <paramref name="undecidable"/>: neither a pass nor a proven exclusion. The
    /// targetRoot is read, never created.
    /// </summary>
    private static bool TypeGuardExcludes(Mapping mapping, MappingScope scope, out string? guardPath, out string? guardType, out bool undecidable)
    {
        guardPath = guardType = null;
        undecidable = false;
        if (mapping.FhirCondition is not { Operator: ConditionOperator.Type } condition || mapping.Reference is not null
            || mapping.SlotArchetype is not null || mapping.SlotContext is not null
            || !mapping.FollowedBy.All(child => child.Manual.Count > 0 && child.Manual.All(item => item.Fhir.Count == 0)))
        {
            return false;
        }

        if (FhirPathSpec.Parse(condition.TargetRoot, out _) is not { } spec)
        {
            (guardPath, undecidable) = (condition.TargetRoot, true);
            return false;
        }

        if ((spec.Anchor == FhirAnchor.Resource ? scope.Resource : scope.FhirRoot) is not WriterPosition start)
        {
            return false;
        }

        var relative = string.Join(".", spec.Chunks.Select(chunk => chunk.Text));
        guardPath = relative.Length == 0 ? start.PathText : start.PathText + "." + relative;
        var type = guardType = start.Writer.PopulatedTypeAt(start.Target, relative);
        return type is not null && !condition.Criteria.Any(criterion => R4Schema.MatchType([type], criterion) is not null);
    }

    /// <summary>
    /// Resolves a FHIR path of a mapping or manual entry. Every repeating element step gets a new occurrence, so each
    /// openEHR match writes its own list item, and singleton steps are shared, so sibling mappings write into one
    /// element. Within one manual item, <paramref name="cache"/> makes all entries share the occurrences they create.
    /// The handle returned always carries this mapping's origin, also for an anchor-only path (<c>$fhirRoot</c>), so a
    /// later refusal names this mapping and occurrence, not the parent's.
    /// </summary>
    private FhirPosition? ResolveTarget(string? fhirPath, MappingScope scope, string name, SourceLocation location, string openEhrPath, Dictionary<(WriteNode Parent, string Step), FhirWriteTarget>? cache, bool referenceLeaf = false)
    {
        if (FhirPathSpec.Parse(fhirPath, out var error) is not { } spec)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirPath, name, location, error!, fhirPath, openEhrPath);
            return null;
        }

        var start = spec.Anchor == FhirAnchor.Resource ? scope.Resource : scope.FhirRoot;
        if (start is BundlePosition bundle)
        {
            return ResolveInBundle(bundle, spec.Chunks, fhirPath, name, location, openEhrPath);
        }

        var position = (WriterPosition)start;
        var origin = OriginOf(name, location, openEhrPath);
        return position.Writer.ResolveMappingTarget(position.Target, spec.Chunks, origin, cache, referenceLeaf) is { } target
            ? new WriterPosition(position.Writer, target)
            : null;
    }

    /// <summary>
    /// Resolves a leaf's FHIR path and runs <paramref name="write"/> at it as one writer unit (F41(1)): when nothing is
    /// written, for a refused or unconvertible value, the resolve leaves no occurrence, choice type or
    /// <paramref name="cache"/> entry behind. The handle is not kept after <paramref name="write"/>.
    /// </summary>
    private void WriteAtTarget(string? fhirPath, MappingScope scope, string name, SourceLocation location, string openEhrPath, Dictionary<(WriteNode Parent, string Step), FhirWriteTarget>? cache, Action<FhirPosition> write)
    {
        var start = FhirPathSpec.Parse(fhirPath, out _) is { } spec ? (spec.Anchor == FhirAnchor.Resource ? scope.Resource : scope.FhirRoot) : null;
        if (start is WriterPosition position)
        {
            position.Writer.WriteLeaf(Resolve);
        }
        else
        {
            Resolve();
        }

        void Resolve()
        {
            if (ResolveTarget(fhirPath, scope, name, location, openEhrPath, cache) is { } target)
            {
                write(target);
            }
        }
    }

    private BundlePosition? ResolveInBundle(BundlePosition start, IReadOnlyList<FhirPathChunk> chunks, string? fhirPath, string name, SourceLocation location, string openEhrPath)
    {
        var site = start.Site;
        foreach (var chunk in chunks)
        {
            BundleSite? next = (site, chunk.Text) switch
            {
                (BundleSite.Bundle, "entry") => BundleSite.Entry,
                (BundleSite.Entry, "resource") => BundleSite.EntryResource,
                _ => null,
            };
            if (next is null)
            {
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, name, location, "a Bundle start model can only address Bundle.entry.resource, through reference mappings", fhirPath, openEhrPath);
                return null;
            }

            site = next.Value;
        }

        return start with { Site = site };
    }

    /// <summary>Selects what an openEHR path names, from its anchor; <c>$reference</c> selects the preceding occurrence.</summary>
    private IReadOnlyList<RmSelection> SelectFrom(OpenEhrPathSpec spec, RmSelection archetype, RmSelection openEhrRoot, OccurrenceBindings bindings, out string? unresolved) =>
        _selector.Select(AnchorOf(spec, archetype, openEhrRoot), spec.Relative, bindings, out unresolved);

    private RmSelection AnchorOf(OpenEhrPathSpec spec, RmSelection archetype, RmSelection openEhrRoot) =>
        spec.Anchor switch
        {
            OpenEhrAnchor.Composition => _root,
            OpenEhrAnchor.Archetype => archetype,
            _ => openEhrRoot,
        };

    /// <summary>The origin of a mapping's writes: it attributes writer and Bundle issues to the mapping and the occurrence, also those raised when the Bundle is built.</summary>
    private static FhirWriteOrigin OriginOf(string name, SourceLocation location, string openEhrPath) =>
        new($"mapping '{name}'", location, name, openEhrPath);

    private void Report(
        FhirConnectIssueSeverity severity,
        string code,
        string name,
        SourceLocation location,
        string message,
        string? fhirPath,
        string? openEhrPath,
        ConversionIssue? dataTypeIssue = null) =>
        Issues.Add(Issue(severity, code, name, location, message, fhirPath, openEhrPath, dataTypeIssue));

    /// <summary>Reports a proven skip as <c>mapping-skipped</c>; it does not fail an armed security guard (see <see cref="IssueSink.AddSkip"/>).</summary>
    private void ReportSkip(string name, SourceLocation location, string message, string? fhirPath, string? openEhrPath) =>
        Issues.AddSkip(Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, name, location, message, fhirPath, openEhrPath, null));

    private static FhirConnectIssue Issue(
        FhirConnectIssueSeverity severity,
        string code,
        string name,
        SourceLocation location,
        string message,
        string? fhirPath,
        string? openEhrPath,
        ConversionIssue? dataTypeIssue) =>
        new(
            severity,
            code,
            $"mapping '{name}': {message}",
            location.File,
            location.Line,
            location.Column,
            string.Empty,
            FhirPath: fhirPath,
            OpenEhrPath: openEhrPath,
            MappingName: name,
            DataTypeIssue: dataTypeIssue);
}
