// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Whether a temporal value may or must carry a timezone (AOM <c>VALIDITY_KIND</c>).</summary>
public enum TimezoneValidity
{
    /// <summary>A timezone is required.</summary>
    Mandatory,

    /// <summary>A timezone is allowed.</summary>
    Optional,

    /// <summary>A timezone is not allowed.</summary>
    Prohibited,
}
