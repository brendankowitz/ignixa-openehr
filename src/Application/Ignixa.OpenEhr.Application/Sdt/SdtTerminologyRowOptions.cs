// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// One operator-configured terminology row (<c>OpenEhr:Application:Sdt:TerminologyRows[i]</c>), a mutable bag for binding
/// only: <see cref="SdtSettings"/> validates it (<see cref="SdtOptionsValidator"/>) and snapshots it as an
/// <see cref="Ignixa.OpenEhr.Sdt.SdtTerminologyRow"/>.
/// </summary>
public sealed class SdtTerminologyRowOptions
{
    /// <summary>Gets or sets the terminology group, one of <see cref="SdtOptionsValidator.Groups"/>.</summary>
    public string? Group { get; set; }

    /// <summary>Gets or sets the language of <see cref="Display"/>, such as <c>en</c>.</summary>
    public string? Language { get; set; }

    /// <summary>Gets or sets the code within the group, such as <c>193</c>.</summary>
    public string? Code { get; set; }

    /// <summary>Gets or sets the display text of <see cref="Code"/> in <see cref="Language"/>.</summary>
    public string? Display { get; set; }
}
