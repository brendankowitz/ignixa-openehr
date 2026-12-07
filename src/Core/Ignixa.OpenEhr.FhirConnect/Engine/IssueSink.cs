// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The issue list of one conversion. The engine passes it to the FHIR target writer and the Bundle builder, which add
/// their refusals directly; while the engine runs a mapping it sets <see cref="Attribute"/>, so every issue added then
/// that does not name a mapping is stamped with the mapping's name and the openEHR occurrence being mapped.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class IssueSink : ICollection<FhirConnectIssue>
{
    private readonly List<FhirConnectIssue> _issues = [];
    private (string MappingName, string? OpenEhrPath)? _current;

    public int Count => _issues.Count;

    public bool IsReadOnly => false;

    /// <summary>Attributes issues added until the returned scope is disposed, which restores the previous attribution.</summary>
    public AttributionScope Attribute(string mappingName, string? openEhrPath)
    {
        var previous = _current;
        _current = (mappingName, openEhrPath);
        return new AttributionScope(this, previous);
    }

    public void Add(FhirConnectIssue item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _issues.Add(_current is { } current && item.MappingName is null
            ? item with { MappingName = current.MappingName, OpenEhrPath = item.OpenEhrPath ?? current.OpenEhrPath }
            : item);
    }

    public void Clear() => _issues.Clear();

    public bool Contains(FhirConnectIssue item) => _issues.Contains(item);

    public void CopyTo(FhirConnectIssue[] array, int arrayIndex) => _issues.CopyTo(array, arrayIndex);

    public bool Remove(FhirConnectIssue item) => _issues.Remove(item);

    public IEnumerator<FhirConnectIssue> GetEnumerator() => _issues.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Restores the attribution that was current before <see cref="Attribute"/>.</summary>
    internal readonly struct AttributionScope(IssueSink sink, (string MappingName, string? OpenEhrPath)? previous) : IDisposable
    {
        public void Dispose() => sink._current = previous;
    }
}
