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
/// establish absence (<see cref="SourceReadStatus.RejectedData"/>).
/// </summary>
/// <remarks>
/// At most <see cref="SourceLimits.MaxRejectedPositions"/> are retained; past that the table has
/// <see cref="Overflowed"/>, and the whole source counts as incomplete. Owned by one conversion; not thread-safe.
/// </remarks>
internal sealed class SourceRejections
{
    private readonly Dictionary<JsonObject, List<(string Member, string Path)>> _byHolder = new(ReferenceEqualityComparer.Instance);
    private int _count;

    /// <summary>Gets whether more positions were dropped than are retained, so any read may reach one.</summary>
    public bool Overflowed { get; private set; }

    /// <summary>Gets whether admission dropped nothing.</summary>
    public bool IsEmpty => _count == 0 && !Overflowed;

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
}
