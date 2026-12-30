// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The mapping walk: openEHR targets, FHIR matches, scopes, references, slots and <c>followedBy</c>.</summary>
internal sealed partial class ToOpenEhrRun
{
    private readonly Dictionary<(SourceLocation Location, string Expression), SourceQuery?> _queries = [];

    private void ExecuteAll(IReadOnlyList<Mapping> mappings, InboundFrame frame)
    {
        foreach (var mapping in mappings)
        {
            // A spent budget stops the whole walk: no later sibling resolves its target or reads anything.
            if (_source.WorkSpent)
            {
                return;
            }

            Execute(mapping, frame);
        }
    }

    /// <summary>
    /// Runs one mapping in <paramref name="frame"/>: resolves its openEHR target, reads its FHIR matches, and for each match
    /// that passes its <c>fhirCondition</c> derives the scope, writes (a reference, a slot, manual constants or the converted
    /// value) and runs its <c>followedBy</c> with <c>$fhirRoot</c> and <c>$openehrRoot</c> bound to that match and target.
    /// <c>openehr-&gt;fhir</c> mappings do not apply. A frame nested deeper than the load's MaxDepth (at most 64) is not run;
    /// the first one is reported.
    /// </summary>
    private void Execute(Mapping mapping, InboundFrame frame)
    {
        if (mapping.Unidirectional == MappingDirection.OpenEhrToFhir
            || CompositionSlot.ShouldSkip(frame.NestedRootStart, mapping, frame.Context.Models))
        {
            return;
        }

        var origin = new SourceReadOrigin(mapping.Name, mapping.Location, mapping.With.OpenEhr);

        // Charged before any of the mapping's own work: composing and resolving its target, reading its matches.
        if (!_source.TrySpend(1, mapping.With.Fhir, origin))
        {
            return;
        }

        if (_depth >= _maxDepth)
        {
            ReportOnce(origin, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingSkipped, $"the mappings nest deeper than MaxDepth ({_maxDepth}), so this mapping and any other past that depth are not applied", mapping.With.Fhir, Fidelity.Unmapped);
            return;
        }

        _depth++;
        try
        {
            ExecuteMatches(mapping, frame, origin);
        }
        finally
        {
            _depth--;
        }
    }

    private void ExecuteMatches(Mapping mapping, InboundFrame frame, SourceReadOrigin origin)
    {
        if (Compose(mapping.With.OpenEhr, frame, origin) is not { } path)
        {
            return;
        }

        origin = origin with { OpenEhrPath = path.Text };
        if (_plan.Resolve(path, origin) is not { } target)
        {
            return;
        }

        var matches = ReadForDispatch(mapping.With.Fhir, frame, origin, out var status);

        // A party selector that failed (reported where it failed) or skipped an unresolved hop may have hidden the party:
        // the caller's value it then falls back to is reported like any other failed party (see ReportPartyFallbacks).
        // A complete read, empty or not, notes nothing here; each of its matches is judged by the adapter.
        if ((matches is null || status != SourceReadStatus.Complete) && IsPartyMapping(mapping, target))
        {
            NotePartyMiss(target.Managed!.Value, origin, mapping.With.Fhir);
        }

        if (matches is null)
        {
            return;
        }

        if (matches.Count == 0)
        {
            // Only a complete read that selects nothing is absence: one that skipped an unresolved reference (reported)
            // has not shown that the source holds nothing.
            if (status == SourceReadStatus.Complete)
            {
                ExecuteAbsence(mapping, target, path, frame, origin);
                WriteDataAbsentReason(mapping, target, frame, origin);
            }

            return;
        }

        var read = ReadIdentity(origin, mapping.With.Fhir, frame);
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];

            // Every dispatched occurrence is navigation charged to the call's work budget, so the fan-out of nested
            // mappings is bounded together with the reads that select it.
            if (!_source.TrySpend(1, mapping.With.Fhir, origin))
            {
                return;
            }

            if (!Holds(mapping.FhirCondition, match, frame, frame.FhirRoot, origin))
            {
                continue;
            }

            var scope = Drive(mapping, target, frame.Scope, read, i, origin);
            if (!ReferenceEquals(scope, frame.Scope))
            {
                _frameSources[scope.Identity] = SourceOf(match.Element);
            }

            var inner = frame with { OpenEhrRoot = path, FhirRoot = match.Element, Trail = match.Trail, Scope = scope };
            Dispatch(mapping, target, match, inner, origin);
            ExecuteAll(mapping.FollowedBy, inner);
            if (_source.WorkSpent)
            {
                return;
            }
        }
    }

    private void Dispatch(Mapping mapping, OpenEhrTarget target, SourceMatch match, InboundFrame inner, SourceReadOrigin origin)
    {
        if (mapping.Reference is { } reference)
        {
            FollowReference(reference, match, inner, origin);
        }
        else if (mapping.SlotArchetype is { } slotArchetype)
        {
            // A resolved context guarantees every slot names one of its models or sub-contexts (ResolvedContext).
            var model = inner.Context.TryResolveSlotArchetype(slotArchetype, out var slotted) ? slotted
                : throw new InvalidOperationException($"slotArchetype '{slotArchetype}' is not a model of context '{inner.Context.Name}'.");
            EnterSlot(model, inner.Context, target, match, inner, origin, nestedRootStart: false);
        }
        else if (mapping.SlotContext is { } slotContext)
        {
            var subContext = inner.Context.TryResolveSlotContext(slotContext, out var resolved) ? resolved
                : throw new InvalidOperationException($"slotContext '{slotContext}' is not a sub-context of context '{inner.Context.Name}'.");
            EnterSlot(subContext.Start, subContext, target, match, inner, origin, nestedRootStart: subContext.Document.Scope == ContextScope.Root);
        }
        else if (mapping.Manual.Count > 0)
        {
            WriteManual(mapping, target, match, inner, origin, absence: false);
        }
        else if (mapping.With.Value is { } constant)
        {
            WriteConstant(mapping, constant, target, match, inner, origin);
        }
        else if (mapping.Type != MappingType.None)
        {
            WriteValue(mapping.Type, target, match, inner, origin, isLeaf: mapping.FollowedBy.Count == 0);
        }
    }

    /// <summary>
    /// A mapping whose FHIR path selects nothing: for an explicit <c>empty</c> condition (of the mapping or of a manual
    /// item) with the enclosing scope present, its manual items may act once at that scope, as the absence they describe.
    /// Nothing else runs, and no value is invented.
    /// </summary>
    private void ExecuteAbsence(Mapping mapping, OpenEhrTarget target, ArchetypePath path, InboundFrame frame, SourceReadOrigin origin)
    {
        if (mapping.Manual.Count == 0
            || (mapping.FhirCondition is not { Operator: ConditionOperator.Empty } && !mapping.Manual.Any(item => item.FhirCondition is { Operator: ConditionOperator.Empty })))
        {
            return;
        }

        var focus = new SourceMatch(frame.FhirRoot, frame.Trail);
        if (_source.TrySpend(1, mapping.With.Fhir, origin) && Holds(mapping.FhirCondition, focus, frame, frame.FhirRoot, origin))
        {
            WriteManual(mapping, target, focus, frame with { OpenEhrRoot = path }, origin, absence: true);
        }
    }

    /// <summary>
    /// The scope a match writes in. A match enters one new frame, driving its occurrence, when the node it drives repeats
    /// and no enclosing frame drives it (or a node below it) yet: for a structural mapping (<c>followedBy</c>, a
    /// <c>reference</c>, a slot or <c>NONE</c>) the mapping's target node; for a value (converted or manual) the ELEMENT
    /// that holds it. Otherwise the match re-enters the existing occurrence: a singleton is shared (differing values at it
    /// are a conflict, the first kept), and an event is never created again just because a value addresses it.
    /// </summary>
    private OpenEhrScope Drive(Mapping mapping, OpenEhrTarget target, OpenEhrScope scope, string read, int ordinal, SourceReadOrigin origin)
    {
        var structural = mapping.FollowedBy.Count > 0 || mapping.Reference is not null || mapping.SlotArchetype is not null
            || mapping.SlotContext is not null || (mapping.Type == MappingType.None && mapping.Manual.Count == 0);
        var steps = target.Steps;
        if (target.Kind == OpenEhrTargetKind.Managed || steps.IsEmpty || !steps[^1].Repeatable
            || (!structural && !steps[^1].Type.Logical.Conforms("ELEMENT"))
            || (structural && target.Kind != OpenEhrTargetKind.Occurrence)
            || scope.Covers(steps))
        {
            return scope;
        }

        var driven = target.Kind == OpenEhrTargetKind.Occurrence ? target
            : Prefix(target.Path, steps.Length) is { } owner ? _plan.Resolve(owner, origin) : null;
        return driven is null ? scope : scope.Enter(driven, read, ordinal);
    }

    /// <summary>
    /// A <c>reference</c>: an inline <c>Bundle.entry.resource</c> is already the resource (one of another type is not this
    /// branch); a Reference is resolved within the source (<see cref="FhirSource.Resolve"/>: unresolved, ambiguous,
    /// wrong-type and cyclic references skip only this branch, reported). <c>reference.mappings</c> run with <c>$fhirRoot</c>
    /// at the referenced resource; <c>$resource</c>, the openEHR route and the scope stay the caller's, so two results
    /// pointing at one resource are both followed, each in its own occurrence.
    /// </summary>
    private void FollowReference(ReferenceMapping reference, SourceMatch match, InboundFrame inner, SourceReadOrigin origin)
    {
        SourceResource target;
        ReferenceTrail trail;
        if (IsResource(match.Element))
        {
            target = match.Element.Owner;
            if (target.ResourceType != reference.ResourceType)
            {
                return;
            }

            trail = match.Trail;
        }
        else
        {
            // The Reference is consumed whether or not it resolves: a failure is reported as unresolved-reference.
            Consume(match.Element);
            if (_source.Resolve(match.Element, reference.ResourceType, match.Trail, origin) is not { } resolved)
            {
                return;
            }

            target = resolved;
            trail = match.Trail.Enter(resolved);
        }

        if (Withheld(target.Element, origin))
        {
            return;
        }

        ExecuteAll(reference.Mappings, inner with { FhirRoot = target.Element, Trail = trail });
    }

    /// <summary>
    /// A <c>slotArchetype</c> or <c>slotContext</c>: runs <paramref name="model"/> with <c>$archetype</c> and
    /// <c>$openehrRoot</c> at the slot's filled archetype root and <c>$resource</c> and <c>$fhirRoot</c> at the match. The
    /// target must be a node of the model's archetype (<c>mapping-skipped</c> otherwise); a slot back to a model at the
    /// occurrence and source it is already mapping would never end and is skipped.
    /// </summary>
    private void EnterSlot(EffectiveModel model, ResolvedContext context, OpenEhrTarget target, SourceMatch match, InboundFrame inner, SourceReadOrigin origin, bool nestedRootStart)
    {
        if (model.Spec.Unidirectional == MappingDirection.OpenEhrToFhir)
        {
            return;
        }

        if (target.Kind != OpenEhrTargetKind.Occurrence || !string.Equals(target.ArchetypeId, model.Spec.OpenEhrArchetype, StringComparison.Ordinal))
        {
            Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.MappingSkipped, $"the slot's openEHR target is not a node of model '{model.Name}''s archetype, so the model is not applied", match.Element, Fidelity.Unmapped);
            return;
        }

        var entry = (context, model, target.Path.Text, match.Element.Element.Location);
        if (!_enteredModels.Add(entry))
        {
            Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.MappingSkipped, $"the slot re-enters model '{model.Name}' at the occurrence and source it is already mapping, so it is not applied again", match.Element, Fidelity.Unmapped);
            return;
        }

        try
        {
            RunModel(inner with
            {
                Context = context,
                Model = model,
                Archetype = target.Path,
                OpenEhrRoot = target.Path,
                Resource = match.Element,
                FhirRoot = match.Element,
                NestedRootStart = nestedRootStart,
            }, origin);
        }
        finally
        {
            _enteredModels.Remove(entry);
        }
    }

    /// <summary>
    /// The FHIR matches of a mapping's (or hierarchy's) path in <paramref name="frame"/>: the preceding FHIR occurrence when
    /// the path is absent, otherwise the bounded read (<see cref="FhirSource.Evaluate"/>) with <c>$resource</c> and
    /// <c>$fhirRoot</c> bound. A schema miss refuses dispatch of the whole selector even when FHIRPath produced
    /// matches (for example via <c>empty()</c>), and so does a read that reached an element admission dropped, or ran
    /// once more were dropped than are retained (R11b-1): its matches, a <c>where</c> filter's included, may stand on
    /// data the read could not see; it is reported, positioned and value-free. A skipped resolution branch only rules
    /// out an absence action. The
    /// matches are what creates frames, dispatches and establishes presence or absence, so a match that belongs to a
    /// protected resource (which plain navigation can return without looking inside it) refuses the selector as a
    /// whole (<c>resource-withheld</c>): a withheld match is never evidence for anything.
    /// </summary>
    private IReadOnlyList<SourceMatch>? ReadForDispatch(string? expression, InboundFrame frame, SourceReadOrigin origin, out SourceReadStatus status)
    {
        status = SourceReadStatus.Complete;
        if (string.IsNullOrEmpty(expression))
        {
            return [new SourceMatch(frame.FhirRoot, frame.Trail)];
        }

        if (Compile(expression, origin) is not { } query)
        {
            return null;
        }

        var matches = _source.Evaluate(query, frame.FhirRoot, new SourceScope(frame.Resource, frame.FhirRoot), frame.Trail, origin, out status, out _, out var rejectedAt);
        if (status == SourceReadStatus.RejectedData)
        {
            ReportRejected(status, rejectedAt, query, origin);
            return null;
        }

        if (status == SourceReadStatus.SchemaMiss || (matches is not null && AnyWithheld(matches.Select(match => match.Element), origin)))
        {
            return null;
        }

        return matches;
    }

    private SourceQuery? Compile(string expression, SourceReadOrigin origin)
    {
        var key = (origin.Location, expression);
        if (!_queries.TryGetValue(key, out var query))
        {
            _queries[key] = query = _source.Compile(expression, origin);
        }

        return query;
    }

    /// <summary>
    /// The absolute openEHR path of a mapping in <paramref name="frame"/>: <c>$composition</c>, <c>$archetype</c> or the
    /// preceding occurrence (<c>$openehrRoot</c>, <c>$reference</c>, a relative path or a leading <c>/</c>), followed by
    /// the relative path. A <c>..</c> step pops the bound ancestor route; one above the composition, or a path that does
    /// not parse, is <c>unresolved-path</c>.
    /// </summary>
    private ArchetypePath? Compose(string? text, InboundFrame frame, SourceReadOrigin origin)
    {
        if (OpenEhrPathSpec.Parse(text, out var error) is not { } spec)
        {
            ReportOnce(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnresolvedPath, $"the openEHR path does not parse ({error})", null, Fidelity.Unmapped);
            return null;
        }

        var anchor = spec.Anchor switch
        {
            OpenEhrAnchor.Composition => CompositionRoot,
            OpenEhrAnchor.Archetype => frame.Archetype,
            _ => frame.OpenEhrRoot,
        };
        if (spec.Relative is not { } relative)
        {
            return anchor;
        }

        List<string> segments = [.. anchor.Segments.Select(segment => anchor.Text.Substring(segment.Span.Start, segment.Span.Length))];
        foreach (var segment in relative.Segments)
        {
            if (!segment.IsParent)
            {
                segments.Add(relative.Text.Substring(segment.Span.Start, segment.Span.Length));
            }
            else if (segments.Count > 0)
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                ReportOnce(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnresolvedPath, "the openEHR path steps above the composition", null, Fidelity.Unmapped);
                return null;
            }
        }

        if (ArchetypePath.TryParse("/" + string.Join("/", segments), out var path))
        {
            return path;
        }

        ReportOnce(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnresolvedPath, $"the composed openEHR path is longer than {ArchetypePath.MaxLength} characters", null, Fidelity.Unmapped);
        return null;
    }

    // A stable identity of one read within its frame: the mapping's position and FHIR path, and the focus it starts from,
    // so the same mapping reached from two foci never aliases. Never shown.
    private static string ReadIdentity(SourceReadOrigin origin, string? fhirPath, InboundFrame frame) =>
        string.Create(CultureInfo.InvariantCulture, $"{origin.Location.File}:{origin.Location.Line}:{origin.Location.Column}:{origin.MappingName}:{fhirPath}@{frame.FhirRoot.Element.Location}");

    // Whether the element is a resource itself (an entry's or a contained resource), not an element of one.
    private static bool IsResource(SourceElement element) => element.Owner.ViewPath == element.Element.Location;

    /// <summary>
    /// The source resource an element denotes: a resource itself, the resource of a <c>Bundle.entry</c> (an entry
    /// wrapper stands for the one resource it holds), otherwise the resource that owns the element.
    /// </summary>
    private static SourceElement SourceOf(SourceElement element)
    {
        if (IsResource(element))
        {
            return element;
        }

        var owner = element.Owner;
        var location = element.Element.Location;
        var prefix = owner.ViewPath + ".entry[";
        if (owner.ResourceType == "Bundle" && location.StartsWith(prefix, StringComparison.Ordinal) && location.EndsWith(']', StringComparison.Ordinal)
            && int.TryParse(location.AsSpan(prefix.Length, location.Length - prefix.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && owner.EntryRecords.FirstOrDefault(entry => entry.Index == index)?.Resource is { } resource)
        {
            return resource.Element;
        }

        return owner.Element;
    }

    private void Report(SourceReadOrigin origin, FhirConnectIssueCategory category, string code, string message, SourceElement? at, Fidelity fidelity) =>
        Diagnostics.Add(FhirConnectIssueSeverity.Warning, category, code, message, at is null ? null : _source.DiagnosticPath(at), fidelity, origin);

    // Once per mapping position and message.
    private void ReportOnce(SourceReadOrigin origin, FhirConnectIssueCategory category, string code, string message, string? fhirPath, Fidelity fidelity)
    {
        if (_reportedOnce.Add((origin.Location.File, origin.Location.Line, origin.Location.Column, message)))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, category, code, message, fhirPath, fidelity, origin);
        }
    }
}
