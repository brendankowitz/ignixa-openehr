// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// One cause of a refusal: the content at a JSON pointer into the fixture (<paramref name="Value"/>) and the OPT location it
/// meets: line <paramref name="OptLine"/> of the candidate's OPT holds <paramref name="OptValue"/>. <c>node-id</c> is a
/// fixture defect (the OPT's alternative has another archetype id), and so is <c>item-node-id</c> (the OPT's element has
/// another at-code); <c>list-order</c> is a representation limit of the
/// formats (the OPT orders the alternatives differently from the fixture's list).
/// </summary>
internal sealed record CnfRefusalCause(string Kind, string Pointer, string Value, int OptLine, string OptValue, string Note);
