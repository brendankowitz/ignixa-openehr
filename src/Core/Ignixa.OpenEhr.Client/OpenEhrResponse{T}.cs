// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>A successful read: the parsed body and the response metadata.</summary>
public sealed class OpenEhrResponse<T> : OpenEhrResponse
{
    internal OpenEhrResponse(OpenEhrResponse metadata, T value)
        : base(metadata) => Value = value;

    public T Value { get; }
}
