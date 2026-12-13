// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Runs Ignixa.FhirPath work under the invariant culture. The pinned 0.6.108 parses numbers with the current culture,
/// and none of it can be configured: <c>SchemaAwareElement.Value</c> (<c>decimal.TryParse(text)</c>), the parser's
/// decimal literals (<c>decimal.Parse</c>) and the evaluator's string-to-number comparison (<c>Convert.ToDecimal</c>).
/// Under de-DE <c>1.5</c> would read as 15, so a read would select differently by the process culture.
/// </summary>
/// <remarks>
/// The culture is set only for the calling flow and restored before returning, also when the work throws; the work is
/// synchronous, so nothing else observes it. Remove when Ignixa parses invariantly (an upstream need).
/// </remarks>
internal static class CultureNeutral
{
    /// <summary>Returns the result of <paramref name="work"/> run under <see cref="CultureInfo.InvariantCulture"/>.</summary>
    public static T Run<T>(Func<T> work)
    {
        var culture = CultureInfo.CurrentCulture;
        if (ReferenceEquals(culture, CultureInfo.InvariantCulture))
        {
            return work();
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return work();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
