// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>What a resolved FHIR → openEHR target addresses, and so how a value reaches it.</summary>
internal enum OpenEhrTargetKind
{
    /// <summary>
    /// A template node: an RM object the composition builder creates on demand (an entry, a history, an event, a
    /// cluster or an element, or the composition itself). A value given for an ELEMENT goes to its <c>value</c>, and a
    /// date-time given for an event to its <c>time</c>.
    /// </summary>
    Occurrence,

    /// <summary>
    /// An RM attribute below a template node that takes a whole value: one of the data-value alternatives the template
    /// constrains (<c>ELEMENT.value</c>), or a mandatory atomic RM member the template does not constrain (an event's
    /// <c>time</c>, a history's <c>origin</c>).
    /// </summary>
    Leaf,

    /// <summary>A composition or event-context field the construction context supplies; see <see cref="ManagedContextField"/>.</summary>
    Managed,
}
