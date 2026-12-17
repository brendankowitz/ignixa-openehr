// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>One name a locatable node is generated with.</summary>
/// <param name="Text">The name in the default language, also its <c>localizedName</c>.</param>
/// <param name="LocalizedNames">The name per language.</param>
internal sealed record WebTemplateName(string Text, WebTemplateOrderedMap<string> LocalizedNames);
