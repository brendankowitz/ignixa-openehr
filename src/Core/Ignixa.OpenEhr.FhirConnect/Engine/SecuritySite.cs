// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

[Flags]
internal enum SecuritySite
{
    None = 0,
    Other = 1,
    Resource = 2,
    Meta = 4,
    Label = 8,
    Entry = 16,
    Any = Other | Resource | Meta | Label | Entry,
}
