// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>A YAML file read into a JSON tree, with the YAML position of every node.</summary>
internal sealed record YamlDocument(JsonNode Root, SourcePositions Positions);
