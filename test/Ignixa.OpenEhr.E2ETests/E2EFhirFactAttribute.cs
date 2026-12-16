// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A fact that needs the FHIR server of the compose stack as well as the openEHR stack and the FHIR source-base setting.
/// It is skipped, not failed, only when no part of that gate fails and a server cannot be reached
/// (<see cref="E2EEnvironment.FhirSkipReason"/>): the FHIR server is named by <see cref="E2EEnvironment.FhirBaseUrlVariable"/>
/// (default <c>http://localhost:18081/tenant/1</c>). While any part fails (an unusable setting, or a server that answers
/// but is not healthy) the test runs and fails with every reason, through <see cref="E2EEnvironment.RequireHealthyFhirBaseUri"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class E2EFhirFactAttribute : FactAttribute
{
    public E2EFhirFactAttribute()
    {
        if (E2EEnvironment.FhirSkipReason is { } reason)
        {
            Skip = reason;
        }
    }
}
