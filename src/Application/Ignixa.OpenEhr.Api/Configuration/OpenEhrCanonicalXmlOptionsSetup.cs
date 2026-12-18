// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// Reads <see cref="OpenEhrCanonicalXmlOptions"/> from <c>OpenEhr:Api:CanonicalXmlNamespace</c>: absent is
/// <see cref="OpenEhrXmlNamespace.V2"/>; otherwise exactly <c>V1</c> or <c>V2</c> in any case. Anything else (empty,
/// numeric, a comma list, surrounding whitespace, child keys), all of which the configuration binder's enum conversion
/// would either take or turn into a silent default, is thrown as an <see cref="OptionsValidationException"/> naming the
/// setting, never the value.
/// </summary>
internal sealed class OpenEhrCanonicalXmlOptionsSetup(IConfiguration configuration) : IConfigureOptions<OpenEhrCanonicalXmlOptions>
{
    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">The setting is present but is not <c>V1</c> or <c>V2</c>.</exception>
    public void Configure(OpenEhrCanonicalXmlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        IConfigurationSection setting = configuration.GetSection(OpenEhrCanonicalXmlOptions.SettingName);
        if (!setting.Exists())
        {
            return;
        }

        string? value = StrictSettingValues.ScalarValue(setting);
        if (string.Equals(value, nameof(OpenEhrXmlNamespace.V1), StringComparison.OrdinalIgnoreCase))
        {
            options.CanonicalXmlNamespace = OpenEhrXmlNamespace.V1;
        }
        else if (string.Equals(value, nameof(OpenEhrXmlNamespace.V2), StringComparison.OrdinalIgnoreCase))
        {
            options.CanonicalXmlNamespace = OpenEhrXmlNamespace.V2;
        }
        else
        {
            throw new OptionsValidationException(
                Options.DefaultName, typeof(OpenEhrCanonicalXmlOptions), [$"{OpenEhrCanonicalXmlOptions.SettingName} must be V1 or V2."]);
        }
    }
}