// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.FhirIntegration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Fails host start when the bound <see cref="FhirIntegrationOptions"/> break the Application's rules
/// (<see cref="FhirIntegrationOptionsValidator"/>), with each failure under the section name
/// (<c>OpenEhr:FhirIntegration:Tenants[0].SourceBaseUrl: ...</c>). The Application validates again when it snapshots the
/// options (<see cref="FhirIntegrationSettings"/>); validating here makes the failure the host's usual
/// <see cref="OptionsValidationException"/>, raised as soon as the options are first read. The messages never quote a
/// configured value.
/// </summary>
internal sealed class FhirIntegrationOptionsValidation : IValidateOptions<FhirIntegrationOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FhirIntegrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        IReadOnlyList<string> failures = FhirIntegrationOptionsValidator.Validate(options);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures.Select(failure => $"{FhirIntegrationOptionsSetup.SectionName}:{failure}"));
    }
}
