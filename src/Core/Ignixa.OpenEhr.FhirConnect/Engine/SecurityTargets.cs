// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Which bindings could own a label, and the subset requiring an enclosing-entry fallback because the anchor is unknown.</summary>
internal readonly record struct SecurityTargets(SecuritySite Resource, SecuritySite Root, SecuritySite ResourceEntry = 0, SecuritySite RootEntry = 0)
{
    public static SecurityTargets operator |(SecurityTargets a, SecurityTargets b) =>
        new(a.Resource | b.Resource, a.Root | b.Root, a.ResourceEntry | b.ResourceEntry, a.RootEntry | b.RootEntry);
}
