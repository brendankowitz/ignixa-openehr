// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// The result of an openEHR request (C-API@1): either a value or an <see cref="OpenEhrProblem"/>, never both. A handler
/// returns a value or a problem directly through the implicit conversions.
/// </summary>
/// <typeparam name="T">The success value.</typeparam>
public sealed class OpenEhrResult<T>
    where T : notnull
{
    // The public constructors are the named alternates; static FromT/FromOpenEhrProblem methods would trip CA1000
    // (static members on a generic type) instead.
    private const string AlternateIsConstructor = "The public constructors are the named alternates.";

    private readonly T? _value;
    private readonly OpenEhrProblem? _problem;

    /// <summary>Initializes a new instance of the <see cref="OpenEhrResult{T}"/> class holding a value.</summary>
    public OpenEhrResult(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = value;
    }

    /// <summary>Initializes a new instance of the <see cref="OpenEhrResult{T}"/> class holding a problem.</summary>
    public OpenEhrResult(OpenEhrProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        _problem = problem;
    }

    /// <summary>Gets a value indicating whether the result holds a value rather than a problem.</summary>
    public bool IsSuccess => _problem is null;

    /// <summary>Gets the value.</summary>
    /// <exception cref="InvalidOperationException">The result is a problem.</exception>
    public T Value => _problem is null
        ? _value!
        : throw new InvalidOperationException($"The result is a problem, not a value: {_problem}.");

    /// <summary>Gets the problem.</summary>
    /// <exception cref="InvalidOperationException">The result is a value.</exception>
    public OpenEhrProblem Problem => _problem ?? throw new InvalidOperationException("The result is a value, not a problem.");

    [SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = AlternateIsConstructor)]
    public static implicit operator OpenEhrResult<T>(T value) => new(value);

    [SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = AlternateIsConstructor)]
    public static implicit operator OpenEhrResult<T>(OpenEhrProblem problem) => new(problem);

    /// <summary>Returns the value mapped by <paramref name="map"/>, or the same problem.</summary>
    public OpenEhrResult<TResult> Map<TResult>(Func<T, TResult> map)
        where TResult : notnull
    {
        ArgumentNullException.ThrowIfNull(map);
        return _problem is null ? new OpenEhrResult<TResult>(map(_value!)) : new OpenEhrResult<TResult>(_problem);
    }

    /// <inheritdoc />
    public override string ToString() => _problem is null ? $"Success({_value})" : $"Failure({_problem})";
}
