// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security;
using Ignixa.OpenEhr.Rm;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Behavior of <c>C_CODE_REFERENCE</c> validation, built from synthetic OPTs and the KDS and CNF fixtures.</summary>
public class CodeReferenceTests
{
    private const string CodePath = "/context/other_context[at0010]/item[at0011]/value/defining_code";
    private const string Snomed = "terminology:SNOMED-CT";
    private const string Status = "http://hl7.org/fhir/ValueSet/diagnostic-report-status";
    private const string StatusReference = "ValueSet/$expand?url=" + Status;
    private static readonly TemplateValidationOptions LexicalOptions = new() { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly };

    [Theory]
    [InlineData(ValueSetMembershipPolicy.RequireProvider)]
    [InlineData((ValueSetMembershipPolicy)99)]
    public void GivenAValueSetWithoutAProvider_WhenLexicalOnlyIsNotSelected_ThenMembershipIsUnsupported(ValueSetMembershipPolicy policy)
    {
        var (template, composition) = Host(StatusReference, Status, "final");

        var issue = (policy == ValueSetMembershipPolicy.RequireProvider
            ? TemplateValidator.Validate(composition, template)
            : TemplateValidator.Validate(composition, template, new() { ValueSetMembershipPolicy = policy })).ShouldHaveSingleItem();

        (issue.Path, issue.Code).ShouldBe((CodePath, "unsupported-constraint"));
        issue.Message.ShouldNotContain(Status);
        issue.Message.ShouldNotContain("final");
    }

    [Theory]
    [InlineData(Snomed, "SNOMED-CT", "985571", null)]
    [InlineData(Snomed, "SNOMED-CT", "a b", null)]
    [InlineData(Snomed, "LOINC", "985571", "code-phrase")]
    [InlineData(Snomed, "snomed-ct", "985571", "code-phrase")]
    [InlineData(Snomed, "SNOMED-CT ", "985571", "code-phrase")]
    [InlineData(StatusReference, Status, "final", null)]
    [InlineData(StatusReference, StatusReference, "final", null)]
    [InlineData(StatusReference, "http://hl7.org/fhir/ValueSet/observation-status", "final", "code-phrase")]
    [InlineData(StatusReference, "SNOMED-CT", "final", "code-phrase")]
    [InlineData(StatusReference, Status, "", "code-phrase")]
    [InlineData(StatusReference, Status, " ", "code-phrase")]
    [InlineData(StatusReference, Status, " final", "code-phrase")]
    [InlineData(StatusReference, Status, "final ", "code-phrase")]
    [InlineData(StatusReference, Status, "fi  nal", "code-phrase")]
    [InlineData(StatusReference, Status, "fi\tnal", "code-phrase")]
    [InlineData(StatusReference, Status, "fi\nnal", "code-phrase")]
    [InlineData(StatusReference, Status, "fi\u00A0nal", "code-phrase")]
    [InlineData(StatusReference, Status, "fi\u0001nal", "code-phrase")]
    [InlineData(StatusReference, Status, "final\u007F", "code-phrase")]
    public void GivenCodeReference_WhenValidatingWithoutAHost_ThenTheTerminologyAndCodeSyntaxDecide(
        string reference, string terminology, string code, string? finding)
    {
        var (template, composition) = Host(reference, terminology, code);

        Codes(TemplateValidator.Validate(composition, template, LexicalOptions)).ShouldBe(finding is null ? [] : [finding]);
        if (reference == Snomed)
        {
            Codes(TemplateValidator.Validate(composition, template)).ShouldBe(finding is null ? [] : [finding]);
        }
    }

    [Theory]
    [InlineData("urn:oid:1.2.3")]
    [InlineData("terminology:")]
    [InlineData("Terminology:SNOMED-CT")]
    [InlineData("terminology:SNOMED-CT?subset=x")]
    [InlineData("terminology:SNOMED CT")]
    [InlineData("ValueSet/$expand?url=")]
    [InlineData("ValueSet/$expand?url=http://x/vs|1.0")]
    [InlineData("ValueSet/$expand?url=http://x/vs&count=1")]
    [InlineData("valueset/$expand?url=http://x/vs")]
    public void GivenAnUnrecognizedReferenceShape_WhenValidating_ThenItFailsClosedEvenWithAHost(string reference)
    {
        var (template, composition) = Host(reference, "SNOMED-CT", "985571");
        var membership = new Membership(CodeMembership.Member);

        TemplateWalker.Single<CCodePhrase>(template, CodePath).Reference.ShouldBeNull();
        TemplateValidator.Validate(composition, template).Select(issue => (issue.Path, issue.Code))
            .ShouldBe([(CodePath, "unsupported-constraint")]);
        TemplateValidator.Validate(composition, template, new() { CodeReferenceMembership = membership })
            .Select(issue => (issue.Path, issue.Code)).ShouldBe([(CodePath, "unsupported-constraint")]);
        membership.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Snomed, false, "SNOMED-CT")]
    [InlineData(StatusReference, true, Status)]
    public void GivenARecognizedReference_WhenParsing_ThenItIsPreparedOnce(string text, bool isValueSet, string name)
    {
        var (template, _) = Host(text, "x", "y");

        var reference = TemplateWalker.Single<CCodePhrase>(template, CodePath).Reference.ShouldNotBeNull();

        reference.Text.ShouldBe(text);
        reference.IsValueSet.ShouldBe(isValueSet);
        reference.Name.ShouldBe(name);
        TemplateWalker.Single<CCodePhrase>(template, CodePath).Reference.ShouldBeSameAs(reference);
    }

    [Theory]
    [InlineData(CodeMembership.Member, null, ValueSetMembershipPolicy.RequireProvider)]
    [InlineData(CodeMembership.NotMember, "code-phrase", ValueSetMembershipPolicy.RequireProvider)]
    [InlineData(CodeMembership.Unknown, "unsupported-constraint", ValueSetMembershipPolicy.RequireProvider)]
    [InlineData((CodeMembership)99, "unsupported-constraint", ValueSetMembershipPolicy.RequireProvider)]
    [InlineData(CodeMembership.Unknown, "unsupported-constraint", ValueSetMembershipPolicy.LexicalOnly)]
    public void GivenAHost_WhenItAnswers_ThenOnlyMemberPassesAndEverythingElseFailsClosed(
        CodeMembership answer, string? finding, ValueSetMembershipPolicy policy)
    {
        var (template, composition) = Host(StatusReference, Status, "final");
        var membership = new Membership(answer);

        var findings = TemplateValidator.Validate(composition, template,
            new() { CodeReferenceMembership = membership, ValueSetMembershipPolicy = policy });

        Codes(findings).ShouldBe(finding is null ? [] : [finding]);
        var call = membership.Calls.ShouldHaveSingleItem();
        call.Reference.ShouldBeSameAs(TemplateWalker.Single<CCodePhrase>(template, CodePath).Reference);
        (call.Terminology, call.Code).ShouldBe((Status, "final"));
    }

    [Theory]
    [InlineData(Snomed, "LOINC", "985571")]
    [InlineData(Snomed, "SNOMED-CT", " 985571")]
    [InlineData(Snomed, "SNOMED-CT", "")]
    public void GivenAHost_WhenTheTerminologyOrCodeSyntaxFails_ThenTheHostIsNotAsked(string reference, string terminology, string code)
    {
        var (template, composition) = Host(reference, terminology, code);
        var membership = new Membership(CodeMembership.Member);

        Codes(TemplateValidator.Validate(composition, template, new() { CodeReferenceMembership = membership })).ShouldBe(["code-phrase"]);
        membership.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAHost_WhenTheMessageIsReported_ThenItNamesNoInstanceOrReferenceText()
    {
        var (template, composition) = Host(StatusReference, "secret-terminology", "secret code ");
        var other = Host(StatusReference, Status, "secret-code");

        var mismatch = TemplateValidator.Validate(composition, template, LexicalOptions).ShouldHaveSingleItem();
        var syntax = TemplateValidator.Validate(Host(StatusReference, Status, "secret code ").Composition, template, LexicalOptions)
            .ShouldHaveSingleItem();
        var notMember = TemplateValidator.Validate(other.Composition, other.Template,
            new() { CodeReferenceMembership = new Membership(CodeMembership.NotMember) }).ShouldHaveSingleItem();
        var unknown = TemplateValidator.Validate(other.Composition, other.Template,
            new() { CodeReferenceMembership = new Membership(CodeMembership.Unknown) }).ShouldHaveSingleItem();

        foreach (var issue in new[] { mismatch, syntax, notMember, unknown })
        {
            issue.Message.ShouldNotContain("secret");
            issue.Message.ShouldNotContain("hl7.org");
            issue.Message.ShouldNotContain("ValueSet");
        }
    }

    [Fact]
    public void GivenALongMalformedCode_WhenTheBudgetIsSmall_ThenTheWorkLimitIsReportedBeforeTheCodeIsScanned()
    {
        // A leading space makes the code malformed at its first character; a scan that ran before the debit would
        // report that instead of the work limit.
        var (template, composition) = Host(StatusReference, Status, " " + new string('x', 1_000_000));

        var issue = TemplateValidator.Validate(composition, template, LexicalOptions with { MaxWorkUnits = 1_000 }).ShouldHaveSingleItem();

        issue.Message.ShouldBe(WorkLimitMessage);
    }

    [Fact]
    public void GivenAHost_WhenTheBudgetIsMeasured_ThenCodeTextIsDebitedForTheSyntaxCheckAndTheHostCall()
    {
        var (shortTemplate, shortComposition) = Host(Snomed, "SNOMED-CT", new string('1', 64));
        var (longTemplate, longComposition) = Host(Snomed, "SNOMED-CT", new string('1', 64 * 50));
        var host = new Membership(CodeMembership.Member);

        var syntaxOnly = Need(longComposition, longTemplate, null) - Need(shortComposition, shortTemplate, null);
        var withHost = Need(longComposition, longTemplate, host) - Need(shortComposition, shortTemplate, host);

        syntaxOnly.ShouldBeGreaterThanOrEqualTo(49);
        withHost.ShouldBeGreaterThanOrEqualTo(2 * 49);
    }

    [Fact]
    public void GivenAHost_WhenTheReferenceTextIsLong_ThenOnlyTheHostCallIsDebitedForIt()
    {
        var longName = new string('v', 64 * 50);
        var (shortTemplate, shortComposition) = Host(StatusReference, Status, "final");
        var (longTemplate, longComposition) = Host("ValueSet/$expand?url=" + longName, longName, "final");
        var host = new Membership(CodeMembership.Member);

        // The instance terminology_id grows with the name, so the no-host difference is its comparison alone.
        long withoutHost = Need(longComposition, longTemplate, null) - Need(shortComposition, shortTemplate, null);
        long withHost = Need(longComposition, longTemplate, host) - Need(shortComposition, shortTemplate, host);
        var referenceUnits = TextWork.Units(("ValueSet/$expand?url=" + longName).Length) - TextWork.Units(StatusReference.Length);
        var terminologyUnits = TextWork.Units(longName.Length) - TextWork.Units(Status.Length);

        withoutHost.ShouldBe(terminologyUnits);
        (withHost - withoutHost).ShouldBe(referenceUnits + terminologyUnits);
    }

    [Fact]
    public void GivenAHost_WhenTheBudgetIsOneUnitShortOfTheCall_ThenTheHostIsNotCalledAndOneWorkFindingIsReported()
    {
        var (template, composition) = Host(StatusReference, Status, "final");
        var host = new Membership(CodeMembership.Member);
        var need = Need(composition, template, host);
        host.Calls.Clear();

        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need - 1, CodeReferenceMembership = host })
            .ShouldHaveSingleItem();

        issue.Message.ShouldBe(WorkLimitMessage);
        host.Calls.ShouldBeEmpty();
        TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need, CodeReferenceMembership = host }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAHost_WhenValidatingAParsedOpt_ThenNoOptTextIsReprocessed()
    {
        var (template, composition) = Host(StatusReference, Status, "final");
        var reads = new List<string>();

        var findings = TemplateValidator.ValidateCore(composition, template,
            new() { CodeReferenceMembership = new Membership(CodeMembership.Member) }, null, CancellationToken.None,
            observeOptText: reads.Add);

        findings.ShouldBeEmpty();
        reads.ShouldBeEmpty();
    }

    [Fact]
    public void GivenCnfAllTypes_WhenReadingTheSnomedReference_ThenItIsPreparedAsATerminologyId()
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types.opt");
        var reference = TemplateWalker.Single<CCodePhrase>(
            template, "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value/defining_code");

        reference.Reference.ShouldNotBeNull().Name.ShouldBe("SNOMED-CT");
        reference.TerminologyId.ShouldBeNull();
    }

    private static int Need(Composition composition, OperationalTemplate template, ICodeReferenceMembership? membership)
    {
        var (low, high) = (1, 1_000_000);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var exhausted = TemplateValidator.Validate(composition, template,
                LexicalOptions with { MaxWorkUnits = middle, CodeReferenceMembership = membership })
                .Any(issue => issue.Message == WorkLimitMessage);
            if (exhausted)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static string[] Codes(IReadOnlyList<TemplateValidationIssue> issues) => [.. issues.Select(issue => issue.Code)];

    private static (OperationalTemplate Template, Composition Composition) Host(string reference, string terminology, string code)
    {
        var constraint = $"<children xsi:type=\"C_CODE_REFERENCE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences("1", "1")}" +
            $"<node_id /><referenceSetUri>{SecurityElement.Escape(reference)}</referenceSetUri></children>";
        var element = ComplexObject("ELEMENT", "at0011", Attribute("value", ComplexObject("DV_CODED_TEXT", "", Attribute("defining_code", constraint))));
        var context = ComplexObject("EVENT_CONTEXT", "", Attribute("other_context",
            ComplexObject("ITEM_SINGLE", "at0010", Attribute("item", element))));
        var template = Fixtures.ParseXml(Template(Attribute("context", context)));
        var composition = new Composition
        {
            ArchetypeNodeId = RootArchetypeId,
            ArchetypeDetails = new Archetyped
            {
                ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
                TemplateId = new TemplateId { Value = template.TemplateId },
                RmVersion = "1.1.0",
            },
            Context = new EventContext
            {
                OtherContext = new ItemSingle
                {
                    ArchetypeNodeId = "at0010",
                    Item = new Element
                    {
                        ArchetypeNodeId = "at0011",
                        Value = new DvCodedText
                        {
                            Value = "label",
                            DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code },
                        },
                    },
                },
            },
        };

        return (template, composition);
    }

    private sealed class Membership(CodeMembership answer) : ICodeReferenceMembership
    {
        public List<(CodeReference Reference, string Terminology, string Code)> Calls { get; } = [];

        public CodeMembership Contains(CodeReference reference, string terminologyId, string codeString)
        {
            Calls.Add((reference, terminologyId, codeString));
            return answer;
        }
    }
}
