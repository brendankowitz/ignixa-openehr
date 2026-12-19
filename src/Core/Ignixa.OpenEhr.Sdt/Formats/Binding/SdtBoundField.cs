// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>A composition field bound to the template: the occurrence it reaches and where in that occurrence it assigns.</summary>
/// <param name="Field">The field.</param>
/// <param name="Occurrence">The last occurrence, or <see langword="null"/> for the composition itself.</param>
/// <param name="Target">Which object of the occurrence it assigns.</param>
/// <param name="Address">The slot within that object.</param>
/// <param name="Branch">For a merged coded-text value, the alternative the field selects.</param>
/// <param name="History">For <see cref="SdtBoundTarget.History"/>, the route step to the observation's history.</param>
/// <param name="AttributeIndexSpan">Where the index of the address's list attribute is spelled, in the property of <see cref="SdtField.OrdinalOf"/> for the attribute's part.</param>
internal sealed record SdtBoundField(
    SdtField Field,
    SdtBoundOccurrence? Occurrence,
    SdtBoundTarget Target,
    SdtFieldAddress Address,
    SdtValueBranch Branch,
    WebTemplateRouteStep? History,
    SdtSpan AttributeIndexSpan);
