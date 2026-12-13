// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrAuditHeadersTests
{
    private const string AuditDetailsInvalid = "The openehr-audit-details header is not valid.";
    private const string VersionInvalid = "The openehr-version header is not valid.";

    [Fact]
    public void GivenNoAuditHeaders_WhenParsed_ThenTheInputSuppliesNothing()
    {
        OpenEhrResult<AuditInput> result = OpenEhrAuditHeaders.Parse(new HeaderDictionary());

        result.Value.ShouldBeSameAs(AuditInput.Empty);
    }

    [Fact]
    public void GivenTheSpecExampleHeaders_WhenParsed_ThenEveryPartIsBuilt()
    {
        // ITS-REST 1.1.0 overview, "openehr-version and openehr-audit-details" (specifications-ITS-REST 9d25ea78).
        var headers = new HeaderDictionary
        {
            ["openehr-version"] = "lifecycle_state.code_string=\"532\"",
            ["openehr-audit-details"] = new([
                "change_type.code_string=\"251\"",
                "description.value=\"An updated composition contribution description\"",
                "committer.name=\"John Doe\",committer.external_ref.id=\"BC8132EA-8F4A-11E7-BB31-BE2E44B06B34\",committer.external_ref.namespace=\"demographic\",committer.external_ref.type=\"PERSON\"",
                "system_id=\"example.openehr.systemid\"",
            ]),
        };

        AuditInput audit = OpenEhrAuditHeaders.Parse(headers).Value;

        AssertCoded(audit.LifecycleState, "532", "complete");
        AssertCoded(audit.ChangeType, "251", "modification");
        audit.Description.ShouldNotBeNull().Value.ShouldBe("An updated composition contribution description");
        PartyIdentified committer = audit.Committer.ShouldBeOfType<PartyIdentified>();
        committer.Name.ShouldBe("John Doe");
        PartyRef reference = committer.ExternalRef.ShouldNotBeNull();
        reference.Id.ShouldBeOfType<HierObjectId>().Value.ShouldBe("BC8132EA-8F4A-11E7-BB31-BE2E44B06B34");
        reference.Namespace.ShouldBe("demographic");
        reference.Type.ShouldBe("PERSON");
    }

    [Fact]
    public void GivenTheLegacyHeaderNames_WhenParsed_ThenTheyAreAccepted()
    {
        var headers = new HeaderDictionary
        {
            ["openEHR-VERSION"] = "lifecycle_state.code_string=\"553\"",
            ["openEHR-AUDIT_DETAILS"] = "change_type.code_string=\"250\"",
        };

        AuditInput audit = OpenEhrAuditHeaders.Parse(headers).Value;

        AssertCoded(audit.LifecycleState, "553", "incomplete");
        AssertCoded(audit.ChangeType, "250", "amendment");
    }

    [Fact]
    public void GivenOnlyACommitterName_WhenParsed_ThenTheCommitterHasNoExternalReference()
    {
        var headers = new HeaderDictionary { ["openehr-audit-details"] = "committer.name=\"Jane\"" };

        AuditInput audit = OpenEhrAuditHeaders.Parse(headers).Value;

        PartyIdentified committer = audit.Committer.ShouldBeOfType<PartyIdentified>();
        committer.Name.ShouldBe("Jane");
        committer.ExternalRef.ShouldBeNull();
        audit.ChangeType.ShouldBeNull();
        audit.LifecycleState.ShouldBeNull();
        audit.Description.ShouldBeNull();
    }

    [Fact]
    public void GivenASystemIdOnly_WhenParsed_ThenItIsIgnoredBecauseTheServerStampsTheTenantSystemId()
    {
        var headers = new HeaderDictionary { ["openehr-audit-details"] = "system_id=\"other.system\"" };

        AuditInput audit = OpenEhrAuditHeaders.Parse(headers).Value;

        audit.ShouldBe(AuditInput.Empty);
    }

    [Theory]
    [InlineData("description.value=\"a, b \\\"quoted\\\" and \\\\ back\"", "a, b \"quoted\" and \\ back")]
    [InlineData("  description.value = \"spaced\"  ", "spaced")]
    [InlineData("description.value=\"\"", "")]
    public void GivenQuotedValuesWithCommasEscapesOrWhitespace_WhenParsed_ThenTheValueIsUnquoted(string header, string expected)
    {
        var headers = new HeaderDictionary { ["openehr-audit-details"] = header };

        OpenEhrAuditHeaders.Parse(headers).Value.Description.ShouldNotBeNull().Value.ShouldBe(expected);
    }

    [Fact]
    public void GivenAnUnknownChangeTypeCode_WhenParsed_ThenItIsPassedOnForTheApplicationToJudge()
    {
        var headers = new HeaderDictionary { ["openehr-audit-details"] = "change_type.code_string=\"999\"" };

        AuditInput audit = OpenEhrAuditHeaders.Parse(headers).Value;

        AssertCoded(audit.ChangeType, "999", "999");
    }

    [Theory]
    [InlineData("unknown.key=\"x\"")]
    [InlineData("change_type.value=\"creation\"")]
    [InlineData("Change_Type.code_string=\"249\"")]
    [InlineData("change_type.code_string=249")]
    [InlineData("change_type.code_string=\"249")]
    [InlineData("change_type.code_string")]
    [InlineData("=\"249\"")]
    [InlineData("change_type.code_string=\"249\",")]
    [InlineData("change_type.code_string=\"249\" description.value=\"x\"")]
    [InlineData("change_type.code_string=\"249\",change_type.code_string=\"249\"")]
    [InlineData("committer.external_ref.id=\"not a hier object id\"")]
    [InlineData("")]
    public void GivenAMalformedAuditDetailsHeader_WhenParsed_ThenInvalidWithAFixedMessageThatNeverQuotesIt(string header)
    {
        var headers = new HeaderDictionary { ["openehr-audit-details"] = header };

        OpenEhrResult<AuditInput> result = OpenEhrAuditHeaders.Parse(headers);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([AuditDetailsInvalid]);
    }

    [Fact]
    public void GivenTheSameKeyInTheCurrentAndTheLegacyHeader_WhenParsed_ThenInvalid()
    {
        var headers = new HeaderDictionary
        {
            ["openehr-audit-details"] = "description.value=\"a\"",
            ["openEHR-AUDIT_DETAILS"] = "description.value=\"b\"",
        };

        OpenEhrAuditHeaders.Parse(headers).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([AuditDetailsInvalid]);
    }

    [Theory]
    [InlineData("change_type.code_string=\"249\"")]
    [InlineData("lifecycle_state.value=\"complete\"")]
    [InlineData("lifecycle_state.code_string=532")]
    [InlineData("lifecycle_state.code_string=\"532\",lifecycle_state.code_string=\"553\"")]
    public void GivenAMalformedVersionHeader_WhenParsed_ThenInvalidWithAFixedMessage(string header)
    {
        var headers = new HeaderDictionary { ["openehr-version"] = header };

        OpenEhrAuditHeaders.Parse(headers).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([VersionInvalid]);
    }

    [Fact]
    public void GivenBothHeadersMalformed_WhenParsed_ThenBothAreReported()
    {
        var headers = new HeaderDictionary
        {
            ["openehr-version"] = "x",
            ["openehr-audit-details"] = "y",
        };

        OpenEhrAuditHeaders.Parse(headers).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([VersionInvalid, AuditDetailsInvalid]);
    }

    private static void AssertCoded(DvCodedText? coded, string code, string rubric)
    {
        coded.ShouldNotBeNull();
        coded.Value.ShouldBe(rubric);
        coded.DefiningCode.ShouldNotBeNull().CodeString.ShouldBe(code);
        coded.DefiningCode.TerminologyId.ShouldNotBeNull().Value.ShouldBe("openehr");
    }
}
