// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>Why a reference has no target in the source; each has a fixed, value-free message.</summary>
internal enum ReferenceFailure
{
    /// <summary>The reference resolved.</summary>
    None,

    /// <summary>The Reference has no literal <c>reference</c> (only an identifier, a display or extensions).</summary>
    NoLiteral,

    /// <summary>The text is not a form resolved locally: a search URL, an unknown type, a malformed reference.</summary>
    UnsupportedForm,

    /// <summary>No resource in the namespace has the identity the reference names.</summary>
    NotFound,

    /// <summary>More than one resource has that identity.</summary>
    Ambiguous,

    /// <summary>The resource with that identity was not read, or its fullUrl makes it no target.</summary>
    NotRead,

    /// <summary>The reference names a version no resource with that identity has.</summary>
    WrongVersion,

    /// <summary>The target is of a type the reference, its element or the mapping does not allow.</summary>
    WrongType,

    /// <summary>The target is a resource the traversal is already inside.</summary>
    Cycle,

    /// <summary>An entry of the namespace has a type or id that cannot be read, so no target is certain.</summary>
    IdentityUnknown,

    /// <summary>The origin fullUrl is incomplete and the absolute name has no independent fullUrl hit.</summary>
    IncompleteOrigin,

    /// <summary>A candidate is protected; neither its target nor its version may be used.</summary>
    Withheld,
}
