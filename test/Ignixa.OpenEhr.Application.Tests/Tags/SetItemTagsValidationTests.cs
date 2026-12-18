// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Tags;

/// <summary>
/// The checks <see cref="SetItemTagsHandler"/> makes on the body before it looks at the EHR or the target: each failure is
/// a fixed sentence prefixed with the index of the tag, and none quotes a submitted value.
/// </summary>
public sealed class SetItemTagsValidationTests : ItemTagTestBase
{
    private const VersionedObjectKind Composition = VersionedObjectKind.Composition;
    private const string Secret = "SECRET-TEXT";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GivenAMissingOrEmptyKey_WhenSet_ThenInvalid(string? key)
    {
        await AssertInvalidAsync([In(key)], "tags[0]: The key is required and must not be empty.");
    }

    [Theory]
    [InlineData(" " + Secret)]
    [InlineData(Secret + " ")]
    [InlineData("\u00A0" + Secret)]
    [InlineData(Secret + "\u2003")]
    public async Task GivenAKeyWithLeadingOrTrailingWhitespace_WhenSet_ThenInvalid(string key)
    {
        await AssertInvalidAsync([In(key)], "tags[0]: The key must not have leading or trailing whitespace.");
    }

    [Theory]
    [InlineData("a\tb" + Secret)]
    [InlineData("a\u0000" + Secret)]
    [InlineData(Secret + "\u007F" + "b")]
    public async Task GivenAKeyWithAControlCharacter_WhenSet_ThenInvalid(string key)
    {
        await AssertInvalidAsync([In(key)], "tags[0]: The key must not contain control characters.");
    }

    [Fact]
    public async Task GivenAKeyOfTheLongestLengthOrOneMore_WhenSet_ThenOnlyTheLongerIsInvalid()
    {
        Fixture f = await CreateFixtureAsync();

        (await SetAsync(f.EhrId, Composition, f.Composition, In(new string('k', 256)))).Value.Count.ShouldBe(1);
        await AssertInvalidAsync([In(new string('k', 257))], "tags[0]: The key must be at most 256 characters.");
    }

    [Fact]
    public async Task GivenAnEmptyValue_WhenSet_ThenInvalid()
    {
        await AssertInvalidAsync([In("k", string.Empty)], "tags[0]: The value, when given, must not be empty.");
    }

    [Theory]
    [InlineData("line\nbreak" + Secret)]
    [InlineData(Secret + "\r")]
    [InlineData(Secret + "\u0085")]
    public async Task GivenAValueWithAControlCharacter_WhenSet_ThenInvalid(string value)
    {
        await AssertInvalidAsync([In("k", value)], "tags[0]: The value must not contain control characters.");
    }

    [Fact]
    public async Task GivenAValueOfTheLongestLengthOrOneMore_WhenSet_ThenOnlyTheLongerIsInvalid()
    {
        Fixture f = await CreateFixtureAsync();

        (await SetAsync(f.EhrId, Composition, f.Composition, In("k", new string('v', 4096)))).Value.Count.ShouldBe(1);
        await AssertInvalidAsync([In("k", new string('v', 4097))], "tags[0]: The value must be at most 4096 characters.");
    }

    [Fact]
    public async Task GivenAValueOfSpacesOrWithInnerAndOuterSpaces_WhenSet_ThenItIsValidAndKept()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(f.EhrId, Composition, f.Composition, In("a", " "), In("b", " x y "));

        set.Value.Select(v => v.Value).ShouldBe([" ", " x y "]);
    }

    [Theory]
    [InlineData("/a\tb" + Secret)]
    [InlineData(Secret + "\n")]
    public async Task GivenATargetPathWithAControlCharacter_WhenSet_ThenInvalid(string path)
    {
        await AssertInvalidAsync([In("k", null, path)], "tags[0]: The target_path must not contain control characters.");
    }

    [Fact]
    public async Task GivenATargetPathOfMoreThanTheLongestLength_WhenSet_ThenInvalid()
    {
        await AssertInvalidAsync([In("k", null, "/" + new string('a', 2048))], "tags[0]: The target_path must be at most 2048 characters.");
    }

    [Theory]
    [InlineData(Secret)]
    [InlineData("/" + Secret + "[")]
    [InlineData("/content[at0001")]
    [InlineData("//content")]
    public async Task GivenATargetPathThatIsNotAnArchetypePath_WhenSet_ThenInvalid(string path)
    {
        await AssertInvalidAsync([In("k", null, path)], "tags[0]: The target_path is not a valid archetype path.");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006]")]
    [InlineData("/content[at0001, 'Blood pressure']/data[at0001]")]
    [InlineData("/context/other_context[at0001]/items[at0002]/value")]
    [InlineData("/content[openEHR-EHR-SECTION.adhoc.v1,'Findings']")]
    public async Task GivenAnArchetypePathAsTargetPath_WhenSet_ThenItIsStoredAsGiven(string path)
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(f.EhrId, Composition, f.Composition, In("k", null, path));

        set.Value.ShouldBe([f.CompositionView("k", null, path)]);
    }

    [Fact]
    public async Task GivenTwoTagsWithTheSameKeyAndTargetPath_WhenSet_ThenInvalidNamingTheLaterOne()
    {
        await AssertInvalidAsync(
            [In("a"), In("k", "1", "/x"), In("k", "2", "/x")],
            "tags[2]: Another tag has the same key and target_path.");
    }

    [Fact]
    public async Task GivenTagsThatDifferInKeyCaseOrTargetPath_WhenSet_ThenTheyAreNotDuplicates()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(
            f.EhrId, Composition, f.Composition, In("k"), In("K"), In("k", null, "/x"), In("k", null, "/X"));

        set.Value.Count.ShouldBe(4);
    }

    [Fact]
    public async Task GivenSeveralInvalidTags_WhenSet_ThenEveryErrorIsListedInOrder()
    {
        await AssertInvalidAsync(
            [In(null), In("ok"), In(" bad ", string.Empty, "/a\tb"), In("ok")],
            "tags[0]: The key is required and must not be empty.",
            "tags[2]: The key must not have leading or trailing whitespace.",
            "tags[2]: The value, when given, must not be empty.",
            "tags[2]: The target_path must not contain control characters.",
            "tags[3]: Another tag has the same key and target_path.");
    }

    [Fact]
    public async Task GivenAMissingTag_WhenSet_ThenInvalid()
    {
        await AssertInvalidAsync([In("a"), null!], "tags[1]: The tag is missing.");
    }

    [Fact]
    public async Task GivenTheMaximumNumberOfTagsOrOneMore_WhenSet_ThenOnlyTheLargerListIsInvalid()
    {
        Fixture f = await CreateFixtureAsync();
        ItemTagInput[] atTheLimit = [.. Enumerable.Range(0, 100).Select(i => In($"key-{i:D3}"))];

        (await SetAsync(f.EhrId, Composition, f.Composition, atTheLimit)).Value.Count.ShouldBe(100);
        await AssertInvalidAsync([.. atTheLimit, In("one-too-many")], "tags: A target has at most 100 tags.");
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.Count.ShouldBe(100);
    }

    [Fact]
    public async Task GivenAnInvalidBody_WhenSet_ThenTheExistingTagsAreUnchanged()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("kept"));

        (await SetAsync(f.EhrId, Composition, f.Composition, In("new"), In(" bad"))).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("kept")]);
    }

    [Fact]
    public async Task GivenTextWithPunctuationAndNonAsciiCharacters_WhenSetAndGot_ThenItIsReturnedUnchanged()
    {
        Fixture f = await CreateFixtureAsync();
        ItemTagInput[] tags =
        [
            In("a;b,c\"d=e", "x;y,\"z\"=1"),
            In("naïve ключ 標籤", "\U0001F680 ünïcödé", "/content[at0001, 'naïve']"),
        ];

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(f.EhrId, Composition, f.Composition, tags);

        set.Value.Select(v => (v.Key, v.Value, v.TargetPath)).ToHashSet()
            .SetEquals(tags.Select(t => (t.Key!, t.Value, t.TargetPath))).ShouldBeTrue();
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe(set.Value);
    }

    private async Task AssertInvalidAsync(ItemTagInput[] tags, params string[] errors)
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await SetAsync(f.EhrId, Composition, f.Composition, tags);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.ShouldBe(errors);
        invalid.Errors.ShouldAllBe(error => !error.Contains(Secret, StringComparison.Ordinal));
    }
}
