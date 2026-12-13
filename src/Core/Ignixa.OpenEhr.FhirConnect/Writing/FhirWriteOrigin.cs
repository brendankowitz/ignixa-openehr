// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Who asked for a write: positions the issues the writer reports for it.</summary>
/// <param name="Label">Names the mapping (or other source) in issue messages, for example <c>mapping 'systolic'</c>.</param>
/// <param name="Location">The mapping's position; it becomes the issue's file, line and column.</param>
/// <param name="MappingName">
/// The mapping (or model) name the issue is attributed to (<see cref="FhirConnectIssue.MappingName"/>). It is kept on
/// issues raised later, when the resource or the Bundle is built, after the mapping has finished.
/// </param>
/// <param name="OpenEhrPath">The openEHR occurrence being mapped (<see cref="FhirConnectIssue.OpenEhrPath"/>), likewise kept.</param>
public sealed record FhirWriteOrigin(string Label, SourceLocation Location, string? MappingName = null, string? OpenEhrPath = null)
{
    /// <summary>Gets the label used in issue messages.</summary>
    public string Label { get; } = Label ?? throw new ArgumentNullException(nameof(Label));

    /// <summary>Gets the position used for issues.</summary>
    public SourceLocation Location { get; } = Location ?? throw new ArgumentNullException(nameof(Location));
}
