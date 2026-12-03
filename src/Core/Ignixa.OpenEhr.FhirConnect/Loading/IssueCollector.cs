// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Collects the issues of one file, positioning each by its JSON Pointer.</summary>
internal sealed class IssueCollector(string file, SourcePositions positions)
{
    private readonly List<FhirConnectIssue> _issues = [];

    public bool HasFatal => _issues.Exists(i => i.Severity == FhirConnectIssueSeverity.Fatal);

    public void Fatal(string code, string pointer, string message, string? featureId = null) =>
        Add(FhirConnectIssueSeverity.Fatal, code, pointer, message, featureId);

    public void Warning(string code, string pointer, string message) =>
        Add(FhirConnectIssueSeverity.Warning, code, pointer, message, null);

    public bool HasFeatureIssueAt(string pointer) =>
        _issues.Exists(i => i.Code == FhirConnectIssueCodes.UnsupportedFeature && i.Pointer == pointer);

    public SourceLocation Locate(string pointer)
    {
        var position = positions.Locate(pointer);
        return new SourceLocation(file, position.Line, position.Column);
    }

    /// <summary>Returns the issues in file order (stable for issues at the same position).</summary>
    public IReadOnlyList<FhirConnectIssue> ToList() => [.. _issues.OrderBy(i => i.Line).ThenBy(i => i.Column)];

    private void Add(FhirConnectIssueSeverity severity, string code, string pointer, string message, string? featureId)
    {
        var position = positions.Locate(pointer);
        _issues.Add(new FhirConnectIssue(severity, code, message, file, position.Line, position.Column, pointer, featureId));
    }
}
