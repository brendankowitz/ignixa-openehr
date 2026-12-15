// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>What a successful <see cref="CommitFhirCommand"/> did; the Api answers 201 for <see cref="Created"/> and 200 otherwise.</summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every commit has an outcome: a zero (default) value would be a commit that did nothing, which the writer refuses.")]
public enum CommitFhirOutcome
{
    /// <summary>A new versioned composition was created (and, for a Patient without one, its EHR).</summary>
    Created = 1,

    /// <summary>
    /// A new version of the composition the source resource is associated with was committed (an earlier version of the
    /// same resource was committed before).
    /// </summary>
    Updated = 2,

    /// <summary>The source version was committed before; nothing was written and the composition version it committed is returned.</summary>
    Replayed = 3,
}
