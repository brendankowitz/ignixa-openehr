// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The <c>preprocessor</c> block: file-level conditions and the hierarchy mapping.</summary>
public sealed record Preprocessor(MappingCondition? FhirCondition, MappingCondition? OpenEhrCondition, HierarchyPreprocessor? Hierarchy);
