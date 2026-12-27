// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// Matches an element of a populated RM attribute to the template route steps it can be (design section 6, writing):
/// by node id, RM type (logical members included) and, for same-id siblings, the derived name. Shared by the emitter,
/// which turns matches into fields, and by the fragment route check, which requires them inside fragments.
/// Call-local; charges its comparisons to the operation's ledger.
/// </summary>
internal sealed class SdtRouteMatch(WebTemplate template, string language, SdtLedger ledger)
{
    /// <summary>
    /// True when <paramref name="element"/> can be the object a route step reaches: its node id is the step's predicate
    /// (for a LOCATABLE) and it conforms to the step's RM type, its logical members included.
    /// </summary>
    public bool Fits(WebTemplateRouteStep step, object element, RmTypeInfo? info)
    {
        if (step.Predicate is { } predicate && (element is not Locatable locatable || locatable.ArchetypeNodeId != predicate))
        {
            return false;
        }

        if (info is null)
        {
            // A primitive fits only a step that is not a registered RM type (a STRING value).
            return step.RmType is not { } primitive || !RmTypeRegistry.TryGet(primitive, out _);
        }

        return step.RmType is not { } type || (RmTypeRegistry.TryGet(type, out RmTypeInfo? declared) ? info.Conforms(declared.RmGenericName) && SdtLogicalTypes.Conforms(element, declared, ledger) : info.Conforms(type));
    }

    /// <summary>
    /// Chooses the node of an element several child nodes fit: the value choice of exactly its type, else the one whose
    /// derived name is the element's name (same-id siblings told apart by name).
    /// </summary>
    public WebTemplateNode? Choose((WebTemplateNode Node, int Step)[] candidates, object element, RmTypeInfo? info)
    {
        if (candidates.Length == 1)
        {
            return candidates[0].Node;
        }

        if (candidates.Length == 0)
        {
            return null;
        }

        (WebTemplateNode Node, int Step)[] exact = [.. candidates.Where(route => route.Node.Route[route.Step].RmType == info?.RmName)];
        if (exact.Length == 1)
        {
            return exact[0].Node;
        }

        if (element is Locatable { Name.Value: { } name })
        {
            (WebTemplateNode Node, int Step)[] named = [.. candidates.Where(route => IsNamed(route.Node, name))];
            return named.Length == 1 ? named[0].Node : null;
        }

        return null;
    }

    /// <summary>True when two route steps are the same collapsed level (the same step, or steps of one use site).</summary>
    public static bool SameStep(WebTemplateRouteStep left, WebTemplateRouteStep right) =>
        ReferenceEquals(left, right) || (left.UseSite is not null && ReferenceEquals(left.UseSite, right.UseSite));

    /// <summary>
    /// Whether <paramref name="node"/>'s derived name is <paramref name="name"/>. An element's name is compared with every
    /// candidate's, so a comparison of names of equal length is charged one unit per whole KiB of the name before it is
    /// made (the caller pays each candidate's own unit); names of different lengths differ without being read.
    /// </summary>
    private bool IsNamed(WebTemplateNode node, string name)
    {
        if (SdtLocatableIdentity.NodeName(template, node, language, ledger)?.Value is not { } derived || derived.Length != name.Length)
        {
            return false;
        }

        ledger.ChargeKey(name);
        return string.Equals(derived, name, StringComparison.Ordinal);
    }
}
