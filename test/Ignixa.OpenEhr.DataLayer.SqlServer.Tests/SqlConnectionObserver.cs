// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Finds the connection that code under test opens with a connection string, through SqlClient's diagnostic events, and
/// makes it fail. A pending read ends as with SqlClient's timeout, but without marking the connection as broken, which
/// SqlClient does just afterwards. SqlClient has no public way to stop there, so the read and the write use its private
/// fields: if a new version of SqlClient fails here, check whether it still closes a reader while a read is pending.
/// The connection is found by its server, which parallel tests share, so give it an address of its own with a proxy.
/// </summary>
internal sealed class SqlConnectionObserver : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private readonly string _dataSource;
    private readonly List<IDisposable> _subscriptions = [];
    private SqlConnection? _connection;
    private object? _physical;
    private Exception? _closeFailure;

    public SqlConnectionObserver(string connectionString)
    {
        _dataSource = new SqlConnectionStringBuilder(connectionString).DataSource;
        _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
    }

    /// <summary>Whether SqlClient will close the connection whose read failed instead of returning it to the pool.</summary>
    public bool IsDiscarded => (bool)Member(_physical.ShouldNotBeNull(), "IsConnectionDoomed");

    /// <summary>The connection whose command ran last.</summary>
    public SqlConnection Connection => _connection.ShouldNotBeNull();

    /// <summary>Makes the next attempt to close the connection throw <paramref name="failure"/>.</summary>
    public void FailNextClose(Exception failure) => _closeFailure = failure;

    /// <summary>Makes the next write, such as that of a cancel, throw <paramref name="failure"/>, as an earlier failed write does.</summary>
    public void FailNextWrite(Exception failure)
    {
        object state = PhysicalState();
        Field(state, "_delayedWriteAsyncCallbackException").SetValue(state, failure);
    }

    /// <summary>
    /// Waits until the connection waits for one and the same read for a while: what the server sent before is then read.
    /// </summary>
    public async Task WaitForPendingReadAsync()
    {
        var limit = Stopwatch.StartNew();
        object? pending = null;
        for (int seen = 0; seen < 5; await Task.Delay(20))
        {
            limit.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30), "The connection does not wait for a read.");
            object? read = PendingRead() is { Task.IsCompleted: false } waiting ? waiting : null;
            seen = read is not null && ReferenceEquals(read, pending) ? seen + 1 : 0;
            pending = read;
        }
    }

    /// <summary>Fails the read that the connection waits for with <paramref name="failure"/>.</summary>
    public void FailPendingRead(SqlException failure)
    {
        _physical = Member(Connection, "InnerConnection");
        PendingRead().ShouldNotBeNull().TrySetException(failure).ShouldBeTrue();
    }

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == "SqlClientDiagnosticListener")
        {
            _subscriptions.Add(value.Subscribe(this));
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key.EndsWith("WriteCommandBefore", StringComparison.Ordinal)
            && value.Value?.GetType().GetProperty("Command")?.GetValue(value.Value) is SqlCommand { Connection: { } connection }
            && connection.DataSource == _dataSource)
        {
            _connection = connection;
        }

        if (value.Key.EndsWith("WriteConnectionCloseBefore", StringComparison.Ordinal)
            && _connection is not null
            && ReferenceEquals(value.Value?.GetType().GetProperty("Connection")?.GetValue(value.Value), _connection)
            && Interlocked.Exchange(ref _closeFailure, null) is { } failure)
        {
            throw failure;
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose() => _subscriptions.ForEach(subscription => subscription.Dispose());

    private TaskCompletionSource<object>? PendingRead()
    {
        object state = PhysicalState();
        return (TaskCompletionSource<object>?)Field(state, "_networkPacketTaskSource").GetValue(state);
    }

    private object PhysicalState() => Member(Member(Member(Connection, "InnerConnection"), "Parser"), "_physicalStateObj");

    private static FieldInfo Field(object owner, string name)
    {
        for (Type? type = owner.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(name, Any) is { } field)
            {
                return field;
            }
        }

        throw new MissingFieldException(owner.GetType().FullName, name);
    }

    private static object Member(object owner, string name)
    {
        for (Type? type = owner.GetType(); type is not null; type = type.BaseType)
        {
            if ((type.GetProperty(name, Any)?.GetValue(owner) ?? type.GetField(name, Any)?.GetValue(owner)) is { } value)
            {
                return value;
            }
        }

        throw new MissingMemberException(owner.GetType().FullName, name);
    }
}
