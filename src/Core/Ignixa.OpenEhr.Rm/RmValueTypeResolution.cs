// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The outcome of <see cref="RmAttributeInfo.TryResolveValueType"/> for one value of an attribute.
/// </summary>
/// <param name="Logical">
/// The RM type the value has (for example <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>): its attributes carry
/// the nested constraints to enforce, and its <see cref="RmTypeInfo.RmName"/> is the <c>_type</c> to emit.
/// </param>
/// <param name="Storage">
/// The registered closure to <see cref="RmTypeInfo.Create"/> and store in the attribute's CLR property
/// (for example <c>DV_INTERVAL&lt;DV_ORDERED&gt;</c>, because the CLR property is declared once with the
/// widest type). Same as <paramref name="Logical"/> whenever its CLR type fits.
/// </param>
public sealed record RmValueTypeResolution(RmTypeInfo Logical, RmTypeInfo Storage);
