// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The reading of one whole-object cell: its text column as a <see cref="TextReader"/>, then its type code.</summary>
public sealed class AqlJsonObjectBufferTests
{
    private const int Overhead = 64;
    private const int Present = 5;

    private static readonly int DefaultCap = new SqlServerAqlOptions().MaxResultBytes;

    [Fact]
    public async Task GivenAHundredObjectsOf30Kilobytes_WhenReadAtTheDefaultCap_ThenEachIsReturnedAndChargedForItsText()
    {
        string json = ObjectOf(30 * 1024);
        var budget = new AqlResultBudget(DefaultCap);

        for (int i = 0; i < 100; i++)
        {
            Text(await ReadAsync(json, Present, budget)).ShouldBe(json);
        }

        budget.Remaining.ShouldBe(DefaultCap - (100L * ((30 * 1024) + Overhead)));
    }

    [Fact]
    public async Task GivenOneObjectOf4Mebibytes_WhenReadAtTheDefaultCap_ThenItIsReturned()
    {
        string json = ObjectOf(4 * 1024 * 1024);

        Text(await ReadAsync(json, Present, new AqlResultBudget(DefaultCap))).ShouldBe(json);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(100_000)]
    public async Task GivenAnObjectThatJustFits_WhenTheCapIsOneByteLower_ThenItIsAResultLimitRefusal(int size)
    {
        string json = ObjectOf(size);
        var exact = new AqlResultBudget(size + Overhead);

        Text(await ReadAsync(json, Present, exact)).ShouldBe(json);
        exact.Remaining.ShouldBe(0);
        await ShouldBeAboveTheLimitAsync(json, size + Overhead - 1);
    }

    [Fact]
    public async Task GivenACapBelowTheOverhead_WhenAnObjectIsRead_ThenItIsAResultLimitRefusal() =>
        await ShouldBeAboveTheLimitAsync("{}", Overhead - 1);

    // The same text again costs the same again, and other values share the budget.
    [Fact]
    public async Task GivenTheSameObjectTwiceAndAnotherValue_WhenRead_ThenEveryOccurrenceIsCharged()
    {
        var budget = new AqlResultBudget((2 * (7 + Overhead)) + 9);

        await ReadAsync("{\"a\":1}", Present, budget);
        budget.Charge(10);

        AqlNotSupportedException error = await Should.ThrowAsync<AqlNotSupportedException>(() => ReadAsync("{\"a\":1}", Present, budget));
        error.IsResultLimit.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenMultiByteText_WhenRead_ThenItsUtf8SizeIsCharged()
    {
        const string Json = "{\"a\":\"\u00e9\u20ac\ud83d\ude00\"}";
        var budget = new AqlResultBudget(1000);

        await ReadAsync(Json, Present, budget);

        budget.Remaining.ShouldBe(1000 - Overhead - 17);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4096)]
    public async Task GivenSurrogatePairsSplitBetweenReads_WhenRead_ThenTheTextIsIntact(int charsPerRead)
    {
        string json = "{\"a\":\"" + string.Concat(Enumerable.Repeat("\ud83d\ude00", 5000)) + "x"
            + string.Concat(Enumerable.Repeat("\ud83d\ude00\u00e9", 5000)) + "\"}";
        using var source = new SlowReader(json, charsPerRead);

        Text(await ReadAsync(source, Present, new AqlResultBudget(DefaultCap))).ShouldBe(json);
    }

    [Fact]
    public async Task GivenEndlessText_WhenRead_ThenReadingStopsWithinAChunkOfTheCap()
    {
        using var source = new EndlessReader();

        AqlNotSupportedException error = await Should.ThrowAsync<AqlNotSupportedException>(
            () => ReadAsync(source, Present, new AqlResultBudget(100_000)));

        error.IsResultLimit.ShouldBeTrue();
        source.CharsRead.ShouldBeLessThanOrEqualTo(100_000 - Overhead + 4096);
    }

    // The unit is a number because an attribute argument cannot carry an unpaired surrogate.
    [Theory]
    [InlineData("{\"a\":\"", 0xD83D, "\"}")]
    [InlineData("{\"a\":\"", 0xDE00, "\"}")]
    [InlineData("{\"a\":1}", 0xD83D, "")]
    public async Task GivenAnUnpairedSurrogate_WhenRead_ThenItIsInvalidDataWithoutTheCharacter(string before, int unit, string after)
    {
        string json = before + (char)unit + after;

        InvalidDataException error = await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(json, Present, new AqlResultBudget(1000)));

        error.Message.ShouldBe("The stored JSON text of an object has an unpaired surrogate.");
        error.InnerException.ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("{\"a\":\"zq-secret\"")]
    [InlineData("{} zq-secret")]
    public async Task GivenTextThatIsNotOneObject_WhenRead_ThenItIsInvalidDataWithoutTheText(string json)
    {
        InvalidDataException error = await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(json, Present, new AqlResultBudget(1000)));

        error.ToString().ShouldNotContain("zq-secret");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    public async Task GivenAnAbsentObject_WhenRead_ThenItIsNullAndNothingIsCharged(string? json)
    {
        var budget = new AqlResultBudget(1000);

        (await ReadAsync(json, 0, budget)).ShouldBeNull();
        budget.Remaining.ShouldBe(1000);
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData(null, 4)]
    [InlineData("[1]", 4)]
    [InlineData("{}", 1)]
    [InlineData("{}", -1)]
    [InlineData("{}", 6)]
    public async Task GivenATypeCodeThatDoesNotFitTheText_WhenRead_ThenItIsInvalidDataAndNeverAMissingValue(string? json, int type) =>
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(json, type, new AqlResultBudget(1000)));

    [Fact]
    public async Task GivenCancellationWhileReading_WhenRead_ThenItIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        using var source = new EndlessReader { OnRead = cancellation.Cancel };

        await Should.ThrowAsync<OperationCanceledException>(
            () => AqlJsonObjectBuffer.ReadAsync(source, new AqlResultBudget(DefaultCap), cancellation.Token));
    }

    private static string ObjectOf(int size) => "{\"a\":\"" + new string('v', size - 8) + "\"}";

    private static async Task ShouldBeAboveTheLimitAsync(string json, int cap)
    {
        var budget = new AqlResultBudget(cap);

        AqlNotSupportedException error = await Should.ThrowAsync<AqlNotSupportedException>(() => ReadAsync(json, Present, budget));

        error.IsResultLimit.ShouldBeTrue();
        budget.Remaining.ShouldBe(cap);
    }

    private static async Task<AqlJsonObject?> ReadAsync(string? json, int type, AqlResultBudget budget)
    {
        using StringReader? source = json is null ? null : new StringReader(json);

        return await ReadAsync(source, type, budget);
    }

    private static async Task<AqlJsonObject?> ReadAsync(TextReader? source, int type, AqlResultBudget budget)
    {
        using AqlJsonObjectBuffer? text = source is null ? null : await AqlJsonObjectBuffer.ReadAsync(source, budget, CancellationToken.None);

        return AqlResultMaterializer.ToCanonicalObject(text, type, budget);
    }

    private static string Text(AqlJsonObject? value)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            value.ShouldNotBeNull().WriteTo(writer);
        }

        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    private sealed class SlowReader(string text, int charsPerRead) : TextReader
    {
        private int _position;

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            int read = Math.Min(Math.Min(charsPerRead, buffer.Length), text.Length - _position);
            text.AsSpan(_position, read).CopyTo(buffer.Span);
            _position += read;

            return ValueTask.FromResult(read);
        }
    }

    private sealed class EndlessReader : TextReader
    {
        public Action? OnRead { get; init; }

        public long CharsRead { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            buffer.Span.Fill(' ');
            CharsRead += buffer.Length;
            OnRead?.Invoke();

            return ValueTask.FromResult(buffer.Length);
        }
    }
}
