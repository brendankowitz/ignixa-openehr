// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>Reads the <see cref="FhirSourceSummary"/> of an engine result (ruling 1).</summary>
internal static class FhirSourceSummaryAdapter
{
    /// <summary>
    /// Returns the summary the engine reported with <paramref name="result"/>. Core p11b adds the summary; until then
    /// null, and <c>$commit</c> refuses fail-closed. Never derived from the composition (a refused source can still yield
    /// a metadata-only one) or by parsing the source again.
    /// </summary>
    public static FhirSourceSummary? From(FhirConnectResult<Composition> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return null;
    }
}
