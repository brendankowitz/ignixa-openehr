// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>How a member differs between this generator's web template and the EHRbase capture.</summary>
internal enum OracleChange
{
    /// <summary>The member is written only by this generator.</summary>
    OursOnly,

    /// <summary>The member is written only by EHRbase.</summary>
    OracleOnly,

    /// <summary>Both write the member with different values.</summary>
    Differs,
}
