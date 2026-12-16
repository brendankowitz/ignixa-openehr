// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The result of <see cref="ToFhirQuery"/>: the engine's conversion, partial results included, written by
/// <see cref="FhirConnectBundleJson"/>.
/// </summary>
/// <param name="Bundle">
/// The engine's R4 collection Bundle, or null when an engine-level issue is fatal. The engine's object, so the writer
/// reads it and never changes it.
/// </param>
/// <param name="Fidelity">The engine's aggregate fidelity: lossless exactly when there are no issues.</param>
/// <param name="Issues">Every engine issue, in the engine's order.</param>
public sealed record ToFhirView(JsonObject? Bundle, Fidelity Fidelity, IReadOnlyList<FhirConnectIssue> Issues);
