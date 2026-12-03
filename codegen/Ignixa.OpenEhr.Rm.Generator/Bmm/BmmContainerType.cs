// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A BMM container: <c>List</c>, <c>Set</c> or <c>Array</c> of <see cref="Element"/>, or <c>Hash</c>
/// from <see cref="Key"/> to <see cref="Element"/>. <see cref="Key"/> is non-null only for <c>Hash</c>.
/// </summary>
internal sealed record BmmContainerType(string Container, BmmType? Key, BmmType Element) : BmmType
{
    public const string Hash = "Hash";

    public static bool IsContainerName(string name) => name is "List" or "Set" or "Array" or Hash;
}
