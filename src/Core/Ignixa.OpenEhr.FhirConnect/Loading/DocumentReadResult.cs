// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>The outcome of reading one file: the typed document, or null when any issue is fatal (the file is rejected).</summary>
internal sealed record DocumentReadResult(FhirConnectDocument? Document, IReadOnlyList<FhirConnectIssue> Issues);
