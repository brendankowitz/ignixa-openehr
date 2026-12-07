// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>How an extension mapping changes the model it extends (the mapping <c>extension</c> key).</summary>
public enum ExtensionMethod
{
    /// <summary><c>add</c>: appended to the model's top-level mappings.</summary>
    Add,

    /// <summary><c>append</c>: its <c>followedBy</c> mappings are appended to the target's.</summary>
    Append,

    /// <summary><c>overwrite</c>: replaces the target mapping.</summary>
    Overwrite,
}
