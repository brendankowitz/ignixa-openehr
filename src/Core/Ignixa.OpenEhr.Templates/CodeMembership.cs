// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>The answer of an <see cref="ICodeReferenceMembership"/> lookup.</summary>
public enum CodeMembership
{
    /// <summary>The set or the code is not known to the host; validation fails closed. The default value.</summary>
    Unknown = 0,

    /// <summary>The set is known and contains the code.</summary>
    Member,

    /// <summary>The set is known and does not contain the code.</summary>
    NotMember,
}
