// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Classifies validated, composed meta.security targets. Only exact element steps advance the path.</summary>
internal sealed class SecurityTarget(string? text)
{
    private readonly FhirPathSpec? _path = FhirPathSpec.Parse(text, out _);

    public SecurityTargets Owners(SecuritySite sites)
    {
        if (_path is null)
        {
            // An unresolvable ancestor of a reference/slot may still prevent dispatch of a known label.
            return (sites & SecuritySite.Other) == 0 ? default : new(SecuritySite.Any, SecuritySite.Any, SecuritySite.Any, SecuritySite.Any);
        }

        var from = Start(SecuritySite.Other) | Start(SecuritySite.Resource) | Start(SecuritySite.Entry) | Start(SecuritySite.Meta) | Start(SecuritySite.Label);
        return _path.Anchor == FhirAnchor.Resource ? new(from, 0) : new(0, from);

        SecuritySite Start(SecuritySite start)
        {
            var site = start;
            foreach (var step in _path.Chunks)
            {
                site = (site, step.Text) switch
                {
                    (SecuritySite.Resource, "entry") => SecuritySite.Entry,
                    (SecuritySite.Entry, "resource") => SecuritySite.Resource,
                    (SecuritySite.Resource, "meta") => SecuritySite.Meta,
                    (SecuritySite.Meta, "security") or (SecuritySite.Label, _) => SecuritySite.Label,
                    _ => SecuritySite.Other,
                };
            }

            return (site & sites) != 0 ? start : 0;
        }
    }

    public static SecuritySite SiteOf(WriteNode node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (current.Element?.Name == "security" && FhirTargetWriter.IsResourceMeta(parent))
            {
                return SecuritySite.Label;
            }
        }

        return node.Parent is null ? SecuritySite.Resource : FhirTargetWriter.IsResourceMeta(node) ? SecuritySite.Meta : SecuritySite.Other;
    }
}
