// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql;

public enum AqlIssueKind
{
    /// <summary>The text is not valid AQL.</summary>
    Syntax,

    /// <summary>The text uses valid AQL outside the supported subset; <see cref="AqlIssue.Construct"/> names it.</summary>
    Unsupported,

    /// <summary>The text exceeds <see cref="AqlParser.MaxQueryLength"/> or <see cref="AqlParser.MaxNestingDepth"/>.</summary>
    LimitExceeded,

    /// <summary>The text parses but is inconsistent, such as a reference to an undefined variable.</summary>
    Semantic,
}
