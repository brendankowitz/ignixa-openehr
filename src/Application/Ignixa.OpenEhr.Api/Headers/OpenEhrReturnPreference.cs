// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>The <c>return</c> preference of a <c>Prefer</c> header (RFC 7240 section 4.2, ITS-REST overview).</summary>
public enum OpenEhrReturnPreference
{
    /// <summary><c>return=minimal</c>: no body. The default.</summary>
    Minimal,

    /// <summary><c>return=identifier</c>: a body with only the resource identifier.</summary>
    Identifier,

    /// <summary><c>return=representation</c>: the full resource.</summary>
    Representation,
}
