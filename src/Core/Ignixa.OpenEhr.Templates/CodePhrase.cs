// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A terminology code as written in a template (RM <c>CODE_PHRASE</c>).</summary>
/// <param name="TerminologyId">The terminology identifier, such as <c>openehr</c> or <c>local</c>.</param>
/// <param name="CodeString">The code within that terminology.</param>
public sealed record CodePhrase(string TerminologyId, string CodeString);
