// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The drafts a walked constraint contributes to its nearest retained ancestor, in order, with the container
/// cardinalities that ancestor has to carry once the drafts' ids are final.
/// </summary>
internal sealed class WebTemplateDrafts
{
    public List<WebTemplateDraft> Nodes { get; } = [];

    public List<WebTemplatePendingCardinality> Cardinalities { get; } = [];

    public static WebTemplateDrafts Of(WebTemplateDraft draft)
    {
        var drafts = new WebTemplateDrafts();
        drafts.Nodes.Add(draft);
        return drafts;
    }

    public void Add(WebTemplateDrafts other)
    {
        Nodes.AddRange(other.Nodes);
        Cardinalities.AddRange(other.Cardinalities);
    }
}
