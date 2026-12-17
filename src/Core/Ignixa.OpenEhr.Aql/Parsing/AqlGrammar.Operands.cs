// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Aql.Ast;
using Superpower;
using Superpower.Model;
using K = Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind;
using Lexeme = Superpower.Model.Token<Ignixa.OpenEhr.Aql.Parsing.AqlTokenKind>;

namespace Ignixa.OpenEhr.Aql.Parsing;

internal sealed partial class AqlGrammar
{
    private TokenListParser<K, AqlOperand> Operand(int depth) => Decide<AqlOperand>(input =>
    {
        if (IsCall(input))
        {
            return Function(depth).Select(call => (AqlOperand)call);
        }

        return IsValue(Current(input)) ? _value : _pathOperand;
    });

    private ParseAbortedException UnsupportedFunction(Lexeme name)
    {
        string function = name.ToStringValue().ToUpperInvariant();
        return Unsupported($"{function}() function", $"{function}() is not supported here.", At(name));
    }

    private TokenListParser<K, AqlFunctionCall> Function(int depth) => Decide<AqlFunctionCall>(input =>
    {
        Lexeme name = Current(input);
        if (!AqlFunctionCall.TryParseName(name.ToStringValue(), out AqlFunction function))
        {
            throw UnsupportedFunction(name);
        }

        int nested = Nested(depth, name);
        return from identifier in Kind(K.Identifier)
               from open in Kind(K.LeftParen)
               from arguments in Arguments(function, nested)
               from close in EndCall(name, function, arguments.Length)
               select new AqlFunctionCall(function, [.. arguments], At(name));
    });

    private TokenListParser<K, AqlOperand[]> Arguments(AqlFunction function, int depth) => Decide<AqlOperand[]>(input =>
        Current(input).Kind == K.RightParen ? Constant<AqlOperand[]>([]) : Argument(function, depth).AtLeastOnceDelimitedBy(Comma));

    private TokenListParser<K, AqlOperand> Argument(AqlFunction function, int depth)
    {
        TokenListParser<K, AqlOperand> operand = Operand(depth);
        return Decide<AqlOperand>(input =>
        {
            Lexeme token = Current(input);
            if (token.Kind == K.RightParen)
            {
                throw Syntax($"Expected a function argument, found {Describe(token)}.", token);
            }

            if (function == AqlFunction.Terminology && token.Kind is not (K.String or K.Parameter))
            {
                throw Syntax($"TERMINOLOGY arguments are strings or parameters, found {Describe(token)}.", token);
            }

            return operand;
        });
    }

    private TokenListParser<K, Lexeme> EndCall(Lexeme name, AqlFunction function, int count) => Decide<Lexeme>(input =>
    {
        Lexeme token = Current(input);
        if (token.Kind != K.RightParen)
        {
            throw Syntax($"Expected ',' or ')', found {Describe(token)}.", token);
        }

        // An arity error precedes a lexical error after ')'.
        return AqlFunctionCall.DescribeArityMismatch(function, count) is { } message
            ? throw Syntax(message, name)
            : Kind(K.RightParen);
    });

    private static bool IsValue(Lexeme token) =>
        token.Kind is K.String or K.Parameter or K.Minus or K.Number
        || Is(token, "TRUE") || Is(token, "FALSE") || Is(token, "NULL");

    // Validate before advancing, then return the value directly. Binding it with parser.Value(value)
    // would allocate a new parser and capture the literal for every item in a MATCHES list.
    private TokenListParserResult<K, AqlOperand> ReadValue(TokenList<K> input)
    {
        Lexeme token = Current(input);
        AqlPosition position = At(token);
        if (token.Kind is K.Number or K.Minus)
        {
            Lexeme digits = token.Kind == K.Minus ? Peek(input) : token;
            if (digits.Kind != K.Number)
            {
                throw Syntax($"Expected a number after '-', found {Describe(digits)}.", digits);
            }

            string text = (token.Kind == K.Minus ? "-" : string.Empty) + digits.ToStringValue();
            (AqlLiteral? literal, AqlIssue? issue) = AqlNumberLiteral.Create(text, position);
            if (issue is not null)
            {
                throw new ParseAbortedException(issue);
            }

            TokenListParser<K, Lexeme> number = token.Kind == K.Minus ? NegativeNumber : Kind(K.Number);
            return TokenListParserResult.Value((AqlOperand)literal!, input, number(input).Remainder);
        }

        AqlOperand value = token.Kind switch
        {
            K.String => new AqlStringLiteral(Unquote(token.ToStringValue()), position),
            K.Parameter => new AqlParameter(token.ToStringValue()[1..], position),
            K.Identifier when Is(token, "NULL") => new AqlNullLiteral(position),
            K.Identifier when Is(token, "TRUE") || Is(token, "FALSE") => new AqlBooleanLiteral(Is(token, "TRUE"), position),
            _ => throw new InvalidOperationException("Expected a literal or parameter token."),
        };
        return TokenListParserResult.Value(value, input, Kind(token.Kind)(input).Remainder);
    }

    private static string Unquote(string quoted)
    {
        var value = new StringBuilder(quoted.Length - 2);
        for (int i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] == '\\' && quoted[i + 1] is '\'' or '"' or '\\')
            {
                i++;
            }

            value.Append(quoted[i]);
        }

        return value.ToString();
    }

    private static AqlComparisonOperator? Operator(K kind) => kind switch
    {
        K.Equal => AqlComparisonOperator.Equal,
        K.NotEqual => AqlComparisonOperator.NotEqual,
        K.Less => AqlComparisonOperator.LessThan,
        K.LessOrEqual => AqlComparisonOperator.LessThanOrEqual,
        K.Greater => AqlComparisonOperator.GreaterThan,
        K.GreaterOrEqual => AqlComparisonOperator.GreaterThanOrEqual,
        _ => null,
    };

    private TokenListParser<K, AqlComparisonOperator> ComparisonOperator(string expected) => Decide<AqlComparisonOperator>(input =>
    {
        Lexeme token = Current(input);
        return Operator(token.Kind) is { } op
            ? Kind(token.Kind).Value(op)
            : throw Syntax($"Expected {expected}, found {Describe(token)}.", token);
    });
}
