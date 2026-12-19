// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Compositions;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>A template's example composition, rendered and ready to send, with the generation's warnings counted by code.</summary>
/// <param name="Document">The example in the requested representation; it has no uid.</param>
/// <param name="Warnings">The warnings of generating the example, counted by code (<see cref="SdtWarningCount.Of"/>); empty when there were none.</param>
public sealed record TemplateExampleDocument(CompositionDocument Document, ImmutableArray<SdtWarningCount> Warnings);
