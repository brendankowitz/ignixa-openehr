// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A successful write. What the body held depends on the <see cref="OpenEhrReturn"/> the server honoured: nothing,
/// the stored <see cref="Representation"/>, or only its <see cref="Identifier"/>; at most one of them is set.
/// </summary>
public sealed class OpenEhrWriteResponse<T> : OpenEhrResponse
    where T : class
{
    internal OpenEhrWriteResponse(OpenEhrResponse metadata, T? representation, string? identifier)
        : base(metadata)
    {
        Representation = representation;
        Identifier = identifier;
    }

    public T? Representation { get; }

    public string? Identifier { get; }
}
