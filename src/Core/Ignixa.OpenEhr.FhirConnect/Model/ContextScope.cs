// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The context <c>scope</c>.</summary>
public enum ContextScope
{
    /// <summary><c>root</c> (the default): addressable by template id.</summary>
    Root,

    /// <summary><c>sub</c>: entered only through <c>slotContext</c> from another context.</summary>
    Sub,
}
