// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>A BMM property redeclared by a descendant, as recorded for review in the generated registry.</summary>
internal sealed record RmRedefinition(
    string ClassName,
    string AttributeName,
    BmmType PreviousType,
    BmmType RedefinedType,
    bool PreviousMandatory,
    bool RedefinedMandatory);
