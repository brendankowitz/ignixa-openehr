// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

public class BloodPressurePositionFixtureTests
{
    [Fact]
    public void GivenOriginalPositionFixture_WhenParsed_ThenItExposesThePathsAndNamesNeededForConstruction()
    {
        const string observationPath = "/content[openEHR-EHR-OBSERVATION.ignixa_bp_position.v1]";
        const string historyPath = observationPath + "/data[at0001]";
        const string eventPath = historyPath + "/events[at0002]";
        const string samplePath = eventPath + "/data[at0003]/items[at0004]";
        const string positionPath = eventPath + "/state[at0007]/items[at0008]";
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "TestData", "BloodPressurePosition.opt");
        File.Exists(fixturePath).ShouldBeTrue($"the original OPT should be copied to {fixturePath}");

        using var stream = File.OpenRead(fixturePath);
        var template = OperationalTemplateParser.Parse(stream);

        template.Issues.ShouldBeEmpty();
        template.TemplateId.ShouldBe("ignixa_bp_position_smoke");
        template.Language.ShouldNotBeNull().CodeString.ShouldBe("en");
        var composition = template.Definition;
        composition.ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.ignixa_bp_position.v1");
        composition.RmTypeName.ShouldBe("COMPOSITION");
        composition.NodeId.ShouldBe("at0000");
        template.TermText(composition, "at0000", "en").ShouldBe("Pressure position record");

        var observation = template.FindByPath(observationPath).ShouldHaveSingleItem().ShouldBeOfType<CArchetypeRoot>();
        (observation.RmTypeName, observation.NodeId).ShouldBe(("OBSERVATION", "at0000"));
        template.TermText(observation, "at0000", "en").ShouldBe("Blood pressure with position");

        (string Path, string RmType, string Code, string Name)[] locatables =
        [
            (historyPath, "HISTORY", "at0001", "Pressure readings"),
            (eventPath, "POINT_EVENT", "at0002", "Pressure reading"),
            (eventPath + "/data[at0003]", "ITEM_TREE", "at0003", "Measurement data"),
            (samplePath, "ELEMENT", "at0004", "Systolic pressure"),
            (eventPath + "/state[at0007]", "ITEM_TREE", "at0007", "Measurement conditions"),
            (positionPath, "ELEMENT", "at0008", "Body position"),
        ];
        foreach (var (path, rmType, code, name) in locatables)
        {
            var node = template.FindByPath(path).ShouldHaveSingleItem(path);
            (node.RmTypeName, node.NodeId).ShouldBe((rmType, code), path);
            template.TermText(observation, code, "en").ShouldBe(name, path);
            template.TermText(composition, code, "en").ShouldBeNull(path);
        }

        template.FindByPath(observationPath + "/encoding").ShouldHaveSingleItem().RmTypeName.ShouldBe("CODE_PHRASE");
        template.FindByPath(historyPath + "/origin").ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_DATE_TIME");
        template.FindByPath(eventPath + "/time").ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_DATE_TIME");
        template.FindByPath(samplePath + "/value").ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_QUANTITY");
        template.FindByPath(positionPath + "/value").ShouldHaveSingleItem().RmTypeName.ShouldBe("DV_TEXT");
    }
}
