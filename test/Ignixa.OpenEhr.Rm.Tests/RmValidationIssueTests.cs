// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmValidationIssueTests
{
    [Fact]
    public void GivenFourPositionalArguments_WhenConstructed_ThenRuleDefaultsToMandatory()
    {
        var issue = new RmValidationIssue("/language", "COMPOSITION", "language", "missing");

        issue.Rule.ShouldBe("mandatory");
    }

    [Fact]
    public void GivenIssue_WhenDeconstructed_ThenItHasExactlyTheFourPositionalMembers()
    {
        var issue = new RmValidationIssue("/value", "DV_DATE", "value", "bad") { Rule = RmValidationRules.Iso8601Date };

        var (path, rmTypeName, attributeName, message) = issue;

        $"{path}|{rmTypeName}|{attributeName}|{message}".ShouldBe("/value|DV_DATE|value|bad");
    }

    [Fact]
    public void GivenIssuesDifferingOnlyInRule_WhenCompared_ThenTheyAreNotEqual()
    {
        var mandatory = new RmValidationIssue("/items", "CLUSTER", "items", "m");
        var cardinality = new RmValidationIssue("/items", "CLUSTER", "items", "m") { Rule = RmValidationRules.Cardinality };

        cardinality.ShouldNotBe(mandatory);
        cardinality.ShouldBe(new RmValidationIssue("/items", "CLUSTER", "items", "m") { Rule = "cardinality" });
    }
}
