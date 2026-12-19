// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// The write side of context (design section 5): writers emit explicit template and RM paths, never <c>ctx/</c>
/// shorthand, except for the two values reading restores without a field. A self composer is written with
/// <c>ctx/composer_self: true</c> (and its reference, if any, as the composer's own fields with
/// <see cref="Values.SdtValueSlot.IsPartySelf"/> set); an entry subject that is a reference-free <c>PARTY_SELF</c> is
/// omitted, as reading defaults it. Everything else that reading would default (language, encoding, setting, times,
/// history origin, action archetype id) is written explicitly, so reading never fans a value out.
/// </summary>
internal static class SdtContextInverse
{
    /// <summary>True when <paramref name="composer"/> is written as <c>ctx/composer_self: true</c>.</summary>
    public static bool UsesComposerSelf(PartyProxy? composer) => composer?.GetType() == typeof(PartySelf);

    /// <summary>True when <paramref name="subject"/> is omitted, since reading an entry without a subject restores it.</summary>
    public static bool OmitsSubject(PartyProxy? subject) => subject?.GetType() == typeof(PartySelf) && subject.ExternalRef is null;
}
