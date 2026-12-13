// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Fails host start when an <c>OpenEhr:Api:Aql</c> limit is out of range, naming every such setting.</summary>
public sealed class OpenEhrAqlOptionsValidator : IValidateOptions<OpenEhrAqlOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrAqlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        Check(options.MaxQueryLength, 1, OpenEhrAqlOptions.MaxQueryLengthLimit, nameof(OpenEhrAqlOptions.MaxQueryLength), failures);
        Check(options.MaxQueryParameters, 0, OpenEhrAqlOptions.MaxQueryParametersLimit, nameof(OpenEhrAqlOptions.MaxQueryParameters), failures);
        Check(
            options.MaxQueryParameterValueLength,
            1,
            OpenEhrAqlOptions.MaxQueryParameterValueLengthLimit,
            nameof(OpenEhrAqlOptions.MaxQueryParameterValueLength),
            failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(int value, int minimum, int maximum, string setting, List<string> failures)
    {
        if (value < minimum || value > maximum)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture, $"{OpenEhrAqlOptions.SectionName}:{setting} must be between {minimum} and {maximum}."));
        }
    }
}
