// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Concrete owners of pending label paths. A child reference gets its own root, not its parent's writer root.</summary>
internal sealed record SecurityGuard(FhirPosition Owner, string Source, SecurityGuard? Next)
{
    public static SecurityGuard? Bind(SecurityTargets targets, MappingScope scope, SecurityGuard? outer)
    {
        var guard = outer;
        BindOne(targets.Resource, scope.Resource);
        BindOne(targets.Root, scope.FhirRoot);
        return guard;

        void BindOne(SecuritySite sites, FhirPosition anchor)
        {
            // Inside an inline entry $resource can still name the collection Bundle. A refused write there
            // must not release the concrete entry being assembled via $fhirRoot.
            var owner = anchor is BundlePosition && scope.FhirRoot is WriterPosition ? scope.FhirRoot : anchor;
            if (sites != 0 && (sites & anchor.SecuritySite) != 0 && guard?.Owner != owner)
            {
                guard = new(owner, scope.OpenEhrRoot.Path.Text, guard);
            }
        }
    }

    public void Fail(FhirWriteOrigin origin, string? path)
    {
        for (SecurityGuard? guard = this; guard is not null; guard = guard.Next)
        {
            guard.Owner.Withhold(origin.OpenEhrPath is null ? origin with { OpenEhrPath = guard.Source } : origin, path ?? guard.Owner.PathText);
        }
    }
}
