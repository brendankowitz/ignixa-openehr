// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>A position of the result Bundle: the Bundle, one of its entries, or an entry's resource.</summary>
internal sealed record BundlePosition(FhirBundleBuilder Bundle, BundleSite Site, FhirTargetWriter? InlineEntry = null) : FhirPosition
{
    public override string PathText => Site switch
    {
        BundleSite.Bundle => "Bundle",
        BundleSite.Entry => "Bundle.entry",
        _ => "Bundle.entry.resource",
    };

    public override SecuritySite SecuritySite => Site == BundleSite.Entry ? SecuritySite.Entry : SecuritySite.Resource;

    public override void Withhold(FhirWriteOrigin origin, string path)
    {
        // The collection cannot accept a label. Protect the entry associated with this binding, even if
        // the other anchor has since moved to a contained resource. Outside any entry, protect the collection.
        if (InlineEntry is { } entry)
        {
            entry.Withhold(entry.Root.Node, origin, path);
        }
        else
        {
            Bundle.Withhold(origin, path);
        }
    }
}
