// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// What a FHIR → openEHR conversion established about its source (ruling 1): whether the source was admitted, its root
/// resource and its Patient subject. The engine reports admission and identity itself (Core p11b); Application reads
/// them only from the engine's result, never by parsing the submitted bytes a second time.
/// </summary>
/// <param name="SourceAdmitted">
/// Whether the engine admitted the whole source. A refused source can still yield a metadata-only composition, so
/// admission is never inferred from a produced composition.
/// </param>
/// <param name="Root">The root resource, when the engine established it.</param>
/// <param name="Subject">The source's one Patient subject, when the engine established it.</param>
public sealed record FhirSourceSummary(bool SourceAdmitted, FhirSourceRoot? Root, FhirSourceSubject? Subject);
