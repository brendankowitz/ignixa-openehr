// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Reflection;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

/// <summary>A template store reads OPT bodies one template at a time; its only listing is the one without them.</summary>
public class TemplateStorePortTests
{
    [Fact]
    public void GivenTheTemplateStorePort_WhenItsReadsAreListed_ThenOnlyTheSummariesAreAList()
    {
        IEnumerable<MethodInfo> methods = typeof(ITemplateStore).GetInterfaces().Append(typeof(ITemplateStore)).SelectMany(port => port.GetMethods());

        methods.Where(method => method.Name.StartsWith("List", StringComparison.Ordinal))
            .Select(method => (method.Name, method.ReturnType))
            .ShouldBe([(nameof(ITemplateSummaryStore.ListSummariesAsync), typeof(Task<IReadOnlyList<TemplateSummary>>))]);
    }
}
