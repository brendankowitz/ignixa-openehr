// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>A Patient name established by the one-subject check; not proof that the Patient exists on a server.</summary>
/// <param name="ResourceType">The R4 resource type, currently <c>Patient</c>.</param>
/// <param name="LogicalId">The logical id, without a version suffix; never a business identifier.</param>
/// <param name="AbsoluteBase">The established absolute REST base including its final slash, or null for a name in the root Bundle's namespace (the virtual root for a bare resource). A name local only to a nested Bundle is not published.</param>
public sealed record FhirSubjectIdentity(string ResourceType, string LogicalId, string? AbsoluteBase);
