// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Application;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Fails host start when the bound <see cref="OpenEhrApplicationOptions"/> cannot be used: a system id that
/// <see cref="ConfiguredSystemIdProvider"/> rejects (its message names the option and never echoes the value) or that is
/// longer than <see cref="MaxSystemIdLength"/>, or a blank default committer name, which would make every commit without
/// a committer invalid.
/// </summary>
internal sealed class OpenEhrApplicationOptionsValidator : IValidateOptions<OpenEhrApplicationOptions>
{
    /// <summary>
    /// The most characters of a system id. It is stamped into every version uid and audit a tenant writes, so it is
    /// bounded; 255 is more than any DNS name (253 characters) or practical ISO OID needs.
    /// </summary>
    public const int MaxSystemIdLength = 255;

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        try
        {
            _ = new ConfiguredSystemIdProvider(options);
        }
        catch (ArgumentException exception)
        {
            failures.Add($"{OpenEhrApplicationOptionsSetup.SectionName}:{WithoutParameterName(exception)}");
        }

        if (options.DefaultSystemId.Length > MaxSystemIdLength)
        {
            failures.Add(TooLong(nameof(OpenEhrApplicationOptions.DefaultSystemId)));
        }

        foreach ((int tenant, string systemId) in options.TenantSystemIds.OrderBy(entry => entry.Key))
        {
            if (systemId.Length > MaxSystemIdLength)
            {
                failures.Add(TooLong(string.Create(CultureInfo.InvariantCulture, $"{nameof(OpenEhrApplicationOptions.TenantSystemIds)}:{tenant}")));
            }
        }

        if (string.IsNullOrWhiteSpace(options.DefaultCommitterName))
        {
            failures.Add($"{OpenEhrApplicationOptionsSetup.SectionName}:{nameof(OpenEhrApplicationOptions.DefaultCommitterName)} must not be blank.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static string TooLong(string setting) =>
        string.Create(CultureInfo.InvariantCulture, $"{OpenEhrApplicationOptionsSetup.SectionName}:{setting} must be at most {MaxSystemIdLength} characters.");

    // ArgumentException.Message appends " (Parameter 'options')", which names the constructor's parameter, not a setting.
    private static string WithoutParameterName(ArgumentException exception)
    {
        string suffix = $" (Parameter '{exception.ParamName}')";

        return exception.ParamName is not null && exception.Message.EndsWith(suffix, StringComparison.Ordinal)
            ? exception.Message[..^suffix.Length]
            : exception.Message;
    }
}
