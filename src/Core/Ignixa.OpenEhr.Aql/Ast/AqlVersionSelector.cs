// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>Which versions a <c>VERSION</c> class ranges over: <c>[LATEST_VERSION]</c> or <c>[ALL_VERSIONS]</c>.</summary>
public enum AqlVersionSelector
{
    LatestVersion,
    AllVersions,
}
