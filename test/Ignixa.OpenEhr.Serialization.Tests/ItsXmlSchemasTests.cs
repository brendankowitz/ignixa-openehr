// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Pins the behaviour the XSD acceptance tests rely on: <see cref="ItsXmlSchemas.Validate(string)"/> really
/// validates the root, including roots that have no global element declaration (validated through their
/// <c>xsi:type</c>), and counts an element without schema information as a failure.
/// </summary>
public class ItsXmlSchemasTests
{
    private const string Header = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    private const string AuditDetailsContent =
        "<system_id>s</system_id>"
        + "<committer xsi:type=\"PARTY_IDENTIFIED\"><name>n</name></committer>"
        + "<time_committed><value>2020-01-01T10:00:00Z</value></time_committed>"
        + "<change_type><value>creation</value><defining_code><terminology_id><value>openehr</value></terminology_id><code_string>249</code_string></defining_code></change_type>";

    [Fact]
    public void GivenTheVendoredSchemas_WhenTheTestsAreBuilt_ThenEveryXsdIsCopiedToTheOutput()
    {
        ItsXmlSchemas.NotCopied().ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidRootWithoutAGlobalElementButWithXsiType_WhenValidated_ThenThereAreNoErrors()
    {
        var xml = $"<audit_details {Header} xsi:type=\"AUDIT_DETAILS\">{AuditDetailsContent}</audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldBeEmpty();
    }

    [Fact]
    public void GivenARootWithoutAGlobalElementButWithXsiType_WhenItsContentIsInvalid_ThenTheContentErrorIsReported()
    {
        // The .NET validator assesses an undeclared root strictly against its xsi:type, so no wrapper schema is needed.
        var xml = $"<audit_details {Header} xsi:type=\"AUDIT_DETAILS\">{AuditDetailsContent}<bogus/></audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldHaveSingleItem().ShouldContain("invalid child element 'bogus'");
    }

    [Fact]
    public void GivenARootWithoutAGlobalElementOrXsiType_WhenValidated_ThenItFails()
    {
        var xml = $"<audit_details {Header}>{AuditDetailsContent}</audit_details>";

        var errors = ItsXmlSchemas.Validate(xml);

        errors.ShouldNotBeEmpty();
        errors[0].ShouldContain("is not declared");
    }

    [Fact]
    public void GivenAnElementOutsideTheSchemaNamespace_WhenValidated_ThenTheMissingSchemaInformationIsAFailure()
    {
        var errors = ItsXmlSchemas.Validate("<composition xmlns=\"http://schemas.openehr.org/v1\"/>");

        errors.ShouldHaveSingleItem().ShouldContain("Could not find schema information");
    }

    [Fact]
    public void GivenTheV2Schemas_WhenCompiled_ThenTheResourceSchemaIsNotPartOfTheSet()
    {
        // Resource.xsd models the BASE 1.2.0 AOM resource types (TERMINOLOGY_CODE lifecycle_state and so on), which no
        // RM schema includes; RM 1.1.0's RESOURCE_DESCRIPTION and TRANSLATION_DETAILS have no XSD complexType.
        ItsXmlSchemas.ComplexTypeNames().ShouldNotContain("RESOURCE_DESCRIPTION");
        ItsXmlSchemas.ComplexTypeNames().ShouldContain("COMPOSITION");
    }
}
