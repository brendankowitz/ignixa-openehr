// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Fails host start when <c>OpenEhr:Storage:Provider</c> names a provider this build does not have.</summary>
internal sealed class OpenEhrStorageOptionsValidator : IValidateOptions<OpenEhrStorageOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.IsInMemory
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{OpenEhrStorageOptions.SectionName}:Provider must be '{OpenEhrStorageOptions.InMemoryProvider}'; it is the only storage provider in this build.");
    }
}
