// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Templates.Tests;

public class TemplateQueryFixtureTests
{
    private const string EvaluationPath = "/content[openEHR-EHR-EVALUATION.test_all_types.v1]/data[at0001]";

    [Theory]
    [InlineData("at0003")]
    [InlineData("at0004")]
    [InlineData("at0005")]
    public void GivenAllTypesInterval_WhenValidating_ThenActualBoundsMustConform(string nodeId)
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types.opt");
        var composition = Load("all_types");
        var evaluation = composition.Content!.OfType<Evaluation>().Single();
        var item = evaluation.Data.ShouldBeOfType<ItemTree>().Items!.OfType<Element>().Single(e => e.ArchetypeNodeId == nodeId);
        var interval = item.Value.ShouldBeOfType<DvInterval<DvOrdered>>();
        var path = $"{EvaluationPath}/items[{nodeId}]/value";

        TemplateValidator.Validate(composition, template).ShouldNotContain(issue => issue.Path.StartsWith(path, StringComparison.Ordinal));

        interval.Lower = nodeId == "at0003" ? new DvQuantity { Units = "kg" } : new DvCount();
        TemplateValidator.Validate(composition, template).ShouldContain(issue => issue.Path == path && issue.Code == "rm-type");
    }

    private static Composition Load(string name) =>
        OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf-query-json", name + ".composition.json")));
}
