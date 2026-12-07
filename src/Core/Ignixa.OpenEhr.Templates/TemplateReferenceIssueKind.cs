// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Why an ARCHETYPE_INTERNAL_REF could not be followed.</summary>
internal enum TemplateReferenceIssueKind
{
    /// <summary>The target path is not an absolute path of attribute and node-id steps.</summary>
    InvalidTargetPath,

    /// <summary>No constraint in the enclosing archetype instance is at the target path.</summary>
    MissingTarget,

    /// <summary>More than one constraint in the enclosing archetype instance is at the target path.</summary>
    AmbiguousTarget,

    /// <summary>The target's RM type does not conform to the reference's RM type.</summary>
    IncompatibleTarget,

    /// <summary>Resolving the reference re-entered itself in the same archetype instance.</summary>
    Cycle,

    /// <summary>Resolving the reference followed more than <see cref="TemplateConstraintResolver.MaxHops"/> references.</summary>
    HopLimitExceeded,
}
