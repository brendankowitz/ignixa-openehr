// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Scope frames of one test read: every frame entered here belongs to the read named <c>read</c>.</summary>
internal static class ScopeExtensions
{
    public static OpenEhrScope Enter(this OpenEhrScope scope, OpenEhrTarget driven, int ordinal) => scope.Enter(driven, "read", ordinal);
}
