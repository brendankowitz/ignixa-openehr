// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The event adapter: the RM requires an event's <c>time</c> and its history's <c>origin</c>, which templates do not
/// constrain and mappings often do not map. An event time comes from an explicit mapping, else from the
/// <c>effective[x]</c> (<c>dateTime</c> or <c>instant</c>) of the resource whose mapping first wrote into the event; a
/// history's origin from an explicit mapping, else the earliest of its events' times, with its lexical offset kept. No
/// clock, no caller start time, no period-to-point guess: an event left without a time, or a history whose events' times
/// cannot be compared (a partial time or one without an offset among several), stays incomplete, and the plan omits what
/// needs it with a positioned <c>template-constraint</c>.
/// </summary>
internal sealed partial class ToOpenEhrRun
{
    private readonly Dictionary<string, EventOccurrence> _events = new(StringComparer.Ordinal);
    private readonly List<EventOccurrence> _eventOrder = [];
    private readonly Dictionary<string, HistoryOccurrence> _histories = new(StringComparer.Ordinal);
    private readonly List<HistoryOccurrence> _historyOrder = [];

    /// <summary>Records the point events (and their histories) a staged write passes, and an explicit time or origin it gives.</summary>
    private void NoteEvents(OpenEhrWrite write, OpenEhrScope scope, SourceElement resource, SourceReadOrigin origin)
    {
        var target = write.Target;
        var steps = target.Steps;
        for (var i = 1; i < steps.Length; i++)
        {
            if (!steps[i].Type.Logical.Conforms("POINT_EVENT") || !steps[i - 1].Type.Logical.Conforms("HISTORY"))
            {
                continue;
            }

            var history = HistoryAt(target, i - 1, scope, origin);
            var key = OccurrenceKey(target, i, scope);
            if (!_events.TryGetValue(key, out var occurrence))
            {
                occurrence = new EventOccurrence(Prefix(target.Path, i + 1)!, scope, _anchors.GetValueOrDefault(scope.Owner(steps, i).Identity), resource, origin);
                _events.Add(key, occurrence);
                _eventOrder.Add(occurrence);
                history.Events.Add(occurrence);
            }

            if (target.Kind == OpenEhrTargetKind.Leaf && steps.Length == i + 1 && target.LeafAttribute!.Name == "time" && write.Value is DvDateTime time)
            {
                occurrence.Time = time;
                occurrence.Explicit = true;
            }
        }

        if (target.Kind == OpenEhrTargetKind.Leaf && target.LeafAttribute!.Name == "origin" && steps.Length > 0
            && steps[^1].Type.Logical.Conforms("HISTORY") && write.Value is DvDateTime)
        {
            HistoryAt(target, steps.Length - 1, scope, origin).ExplicitOrigin = true;
        }
    }

    /// <summary>Stages the adapter's event times and history origins (see the type remarks), before the plan is built.</summary>
    private void CompleteEvents()
    {
        foreach (var occurrence in _eventOrder.Where(occurrence => !occurrence.Explicit))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var origin = occurrence.Origin;
            if (ArchetypePath.TryParse(occurrence.Path.Text + "/time", out var path) && _plan.Resolve(path, origin with { OpenEhrPath = path.Text }) is { } leaf
                && EffectiveTime(occurrence, leaf) is { } time)
            {
                Stage(origin, occurrence.Scope, new OpenEhrWrite(leaf, time), occurrence.Resource);
            }
        }

        foreach (var history in _historyOrder.Where(history => !history.ExplicitOrigin))
        {
            List<DvDateTime> times = [.. history.Events.Select(occurrence => occurrence.Time).OfType<DvDateTime>()];
            if (times.Count == 0 || !ArchetypePath.TryParse(history.Path.Text + "/origin", out var path))
            {
                continue;
            }

            var origin = history.Origin with { OpenEhrPath = path.Text };
            if (Earliest(times) is not { } earliest)
            {
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct,
                    "the times of the history's events cannot be compared (a partial time, or one without an offset), so its origin is not derived", null, Fidelity.Unmapped, origin);
                continue;
            }

            if (_plan.Resolve(path, origin) is { } leaf)
            {
                Stage(origin, history.Scope, new OpenEhrWrite(leaf, new DvDateTime { Value = earliest.Value }), history.Events[0].Resource);
            }
        }
    }

    // The single effective[x] date-time or instant of the resource owning the event, converted (C-DT@1): the resource of
    // the start or hierarchy frame driving it, else the resource whose mapping first wrote into it.
    private DvDateTime? EffectiveTime(EventOccurrence occurrence, OpenEhrTarget leaf) =>
        (occurrence.Anchor is { } anchor ? EffectiveTime(occurrence, leaf, anchor) : null)
        ?? (occurrence.Anchor?.Element.Location == occurrence.Resource.Element.Location ? null : EffectiveTime(occurrence, leaf, occurrence.Resource));

    private DvDateTime? EffectiveTime(EventOccurrence occurrence, OpenEhrTarget leaf, SourceElement resource)
    {
        if (Compile("effective", occurrence.Origin) is not { } query
            || _source.Evaluate(query, resource, new SourceScope(resource, resource), ReferenceTrail.Empty, occurrence.Origin) is not { } matches)
        {
            return null;
        }

        List<SourceMatch> times = [.. matches.Where(match => match.Element.Element.InstanceType is "dateTime" or "instant")];
        if (times.Count != 1 || Withheld(times[0].Element, occurrence.Origin) || _source.ValueOf(times[0].Element) is not { } value)
        {
            return null;
        }

        Consume(times[0].Element);
        return Convert(value, null, leaf, times[0].Element, occurrence.Origin with { OpenEhrPath = leaf.Path.Text }) as DvDateTime;
    }

    // The earliest time, when all are full date-times with an offset (or there is only one); null when they cannot be compared.
    private static DvDateTime? Earliest(List<DvDateTime> times)
    {
        if (times.Count == 1)
        {
            return times[0];
        }

        DvDateTime? earliest = null;
        DateTimeOffset at = default;
        foreach (var time in times)
        {
            if (!Iso8601DateTime.TryParse(time.Value, out var parsed) || parsed.Offset is not { } offset)
            {
                return null;
            }

            var instant = parsed.ToDateTimeOffset(offset);
            if (earliest is null || instant < at)
            {
                (earliest, at) = (time, instant);
            }
        }

        return earliest;
    }

    private HistoryOccurrence HistoryAt(OpenEhrTarget target, int index, OpenEhrScope scope, SourceReadOrigin origin)
    {
        var key = OccurrenceKey(target, index, scope);
        if (!_histories.TryGetValue(key, out var history))
        {
            history = new HistoryOccurrence(Prefix(target.Path, index + 1)!, scope, origin);
            _histories.Add(key, history);
            _historyOrder.Add(history);
        }

        return history;
    }

    // Identifies the occurrence a route reaches at step index: its template path and the owners of its repeating steps
    // (singletons are shared by their parent), as the plan keys them.
    private static string OccurrenceKey(OpenEhrTarget target, int index, OpenEhrScope scope)
    {
        var path = target.Path;
        var key = new System.Text.StringBuilder();
        for (var i = 0; i <= index; i++)
        {
            var segment = path.Segments[i];
            key.Append('/').Append(path.Text, segment.Span.Start, segment.Span.Length);
            if (target.Steps[i].Repeatable)
            {
                var owner = scope.Owner(target.Steps, i).Identity;
                key.Append('#').Append(owner.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(owner);
            }
        }

        return key.ToString();
    }

    private sealed class EventOccurrence(ArchetypePath path, OpenEhrScope scope, SourceElement? anchor, SourceElement resource, SourceReadOrigin origin)
    {
        public ArchetypePath Path { get; } = path;

        public OpenEhrScope Scope { get; } = scope;

        /// <summary>The resource of the start or hierarchy frame that drives the event, when one does.</summary>
        public SourceElement? Anchor { get; } = anchor;

        public SourceElement Resource { get; } = resource;

        public SourceReadOrigin Origin { get; } = origin;

        public DvDateTime? Time { get; set; }

        public bool Explicit { get; set; }
    }

    private sealed class HistoryOccurrence(ArchetypePath path, OpenEhrScope scope, SourceReadOrigin origin)
    {
        public ArchetypePath Path { get; } = path;

        public OpenEhrScope Scope { get; } = scope;

        public SourceReadOrigin Origin { get; } = origin;

        public List<EventOccurrence> Events { get; } = [];

        public bool ExplicitOrigin { get; set; }
    }
}
