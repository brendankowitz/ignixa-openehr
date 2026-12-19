// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Built-in string, numeric and temporal functions compile to fixed SQL over bound parameters; a call the executor
/// cannot type or bound is refused at compile time with a named reason.
/// </summary>
public sealed class AqlSqlCompilerFunctionTests
{
    private const string FromC = " FROM COMPOSITION c";

    [Theory]
    [InlineData("SELECT LENGTH(c/name/value)" + FromC)]
    [InlineData("SELECT ABS(-1)" + FromC)]
    [InlineData("SELECT CURRENT_DATE()" + FromC)]
    [InlineData("SELECT MOD(3, 2)" + FromC)]
    [InlineData("SELECT c/name/value" + FromC + " WHERE LENGTH(c/name/value) = 1")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/name/value = CONCAT('a', 'b')")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/context/start_time/value < NOW()")]
    public void GivenAStringNumericOrTemporalFunction_WhenCompiling_ThenItIsAdmitted(string statement)
    {
        Compile(statement).Sql.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void GivenFunctionArguments_WhenCompiling_ThenNoArgumentTextOrFunctionNameReachesTheStatement()
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT CONCAT_WS('zq-sep', c/name/value, 'zq-tail') AS zq_alias, ROUND(4242.125, 2)" + FromC
            + " WHERE CONTAINS(c/name/value, 'zq-needle') = true AND LENGTH(c/name/value) > 31337");

        foreach (string fragment in new[] { "zq", "4242", "31337", "CONCAT_WS", "'name'" })
        {
            compiled.Sql.ShouldNotContain(fragment, Case.Insensitive);
        }

        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-sep");
        compiled.Parameters.Select(p => p.Value).ShouldContain("zq-needle");
        compiled.Columns.ShouldBe([new AqlResultColumn("zq_alias", null), new AqlResultColumn("#1", null)]);
        compiled.Projections.Select(p => p.Kind).ShouldBe([AqlProjectionKind.Scalar, AqlProjectionKind.Scalar]);
    }

    [Fact]
    public void GivenTemporalFunctions_WhenCompiling_ThenTheClockIsReadOnceAndBoundAsText()
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT CURRENT_DATE(), CURRENT_TIME(), CURRENT_DATE_TIME(), NOW(), CURRENT_TIMEZONE()" + FromC);

        foreach (string function in new[] { "GETDATE", "SYSDATETIME", "CURRENT_TIMESTAMP", "SYSDATETIMEOFFSET", "GETUTCDATE" })
        {
            compiled.Sql.ShouldNotContain(function, Case.Insensitive);
        }

        // NOW() and CURRENT_DATE_TIME() are one reading, so exactly one distinct date-time value is bound.
        string[] texts = [.. compiled.Parameters.Select(p => p.Value).OfType<string>().Distinct()];
        string dateTime = texts.Single(t => Regex.IsMatch(t, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2}$"));
        texts.ShouldContain(dateTime[..10]);
        texts.ShouldContain(dateTime[11..19]);
        texts.ShouldContain(dateTime[^6..]);
        DateTimeOffset.ParseExact(dateTime, "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture)
            .ShouldBeInRange(DateTimeOffset.Now.AddMinutes(-5), DateTimeOffset.Now.AddMinutes(5));
    }

    [Fact]
    public void GivenNestedFunctionsThatReuseTheirArguments_WhenCompiling_ThenTheEmittedStatementGrowsLinearly()
    {
        int Length(int depth)
        {
            string expression = "o/" + ItemPath("at0004") + "/value/magnitude";
            for (int i = 0; i < depth; i++)
            {
                expression = $"MOD(ROUND({expression}, 1), 7)";
            }

            return Compile($"SELECT {expression} FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[{BloodPressure}]").Sql.Length;
        }

        int one = Length(1);
        int two = Length(2);
        int three = Length(3);

        // Each level emits its arguments once, so each adds about the same text; copying them would triple the step.
        (three - two).ShouldBeLessThan(2 * (two - one));
    }

    [Theory]
    [InlineData("SELECT CONCAT_WS(CONCAT('a', 'b'), c/name/value, 'x')" + FromC)]
    [InlineData("SELECT CONCAT_WS(SUBSTRING(c/name/value, 1, 1), c/name/value, 'x')" + FromC)]
    [InlineData("SELECT c/name/value" + FromC + " WHERE CONCAT_WS(CURRENT_DATE(), 'a', 'b') = 'x'")]
    [InlineData("SELECT LENGTH(CONCAT_WS(CONCAT('a', 'b'), 'c', 'd'))" + FromC)]
    public void GivenACallAsTheConcatWsSeparator_WhenCompiling_ThenItIsRefusedByName(string statement)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(statement));

        error.Message.ShouldContain("CONCAT_WS");
        error.Message.ShouldContain("separator");
    }

    [Theory]
    [InlineData("SELECT CONCAT_WS('-', CONCAT('a', 'b'), c/name/value)" + FromC)]
    [InlineData("SELECT CONCAT_WS($sep, c/name/value, SUBSTRING(c/name/value, 1, 1))" + FromC)]
    [InlineData("SELECT CONCAT_WS(c/name/value, CONCAT('a', 'b'), 'x')" + FromC)]
    [InlineData("SELECT c/name/value" + FromC + " WHERE CONCAT_WS('/', c/name/value, 'x', SUBSTRING('yz', 1, 1)) = 'x'")]
    public void GivenALiteralParameterOrPathConcatWsSeparator_WhenCompiling_ThenCallsInTheOtherArgumentsAreAdmitted(string statement)
    {
        Compile(statement, new Dictionary<string, object?> { ["sep"] = "-" }).Sql.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void GivenConcatNestedToTheFunctionNestingLimit_WhenCompiling_ThenItIsAdmitted(int extraArguments)
    {
        // Eight levels of seven arguments spend exactly the default 64 predicate terms, so any CONCAT chain the term
        // budget admits also fits the repetition budget.
        string tail = string.Concat(Enumerable.Repeat(", 'x'", extraArguments));
        string expression = "'x'";
        for (int i = 0; i < 8; i++)
        {
            expression = $"CONCAT({expression}{tail})";
        }

        Compile($"SELECT {expression}" + FromC).Sql.ShouldNotBeNullOrEmpty();

        // The comparison itself is one more term.
        Compile("SELECT c/name/value" + FromC + $" WHERE {expression} = 'x'", options: new SqlServerAqlOptions { MaxPredicateTerms = 65 })
            .Sql.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void GivenCallsWhoseArgumentsAreReadManyTimes_WhenNestedFourDeep_ThenTheRepetitionBudgetRefusesThem()
    {
        // POSITION reads its first argument six times and SUBSTRING its start fifteen times once SQL Server inlines
        // their let-bound columns, so alternating them multiplies the work by 90 every two levels.
        static string Chain(int calls)
        {
            string expression = calls % 2 == 1 ? "POSITION('a', c/name/value)" : "SUBSTRING(c/name/value, 1, 1)";
            for (int level = calls - 1; level >= 1; level--)
            {
                expression = level % 2 == 1
                    ? $"POSITION({expression}, c/name/value)"
                    : $"SUBSTRING(c/name/value, {expression}, 1)";
            }

            return expression;
        }

        Compile($"SELECT {Chain(3)}" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Chain(4)}" + FromC))
            .Message.ShouldContain("repeated function terms");
        Should.Throw<AqlNotSupportedException>(() => Compile("SELECT c/name/value" + FromC + $" WHERE {Chain(4)} = 1"))
            .Message.ShouldContain("repeated function terms");
    }

    // The boundary tests below only compile, over harmless constants. Each chains one function through the argument
    // under test: the call at depth k has k reads-multipliers applied, so it spends (reads^k - 1) x (1 + arguments)
    // repeated terms, and the sum over the chain is checked against the fixed 2,048. Lowering a read count in
    // AqlSqlCompiler.ArgumentReads moves the boundary out by a level and fails the "refused" half.
    private static string Chain(string call, string leaf, int calls)
    {
        string expression = leaf;
        for (int i = 0; i < calls; i++)
        {
            expression = string.Format(CultureInfo.InvariantCulture, call, expression);
        }

        return expression;
    }

    private static void ShouldAdmitUpToAndRefusePast(string call, string leaf, int admittedCalls)
    {
        Compile("SELECT " + Chain(call, leaf, admittedCalls) + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile("SELECT " + Chain(call, leaf, admittedCalls + 1) + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Theory]
    [InlineData("MOD({0}, 1)")]
    [InlineData("CEIL({0})")]
    [InlineData("FLOOR({0})")]
    public void GivenModCeilOrFloorChained_WhenCompiling_ThenTheRepetitionBudgetAdmitsSixCallsAndRefusesSeven(string call) =>
        ShouldAdmitUpToAndRefusePast(call, "5", admittedCalls: 6);

    [Theory]
    [InlineData("SUBSTRING({0}, 1)")]
    [InlineData("SUBSTRING({0}, 1, 1)")]
    public void GivenSubstringTextChained_WhenCompiling_ThenTheRepetitionBudgetAdmitsSixCallsAndRefusesSeven(string call) =>
        ShouldAdmitUpToAndRefusePast(call, "'abc'", admittedCalls: 6);

    [Fact]
    public void GivenConcatChainedInAContainsNeedle_WhenCompiling_ThenTheRepetitionBudgetAdmitsFiveCallsAndRefusesSix()
    {
        // CONTAINS reads its needle five times and each seven-term CONCAT doubles that: 1,050 repeated terms for five
        // CONCATs, 2,163 for six. At four reads six would cost 1,722 and be admitted.
        const string Concat = "CONCAT({0}, 'x', 'x', 'x', 'x', 'x')";

        Compile($"SELECT CONTAINS(c/name/value, {Chain(Concat, "'x'", 5)})" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT CONTAINS(c/name/value, {Chain(Concat, "'x'", 6)})" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenEightConcatsOfEightArguments_WhenCompiling_ThenOnlyTheRepetitionBudgetRefusesThem()
    {
        // Seven arguments at eight levels spend 1,976 of 2,048 repeated terms; eight make it 2,223. The term limit is
        // raised to 72 (eight calls of nine terms) so the repetition budget is the only one in play.
        static string Eight(int arguments) =>
            Chain($"CONCAT({{0}}{string.Concat(Enumerable.Repeat(", 'x'", arguments - 1))})", "'x'", 8);

        var options = new SqlServerAqlOptions { MaxPredicateTerms = 72 };
        Compile($"SELECT {Eight(7)}" + FromC, options: options).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Eight(8)}" + FromC, options: options))
            .Message.ShouldContain("repeated function terms");
    }

    // The six tests below pin the remaining argument reads. A text-returning call cannot sit in a number slot (nor a
    // number or boolean in a text slot), so a number-slot chain alternates the call with LENGTH, which reads its
    // argument once and so leaves the multiplier under test as the only one that grows. Each admitted side stays within
    // the nesting, term and depth limits, so the refused side reaches only the repetition budget.
    [Fact]
    public void GivenSubstringLengthChained_WhenCompiling_ThenTheRepetitionBudgetAdmitsThreeLevelsAndRefusesFour()
    {
        // Each SUBSTRING reads its length six times, so level k spends 4 x (6^k - 1) and its LENGTH 2 x (6^(k+1) - 1):
        // 670 repeated terms for three levels, 4,120 for four.
        const string Call = "SUBSTRING('abc', 1, LENGTH({0}))";

        Compile($"SELECT {Chain(Call, "'abc'", 3)}" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Chain(Call, "'abc'", 4)}" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenSubstringStartChained_WhenCompiling_ThenTheRepetitionBudgetRefusesAWiderCallAtTheSameDepth()
    {
        // A two-argument SUBSTRING reads its start five times, so a chain of eight calls reaches 625 copies at the
        // bottom: 2,008 repeated terms with a LENGTH there, 2,632 with a three-term POSITION.
        const string Call = "SUBSTRING('abc', LENGTH({0}))";

        Compile($"SELECT {Chain(Call, "SUBSTRING('abc', LENGTH('abc'))", 3)}" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(
            () => Compile($"SELECT {Chain(Call, "SUBSTRING('abc', POSITION('a', 'b'))", 3)}" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenRoundNumberChained_WhenCompiling_ThenTheRepetitionBudgetAdmitsSixCallsAndRefusesSeven() =>
        ShouldAdmitUpToAndRefusePast("ROUND({0}, 1)", "5", admittedCalls: 6);

    [Fact]
    public void GivenConcatWsValuesChained_WhenCompiling_ThenTheRepetitionBudgetAdmitsSevenCallsAndRefusesEight()
    {
        // A CONCAT_WS reads each value twice. Nine terms per call spend 1,080 repeated terms for seven calls and 2,223
        // for eight; the term limit is raised to 72 so the repetition budget is the only one in play.
        const string Call = "CONCAT_WS('-', {0}, 'x', 'x', 'x', 'x', 'x', 'x')";
        var options = new SqlServerAqlOptions { MaxPredicateTerms = 72 };

        Compile($"SELECT {Chain(Call, "'x'", 7)}" + FromC, options: options).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Chain(Call, "'x'", 8)}" + FromC, options: options))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenConcatChainedInAContainsText_WhenCompiling_ThenTheRepetitionBudgetAdmitsSixCallsAndRefusesSeven()
    {
        // CONTAINS returns a boolean, so it is the outermost call and reads its text twice: nine-term CONCATs spend
        // 1,080 repeated terms for six and 2,223 for seven. The term limit is raised to 72 for the sixty-six terms.
        const string Concat = "CONCAT({0}, 'x', 'x', 'x', 'x', 'x', 'x', 'x')";
        var options = new SqlServerAqlOptions { MaxPredicateTerms = 72 };

        Compile($"SELECT CONTAINS({Chain(Concat, "'x'", 6)}, 'x')" + FromC, options: options).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(
            () => Compile($"SELECT CONTAINS({Chain(Concat, "'x'", 7)}, 'x')" + FromC, options: options))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenConcatChainedInAPositionText_WhenCompiling_ThenTheRepetitionBudgetAdmitsSixCallsAndRefusesSeven()
    {
        // POSITION returns a number, so it is the outermost call and reads its text four times: eight-term CONCATs spend
        // 1,968 repeated terms for six and 4,008 for seven.
        const string Concat = "CONCAT({0}, 'x', 'x', 'x', 'x', 'x', 'x')";

        Compile($"SELECT POSITION('a', {Chain(Concat, "'x'", 6)})" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT POSITION('a', {Chain(Concat, "'x'", 7)})" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    private static string ConcatOfLiterals(int arguments) =>
        "CONCAT(" + string.Join(", ", Enumerable.Repeat("'x'", arguments)) + ")";

    // The two pins below straddle the budget with one shape that fits and the nearest wider one, so a lower read count
    // admits the refused side. The chains above stop at the first refused level, where a lower count still refuses it.
    [Fact]
    public void GivenSubstringLengthChainedOverAConcat_WhenCompiling_ThenTheRepetitionBudgetAdmitsFiveArgumentsAndRefusesSix()
    {
        // Three levels of SUBSTRING('abc', 1, LENGTH(x)) copy the leaf 216 times: 1,960 repeated terms for a CONCAT of
        // five arguments, 2,175 for six. With five reads of the length rather than six, six arguments would cost 1,284.
        const string Call = "SUBSTRING('abc', 1, LENGTH({0}))";

        Compile($"SELECT {Chain(Call, ConcatOfLiterals(5), 3)}" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Chain(Call, ConcatOfLiterals(6), 3)}" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Fact]
    public void GivenPositionTextChainedThroughSubstring_WhenCompiling_ThenTheRepetitionBudgetAdmitsExactlyTheLastFittingShape()
    {
        // POSITION returns a number, so the inner POSITION feeds the outer one through a SUBSTRING start, which reads
        // it five times; the outer POSITION reads that text four times. MOD, CEIL and ABS read their argument three,
        // three and once. The two shapes differ by one term (MOD's second argument): the CEIL variant spends exactly
        // 2,048 repeated terms, the MOD variant 2,050. With three reads of a POSITION's text it would cost 1,564.
        const string Inner = "POSITION('a', SUBSTRING('abc', POSITION('a', 'abc')))";

        Compile($"SELECT CEIL(ABS(CEIL(MOD({Inner}, 1))))" + FromC).Sql.ShouldNotBeNullOrEmpty();
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT CEIL(ABS(MOD(MOD({Inner}, 1), 1)))" + FromC))
            .Message.ShouldContain("repeated function terms");
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("$flag", true)]
    public void GivenABooleanComparedWithABooleanFunction_WhenCompiling_ThenItIsBoundAsABit(string operand, bool expected)
    {
        CompiledAqlQuery compiled = Compile(
            "SELECT c/name/value" + FromC + $" WHERE CONTAINS(c/name/value, 'a') = {operand}",
            new Dictionary<string, object?> { ["flag"] = true });

        SqlParameter bit = compiled.Parameters.Single(p => p.SqlDbType == System.Data.SqlDbType.Bit);
        bit.Value.ShouldBe(expected);
        compiled.Sql.ShouldContain(bit.ParameterName + " AS r");
    }

    [Theory]
    [InlineData("SELECT LENGTH(5)" + FromC, "LENGTH")]
    [InlineData("SELECT ABS('x')" + FromC, "ABS")]
    [InlineData("SELECT CONCAT(c/name/value, 1)" + FromC, "CONCAT")]
    [InlineData("SELECT SUBSTRING(c/name/value, '1')" + FromC, "SUBSTRING")]
    [InlineData("SELECT LENGTH(CONTAINS(c/name/value, 'a'))" + FromC, "LENGTH")]
    [InlineData("SELECT CONCAT(c/name/value, NULL)" + FromC, "NULL")]
    [InlineData("SELECT ROUND(1.5, c/name/value)" + FromC, "ROUND")]
    [InlineData("SELECT ROUND(1.5, 1.5)" + FromC, "ROUND")]
    [InlineData("SELECT LENGTH(c/content)" + FromC, "bare object")]
    [InlineData("SELECT LENGTH(c/name/value), COUNT(*)" + FromC, "aggregate")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE LENGTH(c/name/value) = 'x'", "type")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE CONTAINS(c/name/value, 'a') > true", "boolean")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE CONTAINS(c/name/value, 'a') = 1", "type")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE NOW() > '2020-01-01T00:00:00Z'", "path")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE CURRENT_DATE_TIME() = CURRENT_DATE_TIME()", "path")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/context/start_time/value > CURRENT_DATE()", "date")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/context/start_time/value > CURRENT_TIME()", "time")]
    public void GivenACallTheExecutorCannotTypeOrRun_WhenCompiling_ThenItIsRefusedWithAReason(string statement, string reason)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Compile(statement));

        error.Message.ShouldContain(reason, Case.Insensitive);
    }

    [Fact]
    public void GivenAnInstantParameterAsAFunctionArgument_WhenCompiling_ThenItIsRefused()
    {
        var arguments = new Dictionary<string, object?> { ["p"] = DateTimeOffset.UnixEpoch };

        Should.Throw<AqlNotSupportedException>(() => Compile("SELECT LENGTH($p)" + FromC, arguments))
            .Message.ShouldContain("$p");
    }

    [Fact]
    public void GivenFunctionsNestedPastTheLimit_WhenCompiling_ThenTheShapeBudgetRefusesThem()
    {
        string Nested(int depth) => string.Concat(Enumerable.Repeat("ABS(", depth)) + "c/name/value" + new string(')', depth);

        Compile($"SELECT LENGTH({Nested(0)}), {Nested(8).Replace("c/name/value", "1", StringComparison.Ordinal)}" + FromC);
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT {Nested(9).Replace("c/name/value", "1", StringComparison.Ordinal)}" + FromC))
            .Message.ShouldContain("function nesting");
    }

    [Fact]
    public void GivenMoreFunctionArgumentsThanTheTermBudget_WhenCompiling_ThenTheShapeBudgetRefusesThem()
    {
        string arguments = string.Join(", ", Enumerable.Repeat("'x'", 40));

        Compile($"SELECT CONCAT({arguments})" + FromC, options: new SqlServerAqlOptions { MaxPredicateTerms = 41 });
        Should.Throw<AqlNotSupportedException>(() => Compile($"SELECT CONCAT({arguments})" + FromC, options: new SqlServerAqlOptions { MaxPredicateTerms = 40 }))
            .Message.ShouldContain("predicate terms");
    }

    [Fact]
    public void GivenPathsInsideASelectedFunction_WhenCompiling_ThenEachIsChargedAsAProjectedPath()
    {
        const string statement = "SELECT CONCAT(c/name/value, c/language/code_string)" + FromC;

        Compile(statement, options: new SqlServerAqlOptions { MaxProjectedPaths = 3 });
        Should.Throw<AqlNotSupportedException>(() => Compile(statement, options: new SqlServerAqlOptions { MaxProjectedPaths = 2 }))
            .Message.ShouldContain("projected paths");
    }

    [Fact]
    public void GivenPathsInsideAFunctionComparison_WhenCompiling_ThenTheirStepsAreChargedAsJoinWork()
    {
        const string statement = "SELECT c/uid/value" + FromC + " WHERE CONCAT(c/name/value, c/language/code_string) = 'x'";

        // The COMPOSITION class reserves two units and every path step costs one: 2 + 2 + 2 + 2.
        Compile(statement, options: new SqlServerAqlOptions { MaxJoinUnits = 8 });
        Should.Throw<AqlNotSupportedException>(() => Compile(statement, options: new SqlServerAqlOptions { MaxJoinUnits = 7 }))
            .Message.ShouldContain("join work");
    }

    private static CompiledAqlQuery Compile(
        string statement, Dictionary<string, object?>? arguments = null, SqlServerAqlOptions? options = null) =>
        AqlSqlCompiler.Compile(Parse(statement), arguments ?? [], tenantId: 1, skip: 0, take: 100, options);
}
