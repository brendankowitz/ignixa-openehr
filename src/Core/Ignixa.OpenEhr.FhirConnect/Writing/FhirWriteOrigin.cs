// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Who asked for a write: positions the issues the writer reports for it.</summary>
/// <param name="Label">Names the mapping (or other source) in issue messages, for example <c>mapping 'systolic'</c>.</param>
/// <param name="Location">The mapping's position; it becomes the issue's file, line and column.</param>
public sealed record FhirWriteOrigin(string Label, SourceLocation Location)
{
    /// <summary>Gets the label used in issue messages.</summary>
    public string Label { get; } = Label ?? throw new ArgumentNullException(nameof(Label));

    /// <summary>Gets the position used for issues.</summary>
    public SourceLocation Location { get; } = Location ?? throw new ArgumentNullException(nameof(Location));
}
