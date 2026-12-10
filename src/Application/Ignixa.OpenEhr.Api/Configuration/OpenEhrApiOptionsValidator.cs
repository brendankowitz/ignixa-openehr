// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Fails host start when an <c>OpenEhr:Api</c> limit is out of range.</summary>
public sealed class OpenEhrApiOptionsValidator : IValidateOptions<OpenEhrApiOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.MaxTemplateUploadBytes is >= 1 and <= OpenEhrApiOptions.MaxTemplateUploadBytesLimit
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"{OpenEhrApiOptions.SectionName}:{nameof(OpenEhrApiOptions.MaxTemplateUploadBytes)} must be between 1 and {OpenEhrApiOptions.MaxTemplateUploadBytesLimit} bytes (the template parser's character limit at four bytes per character)."));
    }
}
