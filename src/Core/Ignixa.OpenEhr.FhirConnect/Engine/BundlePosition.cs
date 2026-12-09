// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>A position of the result Bundle: the Bundle, one of its entries, or an entry's resource.</summary>
internal sealed record BundlePosition(FhirBundleBuilder Bundle, BundleSite Site) : FhirPosition
{
    public override string PathText => Site switch
    {
        BundleSite.Bundle => "Bundle",
        BundleSite.Entry => "Bundle.entry",
        _ => "Bundle.entry.resource",
    };

    public override SecuritySite SecuritySite => Site == BundleSite.Entry ? SecuritySite.Other : SecuritySite.Resource;

    public override void Withhold(FhirWriteOrigin origin, string path) => Bundle.Withhold(origin, path);
}
