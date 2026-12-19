// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// A FLAT or STRUCTURED document bound to a web template: every composition field assigned to one RM object slot and
/// every context field recorded, with no slot assigned twice. The same data in either shape stages identically. Values
/// are still undecoded borrowed tokens, valid only during the call.
/// </summary>
/// <param name="Template">The web template the document was bound against.</param>
/// <param name="UsesArchetypeRoot">
/// True when the document spells its root with the root archetype's term (the EHRbase spelling), which admits the
/// read-only context and second-sibling aliases.
/// </param>
/// <param name="Root">The composition.</param>
/// <param name="Context">The <c>ctx/</c> fields, ordered by <see cref="SdtStagedContextField.Key"/>.</param>
internal sealed record SdtStagedDocument(WebTemplate Template, bool UsesArchetypeRoot, SdtStagedObject Root, ImmutableArray<SdtStagedContextField> Context);
