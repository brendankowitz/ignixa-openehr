// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Controls validation of value-set references when no membership provider is configured.</summary>
public enum ValueSetMembershipPolicy
{
    /// <summary>Report an unsupported constraint when a value set cannot be checked. This is the default.</summary>
    RequireProvider = 0,

    /// <summary>Check terminology and code syntax without claiming value-set membership.</summary>
    LexicalOnly,
}
