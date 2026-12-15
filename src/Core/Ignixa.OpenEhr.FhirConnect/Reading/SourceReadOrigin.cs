// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>Who asked for a source read: positions the issues the read reports with the asking mapping.</summary>
/// <param name="MappingName">The mapping the issue is attributed to (<see cref="FhirConnectIssue.MappingName"/>).</param>
/// <param name="Location">The mapping's position; it becomes the issue's file, line and column.</param>
/// <param name="OpenEhrPath">The openEHR target being mapped (<see cref="FhirConnectIssue.OpenEhrPath"/>), when known.</param>
internal sealed record SourceReadOrigin(string MappingName, SourceLocation Location, string? OpenEhrPath = null);
