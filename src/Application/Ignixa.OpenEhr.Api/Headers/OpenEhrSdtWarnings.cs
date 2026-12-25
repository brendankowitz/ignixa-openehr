// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using Ignixa.OpenEhr.Application.Sdt;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Headers;

internal static class OpenEhrSdtWarnings
{
    private static readonly ImmutableArray<string> Codes = SdtWarningCount.Codes.AddRange(SdtWarningCount.WebTemplateCodes);

    public static void Set(
        HttpResponse response,
        ImmutableArray<SdtWarningCount> warnings)
    {
        if (warnings.IsDefaultOrEmpty)
        {
            return;
        }

        Span<long> counts = stackalloc long[Codes.Length + 1];
        counts.Clear();
        foreach (SdtWarningCount warning in warnings)
        {
            int index = Codes.IndexOf(warning.Code, StringComparer.Ordinal);
            counts[index < 0 ? Codes.Length : index] += warning.Count;
        }

        List<string> pairs = [];
        for (int index = 0; index < counts.Length; index++)
        {
            if (counts[index] > 0)
            {
                string code = index == Codes.Length ? SdtWarningCount.Other : Codes[index];
                pairs.Add(string.Create(CultureInfo.InvariantCulture, $"{code}={counts[index]}"));
            }
        }

        if (pairs.Count > 0)
        {
            response.Headers["OpenEhr-Sdt-Warnings"] = string.Join(", ", pairs);
        }
    }
}
