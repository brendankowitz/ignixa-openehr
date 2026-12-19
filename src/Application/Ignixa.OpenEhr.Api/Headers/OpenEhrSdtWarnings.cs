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
    public static void Set(
        HttpResponse response,
        ImmutableArray<SdtWarningCount> warnings,
        ImmutableArray<string> allowedCodes)
    {
        if (warnings.IsDefaultOrEmpty)
        {
            return;
        }

        List<string> pairs = [];
        foreach (string code in allowedCodes.Add(SdtWarningCount.Other))
        {
            SdtWarningCount? warning = warnings.FirstOrDefault(item => item.Count > 0 && item.Code == code);
            if (warning is not null)
            {
                pairs.Add(string.Create(CultureInfo.InvariantCulture, $"{code}={warning.Count}"));
            }
        }

        if (pairs.Count > 0)
        {
            response.Headers["OpenEhr-Sdt-Warnings"] = string.Join(", ", pairs);
        }
    }
}
