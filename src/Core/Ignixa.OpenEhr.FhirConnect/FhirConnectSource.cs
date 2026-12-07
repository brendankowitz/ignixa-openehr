// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>One FHIR Connect YAML file to load.</summary>
/// <param name="Path">Identifies the file in issues (<see cref="FhirConnectIssue.File"/>); it is not opened.</param>
/// <param name="Content">The YAML text.</param>
public sealed record FhirConnectSource(string Path, string Content)
{
    /// <summary>Gets the path used in issues.</summary>
    public string Path { get; } = Path ?? throw new ArgumentNullException(nameof(Path));

    /// <summary>Gets the YAML text.</summary>
    public string Content { get; } = Content ?? throw new ArgumentNullException(nameof(Content));
}
