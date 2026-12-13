// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Where a mapping writes: an occurrence of a resource being written (<see cref="WriterPosition"/>), or a position of
/// the result Bundle itself (<see cref="BundlePosition"/>), which only the blood pressure style composition model
/// (<c>fhirConfig.structureDefinition</c> Bundle) addresses.
/// </summary>
internal abstract record FhirPosition
{
    /// <summary>Gets the FHIR path of the position, for issues.</summary>
    public abstract string PathText { get; }

    public abstract SecuritySite SecuritySite { get; }

    public abstract void Withhold(FhirWriteOrigin origin, string path);
}
