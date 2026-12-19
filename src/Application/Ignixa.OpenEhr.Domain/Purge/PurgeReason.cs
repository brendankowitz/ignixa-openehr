// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>Why a physical delete was made; a fixed vocabulary, persisted by its numeric code.</summary>
public enum PurgeReason
{
    /// <summary>The data subject's erasure right (GDPR Article 17).</summary>
    GdprErasure = 1,

    /// <summary>An administrative correction, such as data committed to the wrong EHR or tenant.</summary>
    AdministrativeCorrection = 2,
}
