// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class AqlJsonObjectTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData(" \r\n{\t\"b\" : [ 1 , { } ] , \"a\":null }\n")]
    [InlineData("{\"n\":[1.50e+02,-0,1E400,0.10,123456789012345678901234567890.123456789012345678901234567890]}")]
    [InlineData("{\"s\":\"\\u0061\\/\\u00E9\\ud83d\\ude00 \u00e9 \ud83d\ude00\",\"\\u0061\":1}")]
    [InlineData("{\"a\":1,\"a\":{\"b\":true,\"b\":false},\"a\":1}")]
    [InlineData("{\"s\":\"\\ud800\"}")]
    public void GivenALegalObject_WhenCreatedAndWritten_ThenItsTextIsUnchanged(string json)
    {
        AqlJsonObject value = Create(json);

        value.Utf8Length.ShouldBe(Encoding.UTF8.GetByteCount(json));
        Written(value).ShouldBe(json);
        Written(value).ShouldBe(json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("\"zq-secret\"")]
    [InlineData("[{\"a\":1}]")]
    [InlineData("{")]
    [InlineData("{\"a\":\"zq-secret\"")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{\"a\":01}")]
    [InlineData("{\"a\":zq-secret}")]
    [InlineData("{'a':1}")]
    [InlineData("{\"a\":\"\\q\"}")]
    [InlineData("{\"a\":\"line\nbreak\"}")]
    [InlineData("{}{}")]
    [InlineData("{} zq-secret")]
    [InlineData("{}\0")]
    [InlineData("{/* c */}")]
    [InlineData("{} // c")]
    [InlineData("\ufeff{}")]
    public void GivenTextThatIsNotOneObject_WhenCreated_ThenItIsInvalidDataWithoutTheText(string json) =>
        ShouldBeInvalid(Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xC3 })]
    [InlineData(new byte[] { 0xC0, 0xAF })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    [InlineData(new byte[] { 0xF4, 0x90, 0x80, 0x80 })]
    public void GivenAStringThatIsNotUtf8_WhenCreated_ThenItIsInvalidData(byte[] invalid) =>
        ShouldBeInvalid([.. "{\"a\":\""u8, .. invalid, .. "\"}"u8]);

    [Fact]
    public void GivenNestingAtTheLimit_WhenCreated_ThenItIsAcceptedAndOneLevelMoreIsInvalid()
    {
        string deepest = Nested(AqlJsonObject.MaxDepth);

        AqlJsonObject.MaxDepth.ShouldBe(256);
        Written(Create(deepest)).ShouldBe(deepest);
        ShouldBeInvalid(Encoding.UTF8.GetBytes(Nested(AqlJsonObject.MaxDepth + 1)));
    }

    [Fact]
    public void GivenTheCallersBuffer_WhenItChangesAfterCreation_ThenTheObjectDoesNot()
    {
        byte[] buffer = "{\"a\":1}"u8.ToArray();
        AqlJsonObject value = AqlJsonObject.Create(buffer);

        Array.Clear(buffer);

        Written(value).ShouldBe("{\"a\":1}");
    }

    // Two chars per token: a document would keep 12 bytes for each, so the bound allows the copy and nothing per token.
    [Fact]
    public void GivenDenseJson_WhenCreated_ThenOnlyItsTextIsAllocated()
    {
        byte[] dense = Encoding.UTF8.GetBytes("{\"a\":[" + string.Concat(Enumerable.Repeat("0,", 500_000)) + "0]}");
        AqlJsonObject.Create(dense);

        long before = GC.GetAllocatedBytesForCurrentThread();
        AqlJsonObject value = AqlJsonObject.Create(dense);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        value.Utf8Length.ShouldBe(dense.Length);
        allocated.ShouldBeInRange(dense.Length, dense.Length + 4096);
    }

    private static string Nested(int depth) =>
        string.Concat(Enumerable.Repeat("{\"a\":", depth - 1)) + "{}" + new string('}', depth - 1);

    private static AqlJsonObject Create(string json) => AqlJsonObject.Create(Encoding.UTF8.GetBytes(json));

    private static void ShouldBeInvalid(byte[] utf8)
    {
        InvalidDataException error = Should.Throw<InvalidDataException>(() => AqlJsonObject.Create(utf8));

        error.Message.ShouldBe("The value is not one JSON object in UTF-8 with at most 256 levels.");
        error.InnerException.ShouldBeNull();
    }

    private static string Written(AqlJsonObject value)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
