// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Fails host start when the bound <see cref="OpenEhrApplicationOptions"/> cannot be used: a system id that
/// <see cref="ConfiguredSystemIdProvider"/> rejects (its message names the option and never echoes the value), or a blank
/// default committer name, which would make every commit without a committer invalid.
/// </summary>
internal sealed class OpenEhrApplicationOptionsValidator : IValidateOptions<OpenEhrApplicationOptions>
{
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

        if (string.IsNullOrWhiteSpace(options.DefaultCommitterName))
        {
            failures.Add($"{OpenEhrApplicationOptionsSetup.SectionName}:{nameof(OpenEhrApplicationOptions.DefaultCommitterName)} must not be blank.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // ArgumentException.Message appends " (Parameter 'options')", which names the constructor's parameter, not a setting.
    private static string WithoutParameterName(ArgumentException exception)
    {
        string suffix = $" (Parameter '{exception.ParamName}')";

        return exception.ParamName is not null && exception.Message.EndsWith(suffix, StringComparison.Ordinal)
            ? exception.Message[..^suffix.Length]
            : exception.Message;
    }
}
