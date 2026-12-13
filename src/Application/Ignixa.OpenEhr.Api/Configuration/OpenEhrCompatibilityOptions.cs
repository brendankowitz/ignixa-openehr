// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// Interoperability settings that depart from ITS-REST 1.1 for clients built against another server's shapes, read from
/// <c>OpenEhr:Api:Compatibility</c> setting by setting (<see cref="OpenEhrCompatibilityOptionsSetup"/>). Every one is off
/// by default; none is for production use.
/// </summary>
public sealed class OpenEhrCompatibilityOptions
{
    /// <summary>The configuration section these options are read from.</summary>
    public const string SectionName = "OpenEhr:Api:Compatibility";

    /// <summary>
    /// Gets or sets a value indicating whether the EHR resource embeds the current EHR_STATUS as its <c>ehr_status</c> in
    /// place of the spec's OBJECT_REF to it. False by default. It exists for the openEHR CNF Robot suite, whose keywords
    /// read <c>ehr_status.uid.value</c> from an EHR response (EHRbase's shape).
    /// </summary>
    public bool EmbedEhrStatusInEhr { get; set; }
}
