// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>One name a locatable node is generated with.</summary>
/// <param name="Text">The name in the default language, also its <c>localizedName</c>.</param>
/// <param name="LocalizedNames">The name per language.</param>
/// <param name="Code">
/// The local at-code of a name listed by a coded name constraint, or <see langword="null"/> for a term or listed text
/// name: an instance named after it carries a <c>DV_CODED_TEXT</c> name (<c>local::code</c>). Not part of the JSON.
/// </param>
internal sealed record WebTemplateName(string Text, WebTemplateOrderedMap<string> LocalizedNames, string? Code = null);
