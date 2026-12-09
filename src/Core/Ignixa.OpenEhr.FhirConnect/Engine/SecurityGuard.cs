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
        BindOne(targets.Resource, targets.ResourceEntry, scope.Resource);
        BindOne(targets.Root, targets.RootEntry, scope.FhirRoot);
        return guard;

        void BindOne(SecuritySite sites, SecuritySite entryFallback, FhirPosition anchor)
        {
            if (sites == 0)
            {
                return;
            }

            var site = anchor.SecuritySite;
            if ((sites & site) == 0)
            {
                return;
            }

            // An indeterminate label may govern the entry even when both known anchors are now contained.
            if ((entryFallback & site) != 0 && anchor is WriterPosition position)
            {
                Protect(position with { Target = position.Writer.Root });
            }

            Protect(anchor);
        }

        void Protect(FhirPosition anchor)
        {
            if (guard?.Owner != anchor)
            {
                guard = new(anchor, scope.OpenEhrRoot.Path.Text, guard);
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
