// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// How the API writes canonical XML, read from <c>OpenEhr:Api</c> by <see cref="OpenEhrCanonicalXmlOptionsSetup"/> and
/// validated when the host starts. Canonical XML is read in either namespace whatever is set here.
/// </summary>
public sealed class OpenEhrCanonicalXmlOptions
{
    /// <summary>The setting <see cref="CanonicalXmlNamespace"/> is read from.</summary>
    public const string SettingName = "OpenEhr:Api:CanonicalXmlNamespace";

    /// <summary>
    /// Gets or sets the namespace of every canonical XML response: <see cref="OpenEhrXmlNamespace.V2"/> (ITS-XML
    /// Release-2.0.0) by default, or <see cref="OpenEhrXmlNamespace.V1"/> for clients that expect the namespace of the
    /// Release-1 schemas.
    /// </summary>
    public OpenEhrXmlNamespace CanonicalXmlNamespace { get; set; } = OpenEhrXmlNamespace.V2;
}
