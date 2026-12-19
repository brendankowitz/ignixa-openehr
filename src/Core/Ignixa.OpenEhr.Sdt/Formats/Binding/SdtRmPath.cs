// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// Synthesizes the <see cref="SdtIssue.Path"/> of a refusal from template routes: registered RM attribute names and
/// zero-based occurrence indices only, never a key, name, predicate or value. Building stops once the path is longer than
/// an issue keeps.
/// </summary>
internal static class SdtRmPath
{
    private const string ValueAttribute = "value";

    /// <summary>The route step at which a node's own object sits: the element of an element-value node, else the last.</summary>
    public static int ObjectStep(WebTemplateNode node) => node.Kind == WebTemplateNodeKind.ElementValue ? node.Route.Count - 2 : node.Route.Count - 1;

    /// <summary>Returns the path of <paramref name="occurrence"/>'s object; <c>/</c> for the composition.</summary>
    public static string Of(SdtBoundOccurrence? occurrence)
    {
        if (occurrence is null)
        {
            return SdtIssueCodes.RootPath;
        }

        var builder = new StringBuilder();
        WebTemplateNode? previous = null;
        foreach (SdtBoundOccurrence current in occurrence.Chain())
        {
            if (previous?.Kind == WebTemplateNodeKind.ElementValue)
            {
                builder.Append('/').Append(ValueAttribute);
            }

            int objectStep = ObjectStep(current.Node);
            for (int step = 0; step <= objectStep && builder.Length <= SdtIssue.MaxPathLength; step++)
            {
                Append(builder, current.Node.Route[step].Attribute, step == objectStep ? current.Index : null);
            }

            previous = current.Node;
        }

        return builder.ToString();
    }

    /// <summary>Appends <c>/attribute</c> and, for a list position, <c>[index]</c>.</summary>
    public static void Append(StringBuilder builder, string attribute, int? index)
    {
        builder.Append('/').Append(attribute);
        if (index is { } position)
        {
            builder.Append('[').Append(position.ToString(CultureInfo.InvariantCulture)).Append(']');
        }
    }
}
