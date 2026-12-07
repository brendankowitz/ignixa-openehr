// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// One allowed ordinal (openEHR profile <c>ORDINAL</c>). The symbol keeps only its code: in a constraint
/// the symbol text carries no meaning (look the text up with <see cref="OperationalTemplate.TermText"/>).
/// </summary>
/// <param name="Value">The ordinal value.</param>
/// <param name="Symbol">The symbol's code.</param>
public sealed record Ordinal(int Value, CodePhrase Symbol);
