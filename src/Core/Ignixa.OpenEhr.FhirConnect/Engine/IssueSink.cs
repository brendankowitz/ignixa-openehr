// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;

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

    public SecurityGuard? Guard { get; set; }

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
        var issue = _current is { } current && item.MappingName is null
            ? item with { MappingName = current.MappingName, OpenEhrPath = item.OpenEhrPath ?? current.OpenEhrPath }
            : item;
        _issues.Add(issue);
        if (Guard is { } guard && issue.Code != FhirConnectIssueCodes.ResourceWithheld)
        {
            var origin = new FhirWriteOrigin($"mapping '{issue.MappingName}'", new SourceLocation(issue.File, issue.Line, issue.Column),
                issue.MappingName, issue.OpenEhrPath ?? _current?.OpenEhrPath);
            guard.Fail(origin, issue.FhirPath);
        }
    }

    public void Clear() => _issues.Clear();

    /// <summary>
    /// Adds an issue recording a proven skip: the mapping does not apply here, so a label it would write is not required,
    /// and the armed <see cref="Guard"/> does not fail. Indeterminate applicability must be added with <see cref="Add"/>.
    /// </summary>
    public void AddSkip(FhirConnectIssue item)
    {
        var guard = Guard;
        Guard = null;
        try
        {
            Add(item);
        }
        finally
        {
            Guard = guard;
        }
    }

    public bool Contains(FhirConnectIssue item) => _issues.Contains(item);

    public void CopyTo(FhirConnectIssue[] array, int arrayIndex) => _issues.CopyTo(array, arrayIndex);

    public bool Remove(FhirConnectIssue item) => _issues.Remove(item);

    public IEnumerator<FhirConnectIssue> GetEnumerator() => _issues.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal void Restore((string MappingName, string? OpenEhrPath)? previous) => _current = previous;
}
