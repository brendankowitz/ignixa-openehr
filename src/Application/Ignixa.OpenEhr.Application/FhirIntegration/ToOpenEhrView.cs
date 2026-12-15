// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The result of <see cref="ToOpenEhrCommand"/>: the engine's conversion, partial results included (the IG allows them),
/// written by <see cref="FhirConnectParametersJson"/>.
/// </summary>
/// <param name="Composition">
/// The COMPOSITION, or null when an engine-level issue is fatal. Not proof of admission: a refused source can yield a
/// metadata-only composition.
/// </param>
/// <param name="Fidelity">The engine's aggregate fidelity.</param>
/// <param name="Issues">Every engine issue, in the engine's order.</param>
/// <param name="Warnings">
/// The server's own fixed warnings about the result, such as entries left unlinked because the source's Patient is on
/// another FHIR server.
/// </param>
/// <param name="SourceAdmitted">
/// Whether the engine admitted the source (<see cref="FhirConnectResult{T}.SourceAdmitted"/>). True does not mean every
/// entry was admitted: dropped entries are among <paramref name="Issues"/>.
/// </param>
public sealed record ToOpenEhrView(
    Composition? Composition, Fidelity Fidelity, IReadOnlyList<FhirConnectIssue> Issues, IReadOnlyList<string> Warnings, bool SourceAdmitted);
