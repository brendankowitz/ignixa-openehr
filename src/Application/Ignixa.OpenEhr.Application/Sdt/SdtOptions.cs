// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// Configuration of the FLAT and STRUCTURED simplified formats (M1-F29), bound by the host from
/// <c>OpenEhr:Application:Sdt</c>. A mutable bag for binding only: <see cref="SdtSettings"/> validates it
/// (<see cref="SdtOptionsValidator"/>) and snapshots it when it is constructed, which <see cref="OpenEhrApplicationModule"/>
/// does when the container is built, so malformed configuration fails startup and later changes to this object have no
/// effect. The default (no rows) supplies no terminology: a text-only participation mode, which EHRbase writes, is then
/// <c>unresolved-term</c> until the operator configures the row.
/// </summary>
public sealed class SdtOptions
{
    /// <summary>
    /// Gets or sets the elapsed-time limit of one simplified-format operation (<c>OpenEhr:Application:Sdt:MaxElapsedTime</c>,
    /// a <see cref="TimeSpan"/> such as <c>00:00:30</c>): each read, write, example and web template generation of a request
    /// is refused with <c>work-limit</c> once it has run this long, measured from its own start on the host's
    /// <see cref="TimeProvider"/>. It is a safety net polled as work is charged, not a timer that interrupts work.
    /// Greater than zero and less than <see cref="TimeSpan.MaxValue"/>; default 30 seconds
    /// (<see cref="SdtFormatOptions.DefaultMaxElapsedTime"/>). Read once at startup.
    /// </summary>
    public TimeSpan MaxElapsedTime { get; set; } = SdtFormatOptions.DefaultMaxElapsedTime;

    /// <summary>
    /// Gets the operator-owned terminology rows that resolve context short forms (a participation <c>mode</c>, a
    /// <c>setting</c> or a state given by its display text). Empty by default; read once at startup.
    /// </summary>
    public IList<SdtTerminologyRowOptions> TerminologyRows { get; } = new List<SdtTerminologyRowOptions>();
}
