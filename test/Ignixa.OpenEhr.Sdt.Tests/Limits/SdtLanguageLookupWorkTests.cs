// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Tests.Context;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// What looking the composition's language up costs when values and names are read: request text bounded only by
/// <see cref="SdtFormatOptions.MaxValueBytes"/>, hashed once per lookup of a listed value's label or a node's name, so
/// each lookup is charged one unit per whole KiB of it, and a lookup that nothing needs is not made.
/// </summary>
public class SdtLanguageLookupWorkTests
{
    private const int Length = 64 * 1024;
    private const string Short = "xy";

    private static readonly string Long = new('x', Length);

    /// <summary>A persistent composition whose observation's first event repeats; its category is given explicitly, as no label is in a long language.</summary>
    private static readonly WebTemplate Events = ContextTemplates.Events("431");

    [Fact]
    public void GivenALongLanguage_WhenACodedValuesDisplayIsDerived_ThenLookingTheLanguageUpIsChargedByItsLength()
    {
        long Work(string language) => Read("coded", """{ "|code": "at0101" }""", language: language).Ledger.Work;

        // Neither language has a label, so both are refused after the same lookups; only the hash of the language differs.
        Read("coded", """{ "|code": "at0101" }""", language: Long).Refused().Code.ShouldBe("unresolved-term");
        (Work(Long) - Work(Short)).ShouldBe(Length / 1024);
    }

    [Fact]
    public void GivenALongLanguage_WhenOnlyACodedValuesTerminologyIsDerived_ThenNoLabelIsLookedUp()
    {
        long Work(string language) => Read("coded", """{ "|code": "at0101", "|value": "Erste" }""", language: language).Ledger.Work;

        Read("coded", """{ "|code": "at0101", "|value": "Erste" }""", language: Long).Value.ShouldNotBeNull();
        Work(Long).ShouldBe(Work(Short));
    }

    [Fact]
    public void GivenALongLanguage_WhenAnOrdinalsDisplayIsDerived_ThenLookingTheLanguageUpIsChargedByItsLength()
    {
        long Work(string language) => Read("ordinal", """{ "|code": "at0101" }""", language: language).Ledger.Work;

        Read("ordinal", """{ "|code": "at0101" }""", language: Long).Refused().Code.ShouldBe("unresolved-term");
        (Work(Long) - Work(Short)).ShouldBe(Length / 1024);
    }

    [Fact]
    public void GivenACompositionLanguageAtTheIdentifierLimitAndManyElements_WhenEachIsNamed_ThenLookingItUpCostsWhatAShortOnesDoesAndOneMoreCharacterIsRefused()
    {
        // Each event and element occurrence takes its name from its node's localized names in the composition's language,
        // charged one unit per whole KiB of it: ctx/language is an identifier of at most 256 characters, which has none.
        string atLimit = new('x', 256);
        long extra = (Work(16, atLimit) - Work(8, atLimit)) - (Work(16, Short) - Work(8, Short));

        extra.ShouldBe(0);
        Should.Throw<SdtRefusalException>(() => Work(8, new string('x', 257))).Issue.Code.ShouldBe("value-limit");
    }

    [Fact]
    public void GivenALongCompositionLanguage_WhenANodesNameIsLookedUp_ThenTheLanguageIsChargedByItsLengthBeforeTheNamesAreHashed()
    {
        // The node's names are keyed by the template's languages; neither language is one, so each lookup falls back to
        // the default language (en, under 1 KiB, free) and only the composition language's charge differs.
        WebTemplateNode node = Events.Tree.Children.First(child => child.LocalizedNames.Count > 0);

        long Work(string language)
        {
            var ledger = new SdtLedger(new SdtFormatOptions());
            SdtLocatableIdentity.NodeName(Events, node, language, ledger).ShouldNotBeNull();
            return ledger.Work;
        }

        (Work(Long) - Work(Short)).ShouldBe(Length / 1024);
    }

    [Fact]
    public void GivenALongCompositionLanguage_WhenATermIsLookedUp_ThenTheLanguageIsChargedByItsLengthBeforeTheTermsAreHashed()
    {
        // The composition's name is the term of its root code. Neither language has terms, so each lookup falls back to the
        // default language (en, under 1 KiB, free), which has it; only the composition language's charge differs.
        long Work(string language)
        {
            var ledger = new SdtLedger(new SdtFormatOptions());
            SdtLocatableIdentity.RootName(Events.Source!, language, Events.DefaultLanguage, ledger)!.Value.ShouldBe("Inline");
            return ledger.Work;
        }

        (Work(Long) - Work(Short)).ShouldBe(Length / 1024);
    }

    [Fact]
    public void GivenALongDefaultLanguage_WhenATermIsNotInTheCompositionLanguage_ThenTheDefaultLanguageIsChargedByItsLengthBeforeTheTermsAreHashed()
    {
        // The template's default language is OPT text of any length. The composition language (short, free) has no terms,
        // so the default language is looked up next; neither default has the term, and only its charge differs.
        long Work(string defaultLanguage)
        {
            var ledger = new SdtLedger(new SdtFormatOptions());
            SdtLocatableIdentity.RootName(Events.Source!, Short, defaultLanguage, ledger).ShouldBeNull();
            return ledger.Work;
        }

        (Work(Long) - Work("zz")).ShouldBe(Length / 1024);
    }

    /// <summary>The work of reading a composition of <paramref name="elements"/> events, each with its text element, in <paramref name="language"/>.</summary>
    private static long Work(int elements, string language)
    {
        var options = new SdtFormatOptions { Clock = new CountingClock(ContextHarness.Now) };
        using JsonDocument document = JsonDocument.Parse(Elements(elements, language));
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, Events, options);
        staged.Issue.ShouldBeNull();
        SdtMaterializer.Materialize(staged.Document!, SdtContextResolver.Resolve(staged.Document!, staged.Ledger), staged.Ledger);
        return staged.Ledger.Work;
    }

    private static string Elements(int count, string language)
    {
        var flat = new StringBuilder($$"""
            { "ctx/language": "{{language}}", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{SdtContextCompositionTests.Time}}",
              "sdt_inline.v1/category|code": "431", "sdt_inline.v1/category|terminology": "openehr", "sdt_inline.v1/category|value": "persistent"
            """);
        for (int index = 0; index < count; index++)
        {
            flat.Append(CultureInfo.InvariantCulture, $$""", "sdt_inline.v1/obs/first:{{index}}/value": "a" """);
        }

        return flat.Append('}').ToString();
    }
}
