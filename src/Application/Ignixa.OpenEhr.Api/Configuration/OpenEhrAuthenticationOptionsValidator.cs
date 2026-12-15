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

        // Without an audience any token the authority issued for another application would be accepted.
        if (options.Mode == OpenEhrAuthenticationMode.JwtBearer
            && !string.IsNullOrWhiteSpace(options.Authority)
            && string.IsNullOrWhiteSpace(options.Audience))
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:Audience is required when an Authority is configured, " +
                "so that tokens issued for other applications are rejected.");
        }

        if (options.Mode == OpenEhrAuthenticationMode.JwtBearer && string.IsNullOrWhiteSpace(options.TenantClaim))
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:TenantClaim must not be empty in JwtBearer mode; it names the token claim " +
                "that lists the tenants a caller may access.");
        }

        if (options.Mode == OpenEhrAuthenticationMode.JwtBearer && string.IsNullOrWhiteSpace(options.AdminRoleClaim))
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:AdminRoleClaim must not be empty in JwtBearer mode; it names the token claim " +
                "that lists a caller's roles.");
        }

        // Role claim values are split at spaces, so a role holding white space could never be granted.
        if (options.Mode == OpenEhrAuthenticationMode.JwtBearer
            && (string.IsNullOrEmpty(options.AdminRole) || options.AdminRole.Any(char.IsWhiteSpace)))
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:AdminRole must be one value without white space in JwtBearer mode; it is " +
                "the role a caller needs for the admin endpoints.");
        }

        if (!options.RequireHttpsMetadata && !environment.IsDevelopment())
        {
            return ValidateOptionsResult.Fail(
                $"{OpenEhrAuthenticationOptions.SectionName}:RequireHttpsMetadata may be false only in the Development environment " +
                $"(current environment: '{environment.EnvironmentName}'); signing keys must be discovered over HTTPS.");
        }

        return ValidateOptionsResult.Success;
    }
}
