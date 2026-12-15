// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>A typed R4 element read from the source, with the resource that owns it (the innermost resource around it).</summary>
/// <param name="Element">The element. Its <c>Location</c> is in the source view and is not a diagnostic path.</param>
/// <param name="Owner">The resource the element belongs to; for a computed value (a boolean of <c>exists()</c>), the focus's owner.</param>
internal sealed record SourceElement(IElement Element, SourceResource Owner);
