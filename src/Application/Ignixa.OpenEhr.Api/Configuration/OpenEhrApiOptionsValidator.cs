// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Fails host start when an <c>OpenEhr:Api</c> limit is out of range, naming every such setting.</summary>
public sealed class OpenEhrApiOptionsValidator : IValidateOptions<OpenEhrApiOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        if (options.MaxTemplateUploadBytes is < 1 or > OpenEhrApiOptions.MaxTemplateUploadBytesLimit)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{OpenEhrApiOptions.SectionName}:{nameof(OpenEhrApiOptions.MaxTemplateUploadBytes)} must be between 1 and {OpenEhrApiOptions.MaxTemplateUploadBytesLimit} bytes (the template parser's character limit at four bytes per character)."));
        }

        if (options.MaxContributionVersions is < 1 or > OpenEhrApiOptions.MaxContributionVersionsLimit)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{OpenEhrApiOptions.SectionName}:{nameof(OpenEhrApiOptions.MaxContributionVersions)} must be between 1 and {OpenEhrApiOptions.MaxContributionVersionsLimit}."));
        }

        if (options.MaxJsonBodyBytes is < 1 or > OpenEhrApiOptions.MaxJsonBodyBytesLimit)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{OpenEhrApiOptions.SectionName}:{nameof(OpenEhrApiOptions.MaxJsonBodyBytes)} must be between 1 and {OpenEhrApiOptions.MaxJsonBodyBytesLimit} bytes."));
        }

        if (options.MaxFhirConnectBodyBytes is < 1 or > OpenEhrApiOptions.MaxFhirConnectBodyBytesLimit)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{OpenEhrApiOptions.SectionName}:{nameof(OpenEhrApiOptions.MaxFhirConnectBodyBytes)} must be between 1 and {OpenEhrApiOptions.MaxFhirConnectBodyBytesLimit} bytes."));
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
