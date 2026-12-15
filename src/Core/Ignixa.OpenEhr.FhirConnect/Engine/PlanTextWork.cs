// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

internal static class PlanTextWork
{
    private const int CharsPerKiB = 1024 / sizeof(char);

    // As in the source reader, the scalar visit pays for the first KiB, even for an empty string.
    public static int AdditionalUnits(string text) => text.Length == 0 ? 0 : (text.Length - 1) / CharsPerKiB;
}
