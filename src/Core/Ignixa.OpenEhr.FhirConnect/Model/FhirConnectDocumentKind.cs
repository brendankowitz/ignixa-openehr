// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The FHIR Connect file type (the top-level <c>type</c> key).</summary>
public enum FhirConnectDocumentKind
{
    /// <summary><c>type: model</c>: archetype-to-resource mappings.</summary>
    Model,

    /// <summary><c>type: extension</c>: changes applied to a model by a context.</summary>
    Extension,

    /// <summary><c>type: context</c>: binds a template and profile to models and extensions.</summary>
    Context,
}
