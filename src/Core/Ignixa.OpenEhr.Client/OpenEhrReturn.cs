// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>The <c>Prefer: return=...</c> value sent with a write: what the server should put in the response body.</summary>
public enum OpenEhrReturn
{
    /// <summary>No body; read the new version from <see cref="OpenEhrResponse.ETag"/> and <see cref="OpenEhrResponse.Location"/>.</summary>
    Minimal,

    /// <summary>The stored resource, exposed as <see cref="OpenEhrWriteResponse{T}.Representation"/>.</summary>
    Representation,

    /// <summary>Only its identifier, exposed as <see cref="OpenEhrWriteResponse{T}.Identifier"/>.</summary>
    Identifier,
}
