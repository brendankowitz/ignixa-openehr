// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A host-supplied source of code set membership for <c>C_CODE_REFERENCE</c> constraints. The validator never
/// contacts a terminology service itself.
/// </summary>
/// <remarks>
/// Implementations must be deterministic, answer from locally pinned data (no network, clock or ambient state),
/// and bound their own lookup work: the validator debits its work budget for the text it passes in and for each
/// call, but cannot observe what the lookup does. An exception thrown here propagates to the caller of the
/// validator. The validator calls this member only after the terminology and the code syntax have passed, and
/// may call it concurrently when a host validates concurrently.
/// </remarks>
public interface ICodeReferenceMembership
{
    /// <summary>Decides whether the code is a member of the referenced set.</summary>
    /// <param name="reference">The prepared reference. Treat its text as untrusted OPT content.</param>
    /// <param name="terminologyId">The <c>terminology_id</c> of the instance code phrase; never empty.</param>
    /// <param name="codeString">The <c>code_string</c> of the instance code phrase; a syntactically valid code.</param>
    CodeMembership Contains(CodeReference reference, string terminologyId, string codeString);
}
