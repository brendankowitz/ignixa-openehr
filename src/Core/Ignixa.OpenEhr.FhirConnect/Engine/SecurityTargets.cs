// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Bindings of each anchor whose publication owner has a pending label.</summary>
internal readonly record struct SecurityTargets(SecuritySite Resource, SecuritySite Root)
{
    public static SecurityTargets operator |(SecurityTargets a, SecurityTargets b) =>
        new(a.Resource | b.Resource, a.Root | b.Root);
}
