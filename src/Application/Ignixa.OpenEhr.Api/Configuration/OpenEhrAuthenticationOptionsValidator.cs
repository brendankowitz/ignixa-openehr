// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// Fails host start when authentication is misconfigured. Trust boundary: <see cref="OpenEhrAuthenticationMode.LocalDemo"/>
/// disables authentication, so it must not be enableable outside the Development environment.
/// </summary>
public sealed class OpenEhrAuthenticationOptionsValidator(IHostEnvironment environment) : IValidateOptions<OpenEhrAuthenticationOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrAuthenticationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Enum.IsDefined(options.Mode))
        {
            return ValidateOptionsResult.Fail($"{OpenEhrAuthenticationOptions.SectionName}:Mode is not a valid authentication mode.");
        }

        if (options.Mode == OpenEhrAuthenticationMode.LocalDemo && !environment.IsDevelopment())
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:Mode LocalDemo is allowed only in the Development environment " +
                $"(current environment: '{environment.EnvironmentName}'). It disables authentication.");
        }

        return ValidateOptionsResult.Success;
    }
}
