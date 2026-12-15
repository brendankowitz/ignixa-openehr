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
/// <c>effective[x]</c> (<c>dateTime</c> or <c>instant</c>) of the event's owner, chosen once: the source resource of
/// the frame driving the event (a start resource, a hierarchy match, a mapping's match; a Bundle entry stands for its
/// resource), else the source resource of the first value written into it. Another resource never stands in when the
/// owner has no time, and <c>$resource</c> is not the owner unless it is that source. A
/// history's origin from an explicit mapping, else the earliest of its events' times, with its lexical offset kept. No
/// clock, no caller start time, no period-to-point guess: an event left without a time, or a history whose events' times
/// cannot be compared (a partial time, one without an offset or a leap second among several), stays incomplete, and the plan omits what
/// needs it with a positioned <c>template-constraint</c>.
/// </summary>
internal sealed partial class ToOpenEhrRun
{
    private readonly Dictionary<string, EventOccurrence> _events = new(StringComparer.Ordinal);
    private readonly List<EventOccurrence> _eventOrder = [];
    private readonly Dictionary<string, HistoryOccurrence> _histories = new(StringComparer.Ordinal);
    private readonly List<HistoryOccurrence> _historyOrder = [];
    private readonly Dictionary<Templates.CObject, int> _nodeIds = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records the point events (and their histories) a staged write passes, and an explicit time or origin it gives.</summary>
    private void NoteEvents(OpenEhrWrite write, OpenEhrScope scope, SourceElement source, SourceReadOrigin origin)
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
                // The event's owner is chosen once: the source resource of the frame driving it, else that of the first
                // value written into it. Another resource never stands in when the owner has no time.
                var owner = _frameSources.GetValueOrDefault(scope.Owner(steps, i).Identity) ?? source;
                occurrence = new EventOccurrence(Prefix(target.Path, i + 1)!, scope, owner, origin);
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
            if (_source.WorkSpent)
            {
                break;
            }

            var origin = occurrence.Origin;
            if (ArchetypePath.TryParse(occurrence.Path.Text + "/time", out var path) && _plan.Resolve(path, origin with { OpenEhrPath = path.Text }) is { } leaf
                && EffectiveTime(occurrence, leaf) is { } time)
            {
                Stage(origin, occurrence.Scope, new OpenEhrWrite(leaf, time) { Projectable = true }, occurrence.Owner);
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
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnsupportedConstruct,
                    "the times of the history's events cannot be compared (a partial time, one without an offset, or a leap second), so its origin is not derived", null, Fidelity.Unmapped, origin);
                continue;
            }

            if (_plan.Resolve(path, origin) is { } leaf)
            {
                Stage(origin, history.Scope, new OpenEhrWrite(leaf, new DvDateTime { Value = earliest.Value }), history.Events[0].Owner);
            }
        }
    }

    // The single effective[x] date-time or instant of the resource owning the event, converted (C-DT@1).
    private DvDateTime? EffectiveTime(EventOccurrence occurrence, OpenEhrTarget leaf)
    {
        var resource = occurrence.Owner;
        if (Compile("effective", occurrence.Origin) is not { } query
            || _source.Evaluate(query, resource, new SourceScope(resource, resource), ReferenceTrail.Empty, occurrence.Origin, out var complete) is not { } matches || !complete)
        {
            return null;
        }

        List<SourceMatch> times = [.. matches.Where(match => match.Element.Element.InstanceType is "dateTime" or "instant")];
        if (times.Count != 1 || Withheld(times[0].Element, occurrence.Origin) || _source.ValueOf(times[0].Element, occurrence.Origin) is not { } value)
        {
            return null;
        }

        Consume(times[0].Element);
        return Convert(value, null, leaf, times[0].Element, occurrence.Origin with { OpenEhrPath = leaf.Path.Text }, FhirConnectIssueCategory.SourceData) as DvDateTime;
    }

    // The earliest time, when all are date-times to the day with a time and an offset and none is a leap second (or there
    // is only one); null when they cannot be compared. Instants are compared without the CLR date range: an admitted 0001-01-01T00:00:00+01:00 is
    // before year 1 in UTC, which DateTimeOffset cannot hold.
    private static DvDateTime? Earliest(List<DvDateTime> times)
    {
        if (times.Count == 1)
        {
            return times[0];
        }

        DvDateTime? earliest = null;
        Instant at = default;
        foreach (var time in times)
        {
            if (Instant.Of(time.Value) is not { } instant)
            {
                return null;
            }

            if (earliest is null || instant.CompareTo(at) < 0)
            {
                (earliest, at) = (time, instant);
            }
        }

        return earliest;
    }

    /// <summary>
    /// A date-time as UTC seconds from a proleptic Gregorian epoch (in a <see cref="long"/>, for any four-digit year and
    /// offset) and its fractional digits, compared digit by digit.
    /// </summary>
    private readonly record struct Instant(long Seconds, string Fraction) : IComparable<Instant>
    {
        public static Instant? Of(string? value)
        {
            // A leap second (:60) has the whole-second key of the next minute's first second, so its fraction would order
            // it after that second's; with no leap-second table it is not compared at all.
            if (!Iso8601DateTime.TryParse(value, out var parsed) || parsed.Date is not { Month: { } month, Day: { } day } date
                || parsed.Time is not { Offset: { } offset } time || time.Second == 60)
            {
                return null;
            }

            var seconds = (DaysFromCivil(date.Year, month, day) * 86_400L) + (time.Hour * 3_600L) + ((time.Minute ?? 0) * 60L) + (time.Second ?? 0)
                - (long)offset.TotalSeconds;
            return new Instant(seconds, time.FractionalDigits ?? string.Empty);
        }

        public int CompareTo(Instant other)
        {
            var bySeconds = Seconds.CompareTo(other.Seconds);
            if (bySeconds != 0)
            {
                return bySeconds;
            }

            var length = Math.Max(Fraction.Length, other.Fraction.Length);
            return string.CompareOrdinal(Fraction.PadRight(length, '0'), other.Fraction.PadRight(length, '0'));
        }

        // Days from 1970-01-01 of a proleptic Gregorian date (H. Hinnant's days_from_civil); never throws.
        private static long DaysFromCivil(long year, long month, long day)
        {
            year -= month <= 2 ? 1 : 0;
            var era = (year >= 0 ? year : year - 399) / 400;
            var yearOfEra = year - (era * 400);
            var dayOfYear = (((153 * (month + (month > 2 ? -3 : 9))) + 2) / 5) + day - 1;
            var dayOfEra = (yearOfEra * 365) + (yearOfEra / 4) - (yearOfEra / 100) + dayOfYear;
            return (era * 146_097) + dayOfEra - 719_468;
        }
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

    // Identifies the occurrence a route reaches at step index as the write plan does: each step's template node (by
    // reference, not by how the path spells it) and, for a repeating step, the identity of its owner frame (singletons
    // are shared by their parent).
    private string OccurrenceKey(OpenEhrTarget target, int index, OpenEhrScope scope)
    {
        var key = new System.Text.StringBuilder();
        for (var i = 0; i <= index; i++)
        {
            var step = target.Steps[i];
            if (!_nodeIds.TryGetValue(step.Constraint, out var id))
            {
                _nodeIds[step.Constraint] = id = _nodeIds.Count;
            }

            key.Append('/').Append(id.ToString(CultureInfo.InvariantCulture));
            if (step.Repeatable)
            {
                var owner = scope.Owner(target.Steps, i).Identity;
                key.Append('#').Append(owner.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(owner);
            }
        }

        return key.ToString();
    }

    private sealed class EventOccurrence(ArchetypePath path, OpenEhrScope scope, SourceElement owner, SourceReadOrigin origin)
    {
        public ArchetypePath Path { get; } = path;

        public OpenEhrScope Scope { get; } = scope;

        /// <summary>The source resource whose effective time is the event's time when no mapping gives one.</summary>
        public SourceElement Owner { get; } = owner;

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
