// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// The immutable scope of one FLAT or STRUCTURED operation: the template, the document shape and the call's
/// <see cref="SdtLedger"/>. Steps thread their position through their own immutable state (the binder's
/// <c>SdtBindingState</c>, derived with <c>with</c>); every such state shares this context's ledger, so deriving a state
/// spends from the same budget and never restores credit. All mutable state lives in the call-local ledger and driver.
/// </summary>
/// <param name="Template">The web template the document is read against.</param>
/// <param name="Shape">The JSON shape of the document.</param>
/// <param name="Ledger">The call's budget; its options are the operation's options.</param>
internal sealed record SdtContext(WebTemplate Template, SdtShape Shape, SdtLedger Ledger)
{
    /// <summary>Gets the operation's options.</summary>
    public SdtFormatOptions Options => Ledger.Options;
}
