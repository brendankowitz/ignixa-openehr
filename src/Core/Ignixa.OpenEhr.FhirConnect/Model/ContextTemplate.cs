// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The context <c>template</c>: the operational template id and its <c>sem_ver</c>.</summary>
public sealed record ContextTemplate(string? Id, string? SemVer);
