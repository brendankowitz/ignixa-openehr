// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
using System.Globalization;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// The parts of an exception that may be logged when its messages may not: the type of every exception in its chain and
/// the database error numbers. A database provider's messages can name the server, database or login, and an
/// exception wrapping one often repeats its message, so a failure that involves a database is logged as these only.
/// </summary>
/// <remarks>
/// The chain is the exception, then its inner exceptions breadth first: every one of an
/// <see cref="AggregateException"/>'s <see cref="AggregateException.InnerExceptions"/>, otherwise the
/// <see cref="Exception.InnerException"/>.
/// </remarks>
public static class ExceptionDescription
{
    /// <summary>The value of <see cref="DatabaseErrorNumbers"/> when the chain has no database exception.</summary>
    public const string NoErrorNumbers = "none";

    /// <summary>Whether a <see cref="DbException"/> is anywhere in the chain of <paramref name="exception"/>.</summary>
    public static bool InvolvesDatabase(Exception exception) => Chain(exception).OfType<DbException>().Any();

    /// <summary>The full type names of the chain of <paramref name="exception"/>, outermost first, comma-separated.</summary>
    public static string TypeNames(Exception exception) =>
        string.Join(", ", Chain(exception).Select(link => link.GetType().FullName));

    /// <summary>
    /// The error numbers of every <see cref="DbException"/> in the chain of <paramref name="exception"/>, comma-separated,
    /// or <see cref="NoErrorNumbers"/>: <paramref name="describer"/>'s when given, else each one's
    /// <see cref="DbException.ErrorCode"/>.
    /// </summary>
    public static string DatabaseErrorNumbers(Exception exception, IDatabaseErrorDescriber? describer)
    {
        int[] numbers = [.. Chain(exception).OfType<DbException>().SelectMany(database => describer?.ErrorNumbers(database) ?? [database.ErrorCode])];

        return numbers.Length == 0
            ? NoErrorNumbers
            : string.Join(", ", numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));
    }

    private static List<Exception> Chain(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        List<Exception> chain = [];
        Queue<Exception> pending = new([exception]);
        while (pending.TryDequeue(out Exception? current))
        {
            chain.Add(current);
            if (current is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    pending.Enqueue(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Enqueue(inner);
            }
        }

        return chain;
    }
}
