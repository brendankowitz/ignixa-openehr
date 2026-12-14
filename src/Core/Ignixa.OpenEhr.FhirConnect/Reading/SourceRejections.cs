// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The schema positions admission dropped from the snapshot (<see cref="SourceAdmission"/>): an element without its R4
/// JSON form, a choice element whose type suffix R4 does not allow, a Bundle entry's or embedded resource that was not
/// read. Each is known by the snapshot object that would have held it and its element name, with its diagnostic path.
/// A dropped position reads as absent, but the source supplied something there, so a read that reaches one does not
/// establish absence (<see cref="SourceReadStatus.RejectedData"/>), and a value that held one is not converted
/// (<see cref="IsWhole"/>).
/// </summary>
/// <remarks>
/// At most <see cref="SourceLimits.MaxRejectedPositions"/> are retained; past that the table has
/// <see cref="Overflowed"/>, and the whole source counts as incomplete. Owned by one conversion; not thread-safe.
/// </remarks>
internal sealed class SourceRejections
{
    /// <summary>
    /// The member a holder is retained under when admission ignored a member R4 does not define inside a data value: it
    /// names no element, so no read asks for it by name, but the holder is not whole (<see cref="IsWhole"/>).
    /// </summary>
    public const string UnknownMember = "\0";

    private readonly Dictionary<JsonObject, List<(string Member, string Path)>> _byHolder = new(ReferenceEqualityComparer.Instance);
    private int _count;

    /// <summary>Gets whether more positions were dropped than are retained, so any read may reach one.</summary>
    public bool Overflowed { get; private set; }

    /// <summary>Gets whether admission dropped nothing.</summary>
    public bool IsEmpty => _count == 0 && !Overflowed;

    /// <summary>Gets how many positions admission has dropped so far, up to the first past the cap, so a caller can tell whether a step dropped any.</summary>
    public int Retained => _count;

    /// <summary>
    /// Retains that the element <paramref name="member"/> of <paramref name="holder"/> was dropped. Returns false the one
    /// time the table overflows, so the caller reports that the source as a whole is incomplete.
    /// </summary>
    public bool Retain(JsonObject holder, string member, string diagnosticPath)
    {
        if (Overflowed)
        {
            return true;
        }

        if (++_count > SourceLimits.MaxRejectedPositions)
        {
            Overflowed = true;
            _byHolder.Clear();
            return false;
        }

        if (!_byHolder.TryGetValue(holder, out var members))
        {
            _byHolder[holder] = members = [];
        }

        members.Add((member, diagnosticPath));
        return true;
    }

    /// <summary>
    /// Returns the diagnostic path of the dropped element that asking <paramref name="holder"/> for
    /// <paramref name="member"/> (any member when null) would reach, or null when it reaches none. A choice is reached by
    /// its name and by any typed spelling of it (<c>value</c>, <c>valueQuantity</c>).
    /// </summary>
    public string? Reached(JsonObject? holder, string? member)
    {
        if (holder is null || !_byHolder.TryGetValue(holder, out var members))
        {
            return null;
        }

        foreach (var (name, path) in members)
        {
            if (member is null || member == name
                || (member.Length > name.Length && member.StartsWith(name, StringComparison.Ordinal) && char.IsAsciiLetterUpper(member[name.Length])))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns whether <paramref name="fragment"/> (a value of the snapshot, or a primitive's <c>_</c> sibling) lacks a
    /// position admission dropped from it, at any depth: true when it holds none. A value missing one of its members is not
    /// the value supplied (a dropped <c>comparator</c> would turn "&lt;120" into 120). Past the retained positions no
    /// value is whole. The walk visits each JSON value of the fragment once; the caller charges it first.
    /// </summary>
    public bool IsWhole(JsonNode? fragment)
    {
        if (Overflowed)
        {
            return false;
        }

        if (_count == 0 || fragment is null)
        {
            return true;
        }

        Stack<JsonNode> pending = [];
        pending.Push(fragment);
        while (pending.TryPop(out var current))
        {
            if (current is JsonObject holder && _byHolder.ContainsKey(holder))
            {
                return false;
            }

            var children = current switch
            {
                JsonObject members => members.Select(member => member.Value),
                JsonArray items => items,
                _ => [],
            };
            foreach (var child in children)
            {
                if (child is not null)
                {
                    pending.Push(child);
                }
            }
        }

        return true;
    }
}
