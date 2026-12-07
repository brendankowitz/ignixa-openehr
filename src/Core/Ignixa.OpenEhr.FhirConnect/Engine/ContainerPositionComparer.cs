// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

internal sealed class ContainerPositionComparer : IEqualityComparer<ContainerPosition>
{
    public static readonly ContainerPositionComparer Instance = new();

    public bool Equals(ContainerPosition x, ContainerPosition y) =>
        ReferenceEquals(x.Parent, y.Parent) && string.Equals(x.Attribute, y.Attribute, StringComparison.Ordinal);

    public int GetHashCode(ContainerPosition obj) => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Parent), StringComparer.Ordinal.GetHashCode(obj.Attribute));
}
