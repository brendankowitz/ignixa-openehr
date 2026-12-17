// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TemplateChangeResultTests
{
    private static readonly TemplateRecord Template = new("vitals", "<template/>", "Vitals", null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void GivenNoPreviousTemplate_WhenReplacedOrDeletedIsBuilt_ThenItThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => new TemplateChangeResult.Replaced(null!));
        Should.Throw<ArgumentNullException>(() => new TemplateChangeResult.Deleted(null!));
        Should.Throw<ArgumentNullException>(() => new TemplateChangeResult.Unchanged(null!));
    }

    [Fact]
    public void GivenTheStoredTemplate_WhenUnchangedIsBuilt_ThenItCarriesItAndDiffersFromReplaced()
    {
        var unchanged = new TemplateChangeResult.Unchanged(Template);

        unchanged.Current.ShouldBe(Template);
        unchanged.ShouldNotBe<TemplateChangeResult>(new TemplateChangeResult.Replaced(Template));
    }

    [Fact]
    public void GivenThePreviousTemplate_WhenReplacedAndDeletedAreBuilt_ThenTheyCarryItAndAreDistinct()
    {
        var replaced = new TemplateChangeResult.Replaced(Template);
        var deleted = new TemplateChangeResult.Deleted(Template);

        replaced.Previous.ShouldBe(Template);
        deleted.Previous.ShouldBe(Template);
        replaced.ShouldNotBe<TemplateChangeResult>(deleted);
        new TemplateChangeResult.NotFound().ShouldBe(new TemplateChangeResult.NotFound());
        new TemplateChangeResult.Referenced().ShouldNotBe<TemplateChangeResult>(new TemplateChangeResult.NotFound());
    }

    [Fact]
    public void GivenTheResultHierarchy_WhenItsKindsAreListed_ThenThereAreExactlyReplacedUnchangedDeletedNotFoundAndReferenced()
    {
        // Pins the closed hierarchy so adding a kind is a deliberate contract change that callers' switches must handle.
        Type[] kinds = typeof(TemplateChangeResult)
            .GetNestedTypes()
            .Where(type => typeof(TemplateChangeResult).IsAssignableFrom(type))
            .ToArray();

        kinds.Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal).ShouldBe(["Deleted", "NotFound", "Referenced", "Replaced", "Unchanged"]);
        kinds.ShouldAllBe(type => type.IsSealed);
    }
}
