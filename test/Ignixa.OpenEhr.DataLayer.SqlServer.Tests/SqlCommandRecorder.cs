// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Records the text, timeout and parameter values of every command SqlClient is about to run against one database,
/// from SqlClient's diagnostic events, so a test can observe commands its code creates internally. Only commands whose
/// connection is in the named database are kept, so tests running in parallel against other databases do not
/// interfere.
/// </summary>
internal sealed class SqlCommandRecorder : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private const string ListenerName = "SqlClientDiagnosticListener";
    private const string CommandBeforeEvent = "Microsoft.Data.SqlClient.WriteCommandBefore";

    private readonly string _database;
    private readonly bool _disableFactWrites;
    private readonly ConcurrentQueue<(string Text, int Timeout)> _commands = new();
    private readonly ConcurrentQueue<object?[]> _parameterValues = new();
    private readonly ConcurrentQueue<(string Text, SqlParameter[] Parameters)> _executions = new();
    private readonly ConcurrentBag<IDisposable> _subscriptions = [];
    private readonly IDisposable _allListeners;

    private SqlCommandRecorder(string database, bool disableFactWrites)
    {
        _database = database;
        _disableFactWrites = disableFactWrites;
        _allListeners = DiagnosticListener.AllListeners.Subscribe(this);
    }

    /// <summary>Gets the commands recorded so far, in the order SqlClient was about to run them.</summary>
    public IReadOnlyList<(string Text, int Timeout)> Commands => [.. _commands];

    /// <summary>Gets the text of each command recorded so far with a copy of its parameters, so a test can run it again.</summary>
    public IReadOnlyList<(string Text, SqlParameter[] Parameters)> Executions => [.. _executions];

    /// <summary>
    /// Counts the recorded commands that bind <paramref name="value"/> as one of their parameter values, by value
    /// equality, so a test can observe what a command was run with without depending on its text.
    /// </summary>
    public int CommandsBinding(object value) => _parameterValues.Count(values => values.Contains(value));

    /// <summary>Starts recording the commands run against the database <paramref name="connectionString"/> names.</summary>
    public static SqlCommandRecorder Start(string connectionString, bool disableFactWrites = false) =>
        new(new SqlConnectionStringBuilder(connectionString).InitialCatalog, disableFactWrites);

    public void Dispose()
    {
        _allListeners.Dispose();
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }

    void IObserver<DiagnosticListener>.OnNext(DiagnosticListener value)
    {
        if (value.Name == ListenerName)
        {
            _subscriptions.Add(value.Subscribe(this));
        }
    }

    void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key == CommandBeforeEvent
            && value.Value?.GetType().GetProperty("Command")?.GetValue(value.Value) is SqlCommand command
            && command.Connection?.Database == _database)
        {
            _commands.Enqueue((command.CommandText, command.CommandTimeout));
            _parameterValues.Enqueue([.. command.Parameters.Cast<SqlParameter>().Select(p => p.Value)]);
            _executions.Enqueue((
                command.CommandText,
                [.. command.Parameters.Cast<SqlParameter>().Select(p => (SqlParameter)((ICloneable)p).Clone())]));
            // Benchmark control only: keep the production extraction, payload, transaction and round trip.
            // Match the entire statement in this disposable database; never mark an unwritten version complete.
            if (_disableFactWrites && command.CommandText == SqlNumericPathIndex.InsertSql)
            {
                command.CommandText = "RETURN;";
            }
        }
    }

    void IObserver<DiagnosticListener>.OnCompleted()
    {
    }

    void IObserver<DiagnosticListener>.OnError(Exception error)
    {
    }

    void IObserver<KeyValuePair<string, object?>>.OnCompleted()
    {
    }

    void IObserver<KeyValuePair<string, object?>>.OnError(Exception error)
    {
    }
}
