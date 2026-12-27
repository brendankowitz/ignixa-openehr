// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Expressions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>An unknown kind that derives from a known one and inherits its dispatch.</summary>
internal sealed class UnknownChildExpression(Expression focus, string childName) : ChildExpression(focus, childName);
