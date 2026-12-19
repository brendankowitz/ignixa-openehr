// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>Where a context default's value came from, in precedence order after an explicit field.</summary>
internal enum SdtContextSource
{
    /// <summary>A <c>ctx/</c> family, targeted (<c>ctx/action_time</c>) or general (<c>ctx/time</c>).</summary>
    Context,

    /// <summary>A value the template fixes uniquely, such as its only category code.</summary>
    Template,

    /// <summary>A default the specification states: <c>UTF-8</c>, <c>PARTY_SELF</c>, <c>other care</c>, <c>/.*/</c>.</summary>
    Default,

    /// <summary>A value derived from the document: the composition's language, the earliest event time, an event's origin and offset.</summary>
    Derived,

    /// <summary>The operation's single clock snapshot.</summary>
    Clock,
}
