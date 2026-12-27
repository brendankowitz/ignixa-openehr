// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template gate recognises a template's parser warnings among a COMPOSITION's findings by an index of their text,
/// built once per template for one check, not once per COMPOSITION: a contribution of many versions of a template with
/// long warnings does not copy and hash that text again for each version. What is reported is unchanged.
/// </summary>
public sealed class TemplateGateParserWarningTests
{
    private const string Unaddressable =
        "The template has a constraint outside any attribute, which is not applied. (unaddressable-children)";

    private const string LongTemplateId = "ignixa_long_warning.en.v1";
    private const string ShortTemplateId = "ignixa_short_warning.en.v1";

    // N and 2N versions: 2N is the most a contribution may hold (MaxContributionVersions), and with one warning per
    // version every finding is reported within the command's default finding limits.
    private const int Versions = 250;

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    // The longest warning a dropped constraint yields: the parser excerpts its RM type and node id to 128 characters each.
    private static readonly string LongChild =
        $"children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>DV_TEXT_{new string('Q', 200)}</rm_type_name>"
        + $"<occurrences>{OptText.Interval(1, 1)}</occurrences><node_id>at0001{new string('R', 200)}</node_id>";

    // Measured as the bytes one more version allocates (the difference between N and 2N versions), for a template whose
    // one warning is long against one whose warning is short but at the same position, so the findings reported are the
    // same. The validator itself renders the longer warning for each version; the gate must add no copy of its own.
    [Fact]
    public async Task GivenTemplateWithLongParserWarning_WhenCheckingAContributionOfManyVersions_ThenTheGateDoesNotCopyTheWarningTextPerVersion()
    {
        var app = new ApplicationHarness();
        string longXml = OptText.TestTemplate(LongTemplateId, $"\n<{LongChild}</children>");
        string shortXml = OptText.TestTemplate(ShortTemplateId, $"\n<{OptText.WarningChild(1)}</children>");
        await ProvisionAsync(app, longXml);
        await ProvisionAsync(app, shortXml);
        OperationalTemplate longTemplate = await ParseAsync(app, LongTemplateId);
        OperationalTemplate shortTemplate = await ParseAsync(app, ShortTemplateId);
        long extraWarningBytes = 2L * (WarningText(longTemplate) - WarningText(shortTemplate));

        long gateLong = await GatePerVersionAsync(app, LongTemplateId);
        long gateShort = await GatePerVersionAsync(app, ShortTemplateId);
        long validatorLong = ValidatorPerVersion(app, longTemplate, LongTemplateId);
        long validatorShort = ValidatorPerVersion(app, shortTemplate, ShortTemplateId);
        long gateOwn = (gateLong - gateShort) - (validatorLong - validatorShort);

        gateOwn.ShouldBeLessThan(
            extraWarningBytes / 2,
            $"per version: gate {gateLong} (long) / {gateShort} (short) bytes, validator {validatorLong} / {validatorShort} bytes; "
            + $"the long warning is {extraWarningBytes} bytes longer; the gate's own per-version cost of it is {gateOwn} bytes");
    }

    // The full list a contribution reports: each version's warnings, at their own positions, labelled with the version,
    // for versions alternating between two templates whose warnings differ, with a conforming version between them.
    [Fact]
    public async Task GivenContributionOfVersionsOfTwoTemplatesWithParserWarnings_WhenCommitting_ThenEachVersionReportsItsOwnTemplatesWarnings()
    {
        const string firstId = "ignixa_first_warnings.en.v1";
        const string secondId = "ignixa_second_warnings.en.v1";
        var app = new ApplicationHarness();
        string[] firstChildren = [OptText.WarningChild(1), OptText.WarningChild(2)];
        string[] secondChildren = [LongChild, OptText.WarningChild(11), OptText.WarningChild(12)];
        string firstXml = OptText.TestTemplate(firstId, string.Concat(firstChildren.Select(child => $"\n<{child}</children>")));
        string secondXml = OptText.TestTemplate(secondId, string.Concat(secondChildren.Select(child => $"\n<{child}</children>")));
        await ProvisionAsync(app, firstXml);
        await ProvisionAsync(app, secondXml);
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        string[] templates = [firstId, secondId, OpenEhrTestRm.TemplateId, firstId, secondId];

        OpenEhrResult<ContributionView> result = await app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [.. templates.Select(Version)], AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([
            .. Warnings(0, firstXml, firstChildren),
            .. Warnings(1, secondXml, secondChildren),
            .. Warnings(3, firstXml, firstChildren),
            .. Warnings(4, secondXml, secondChildren),
        ]);
    }

    private static IEnumerable<string> Warnings(int version, string xml, string[] children) => children.Select(child =>
    {
        (int line, int position) = OptText.PositionOf(xml, child);
        return string.Create(CultureInfo.InvariantCulture, $"versions[{version}]: /: OPT line {line}, position {position}: {Unaddressable}");
    });

    // The bytes one more version costs the gate: the check of 2N versions less that of N, each on its own plans.
    private static async Task<long> GatePerVersionAsync(ApplicationHarness app, string templateId)
    {
        var gate = new TemplateGate(app.Templates, app.CodeMemberships, app.Options);
        await GateBytesAsync(gate, templateId, 1);
        long single = await GateBytesAsync(gate, templateId, Versions);
        long twice = await GateBytesAsync(gate, templateId, 2 * Versions);
        return (twice - single) / Versions;
    }

    private static async Task<long> GateBytesAsync(TemplateGate gate, string templateId, int versions)
    {
        VersionPlan[] plans = [.. Enumerable.Range(0, versions).Select(_ => VersionPlan.NewComposition(Named(templateId), AuditInput.Empty).Value)];
        long before = GC.GetAllocatedBytesForCurrentThread();
        Task<TemplateCheck> checking = gate.CheckAsync(Tenant, ApplicationHarness.SystemIdA, plans, Label, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // The in-memory catalog answers at once, so the whole check ran on this thread before the call returned.
        checking.IsCompletedSuccessfully.ShouldBeTrue();
        TemplateCheck check = await checking;
        check.Findings.Count.ShouldBe(versions);
        check.Findings.ShouldAllBe(finding => finding.EndsWith(Unaddressable, StringComparison.Ordinal));
        return allocated;
    }

    // The bytes one more version costs the validator alone, under the gate's per-COMPOSITION options and command budget.
    private static long ValidatorPerVersion(ApplicationHarness app, OperationalTemplate template, string templateId)
    {
        var validation = new TemplateValidationOptions
        {
            MaxWorkUnits = app.Options.TemplateValidationMaxWorkUnitsPerComposition,
            ValueSetMembershipPolicy = ValueSetMembershipPolicy.RequireProvider,
        };
        ValidatorBytes(app, template, templateId, validation, 1);
        long single = ValidatorBytes(app, template, templateId, validation, Versions);
        long twice = ValidatorBytes(app, template, templateId, validation, 2 * Versions);
        return (twice - single) / Versions;
    }

    private static long ValidatorBytes(
        ApplicationHarness app, OperationalTemplate template, string templateId, TemplateValidationOptions validation, int versions)
    {
        Composition[] compositions = [.. Enumerable.Range(0, versions).Select(_ => Named(templateId))];
        var budget = new TemplateValidationWorkBudget(app.Options.TemplateValidationMaxWorkUnitsPerCommand);
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (Composition composition in compositions)
        {
            TemplateValidator.Validate(budget, composition, template, validation, CancellationToken.None).Count.ShouldBe(1);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static long WarningText(OperationalTemplate template) => template.Issues.Sum(issue => (long)issue.Message.Length);

    private static async Task<OperationalTemplate> ParseAsync(ApplicationHarness app, string templateId) =>
        (await app.Templates.GetWithRevisionAsync(Tenant, templateId, CancellationToken.None)).ShouldNotBeNull().Template;

    private static async Task ProvisionAsync(ApplicationHarness app, string xml) =>
        (await app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();

    private static string Label(int index) => string.Create(CultureInfo.InvariantCulture, $"versions[{index}]");

    private static Composition Named(string templateId)
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = templateId };
        return composition;
    }

    private static ContributionVersionInput Version(string templateId) => new(Named(templateId), null, ApplicationHarness.ChangeType("249"));
}
