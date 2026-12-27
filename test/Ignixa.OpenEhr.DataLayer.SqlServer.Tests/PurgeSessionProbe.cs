// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Looks into the physical SQL session of every connection a store closes, at the moment it closes, from SqlClient's
/// diagnostic events. The session is still the one the store used: the probe runs on its connection before SqlClient
/// returns it to the pool, so nothing has reset it. That is the only place a leftover temporary table of the session
/// shows, because the next use of the pooled connection drops it and a table of another session cannot be told apart
/// in <c>tempdb</c>. Only connections made with <see cref="ConnectionStringOf"/> are observed, so tests running in
/// parallel do not interfere.
/// </summary>
internal sealed class PurgeSessionProbe : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private const string ListenerName = "SqlClientDiagnosticListener";
    private const string ConnectionOpenAfterEvent = "Microsoft.Data.SqlClient.WriteConnectionOpenAfter";
    private const string ConnectionCloseBeforeEvent = "Microsoft.Data.SqlClient.WriteConnectionCloseBefore";

    private static readonly System.Reflection.FieldInfo[] ClearedByDispose =
        [.. new[] { "_userConnectionOptions", "_poolGroup" }.Select(name =>
            typeof(SqlConnection).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"SqlClient no longer keeps a connection's {name} where the probe expects it."))];
    private const string PlanTablesSql =
        """
        SELECT t.name
        FROM (VALUES (N'#PurgeObject'), (N'#PurgeContribution'), (N'#PurgeAssociation'), (N'#PurgeReceipt'), (N'#PurgeSource')) AS t(name)
        WHERE OBJECT_ID(N'tempdb..' + t.name) IS NOT NULL
        ORDER BY t.name;
        """;

    private readonly string _applicationName = "purge-session-probe-" + Guid.NewGuid().ToString("N");
    private readonly ConcurrentDictionary<SqlConnection, object[]> _observed = new();
    private readonly ConcurrentQueue<SessionAtClose> _closed = new();
    private readonly ConcurrentQueue<Exception> _failures = new();
    private readonly ConcurrentBag<IDisposable> _subscriptions = [];
    private readonly IDisposable _allListeners;

    private PurgeSessionProbe(string database)
    {
        ConnectionStringOf = new SqlConnectionStringBuilder(database) { ApplicationName = _applicationName }.ConnectionString;
        _allListeners = DiagnosticListener.AllListeners.Subscribe(this);
    }

    /// <summary>Gets the connection string a store must use for its connections to be observed.</summary>
    public string ConnectionStringOf { get; }

    /// <summary>Gets the sessions seen closing so far, oldest first.</summary>
    public IReadOnlyList<SessionAtClose> Closed
    {
        get
        {
            _failures.ShouldBeEmpty("the probe could not look into a session");
            return [.. _closed];
        }
    }

    /// <summary>Starts observing the connections made to <paramref name="database"/> through <see cref="ConnectionStringOf"/>.</summary>
    public static PurgeSessionProbe Start(string database) => new(database);

    /// <summary>Runs <paramref name="operation"/>, which must close exactly one observed connection, and returns that session.</summary>
    public async Task<SessionAtClose> ObserveAsync(Func<Task> operation)
    {
        int before = Closed.Count;
        await operation();
        IReadOnlyList<SessionAtClose> after = Closed;
        after.Count.ShouldBe(before + 1, "the operation must have used exactly one observed connection");
        return after[^1];
    }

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
        if (value.Value?.GetType().GetProperty("Connection")?.GetValue(value.Value) is not SqlConnection connection)
        {
            return;
        }

        if (value.Key == ConnectionOpenAfterEvent)
        {
            if (new SqlConnectionStringBuilder(connection.ConnectionString).ApplicationName == _applicationName)
            {
                _observed.TryAdd(connection, [.. ClearedByDispose.Select(field => field.GetValue(connection)!)]);
            }
        }
        else if (value.Key == ConnectionCloseBeforeEvent && _observed.TryRemove(connection, out object[]? cleared))
        {
            try
            {
                // Disposing a connection clears its options and pool group just before SqlClient reports it closing, and a
                // command cannot run without them. They are put back for the look and taken away again for SqlClient.
                Restore(connection, cleared);
                try
                {
                    _closed.Enqueue(Look(connection));
                }
                finally
                {
                    Restore(connection, new object?[ClearedByDispose.Length]);
                }
            }
            catch (Exception ex)
            {
                _failures.Enqueue(ex);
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

    private static void Restore(SqlConnection connection, object?[] values)
    {
        for (int i = 0; i < ClearedByDispose.Length; i++)
        {
            ClearedByDispose[i].SetValue(connection, values[i]);
        }
    }

    private static SessionAtClose Look(SqlConnection connection)
    {
        int session;
        using (SqlCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT @@SPID;";
            session = Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        List<string> tables = [];
        using (SqlCommand command = connection.CreateCommand())
        {
            command.CommandText = PlanTablesSql;
            using SqlDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        return new SessionAtClose(connection.ServerProcessId, session, tables);
    }

    /// <summary>What a session held when its connection was about to return to the pool.</summary>
    /// <param name="ServerProcessId">The session id SqlClient reports for the connection.</param>
    /// <param name="SessionId">The <c>@@SPID</c> the session itself reports.</param>
    /// <param name="PlanTables">The purge plan's temporary tables the session still holds.</param>
    internal sealed record SessionAtClose(int ServerProcessId, int SessionId, IReadOnlyList<string> PlanTables);
}
