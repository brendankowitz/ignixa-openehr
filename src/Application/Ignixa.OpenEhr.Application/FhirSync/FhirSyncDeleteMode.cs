// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>What the sync job does with a history entry that deletes a resource.</summary>
public enum FhirSyncDeleteMode
{
    /// <summary>The deletion is skipped: the openEHR data committed for the resource stays as it is.</summary>
    Ignore = 0,

    /// <summary>The deletion is applied to the composition associated with the resource.</summary>
    Delete = 1,
}
