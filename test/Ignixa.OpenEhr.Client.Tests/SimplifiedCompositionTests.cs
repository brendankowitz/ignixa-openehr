// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class SimplifiedCompositionTests
{
    private const string Flat = """{"vitals/language|code":"en","vitals/territory|code":"GB"}""";

    private const string Refusal = "The JSON is not one well-formed JSON object in valid UTF-8, nested at most 128 levels deep.";

    [Theory]
    [InlineData(OpenEhrSimplifiedFormat.Flat)]
    [InlineData(OpenEhrSimplifiedFormat.Structured)]
    public void GivenAJsonObject_WhenMadeFromJson_ThenKeepsTheFormatAndTheTextExactly(OpenEhrSimplifiedFormat format)
    {
        const string json = "{ \"a\" : 1,\n \"b\":\"\\u00e9\" }";

        OpenEhrSimplifiedComposition composition = OpenEhrSimplifiedComposition.FromJson(format, json);

        composition.Format.ShouldBe(format);
        composition.ToJsonString().ShouldBe(json);
    }

    [Fact]
    public void GivenUtf8Bytes_WhenMadeFromThemAndTheCallerChangesThem_ThenTheSnapshotDoesNotChange()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Flat);

        OpenEhrSimplifiedComposition composition = OpenEhrSimplifiedComposition.FromUtf8Json(OpenEhrSimplifiedFormat.Flat, bytes);
        bytes[2] = (byte)'X';

        composition.ToJsonString().ShouldBe(Flat);
    }

    [Fact]
    public void GivenASnapshot_WhenReadAsElements_ThenEachStaysReadableAfterItsDocumentIsGoneAndOtherReads()
    {
        OpenEhrSimplifiedComposition composition = OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, Flat);

        // The parsing document is disposed inside the call; an element still tied to it would throw ObjectDisposedException.
        JsonElement first = composition.ToJsonElement();
        for (int i = 0; i < 50; i++)
        {
            OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, "{\"other\":" + i + "}").ToJsonElement();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        JsonElement second = composition.ToJsonElement();

        first.GetProperty("vitals/language|code").GetString().ShouldBe("en");
        first.GetRawText().ShouldBe(Flat);
        second.GetRawText().ShouldBe(Flat);
        JsonElement.DeepEquals(first, second).ShouldBeTrue();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("{} {}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{/*c*/}")]
    [InlineData("{\"a\":\"\\ud800\"}")]
    [InlineData("{\"\\udc00\":1}")]
    public void GivenTextThatIsNotOneValidJsonObject_WhenMadeFromJson_ThenRefusesWithFixedText(string json)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json));

        exception.ParamName.ShouldBe("json");
        exception.Message.ShouldStartWith(Refusal);
    }

    [Fact]
    public void GivenAStringWithAnUnpairedSurrogate_WhenMadeFromJson_ThenRefusesWithoutQuotingIt()
    {
        string json = "{\"secret\":\"" + new string((char)0xD800, 1) + "\"}";

        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json));

        exception.ParamName.ShouldBe("json");
        exception.Message.ShouldStartWith(Refusal);
        exception.Message.ShouldNotContain("secret");
    }

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}' })]
    [InlineData(new byte[] { (byte)'{', (byte)'"', 0xC3, (byte)'"', (byte)':', (byte)'1', (byte)'}' })]
    [InlineData(new byte[] { (byte)'{', (byte)'"', (byte)'a', (byte)'"', (byte)':', (byte)'"', 0xFF, (byte)'"', (byte)'}' })]
    public void GivenBytesThatAreNotStrictUtf8Json_WhenMadeFromThem_ThenRefuses(byte[] bytes)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrSimplifiedComposition.FromUtf8Json(OpenEhrSimplifiedFormat.Structured, bytes));

        exception.ParamName.ShouldBe("utf8Json");
        exception.Message.ShouldStartWith(Refusal);
    }

    [Fact]
    public void GivenNestingOf128Levels_WhenMadeFromJson_ThenAccepted()
    {
        string json = Nested(128);

        OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, json).ToJsonString().ShouldBe(json);
    }

    [Fact]
    public void GivenNestingOf129Levels_WhenMadeFromJson_ThenRefuses()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, Nested(129)));

        exception.ParamName.ShouldBe("json");
    }

    [Fact]
    public void GivenDuplicateProperties_WhenMadeFromJson_ThenKeptForTheServerToJudge()
    {
        const string json = """{"a":1,"a":2}""";

        OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json).ToJsonString().ShouldBe(json);
    }

    [Fact]
    public void GivenAnUndefinedFormat_WhenMadeFromJson_ThenThrowsForFormat()
    {
        ArgumentOutOfRangeException exception = Should.Throw<ArgumentOutOfRangeException>(
            () => OpenEhrSimplifiedComposition.FromJson((OpenEhrSimplifiedFormat)7, Flat));

        exception.ParamName.ShouldBe("format");
    }

    [Fact]
    public void GivenNull_WhenMadeFromJson_ThenThrowsArgumentNull()
    {
        Should.Throw<ArgumentNullException>(() => OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, null!)).ParamName.ShouldBe("json");
    }

    // One object, then depth - 1 nested arrays inside it.
    private static string Nested(int depth) => "{\"a\":" + new string('[', depth - 1) + new string(']', depth - 1) + "}";
}
