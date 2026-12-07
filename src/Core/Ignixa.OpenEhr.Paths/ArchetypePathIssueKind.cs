// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

public enum ArchetypePathIssueKind
{
    /// <summary>The text is not a well-formed archetype path.</summary>
    Syntax,

    /// <summary>The text uses path syntax outside the supported subset, such as <c>//</c>, a parameter or a comparison other than <c>name/value='...'</c>.</summary>
    Unsupported,

    /// <summary>A segment's predicates contradict each other, such as two node ids or a position that is not last and alone in its brackets.</summary>
    Conflict,

    /// <summary>The text is longer than <see cref="ArchetypePath.MaxLength"/>.</summary>
    LimitExceeded,
}
