// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>An accepted document whose name is unique, with its file for positioning issues.</summary>
internal sealed record Registered<TDocument>(TDocument Document, SourceFile File)
    where TDocument : FhirConnectDocument
{
    public string Name => Document.Metadata.Name;
}
