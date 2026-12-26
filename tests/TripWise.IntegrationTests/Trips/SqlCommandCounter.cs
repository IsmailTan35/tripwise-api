using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// An interceptor that counts every command EF Core sends to the database. The most direct way to catch the N+1 problem:
/// answering the question "how many SQL commands did this request run?" with a number in the test.
/// </summary>
/// <remarks>
/// DbCommandInterceptor is a hook plugged into EF's command execution pipeline (like middleware in Express, but
/// for SQL commands). Queries go through the Reader path, single-value ones such as <c>COUNT</c> through Reader or Scalar, writes
/// through Reader/NonQuery; all of them are counted.
/// </remarks>
internal sealed class SqlCommandCounter : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _commands = new();
    private volatile bool _recording;

    public IReadOnlyList<string> Commands => [.. _commands];

    /// <summary>Starts recording; recording stops when the returned object is disposed (used with <c>using</c>).</summary>
    public IDisposable Record()
    {
        _commands.Clear();
        _recording = true;
        return new Recording(this);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Count(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Count(command);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Count(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Count(command);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Count(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    private void Count(DbCommand command)
    {
        if (_recording)
        {
            _commands.Enqueue(command.CommandText);
        }
    }

    private sealed class Recording(SqlCommandCounter counter) : IDisposable
    {
        public void Dispose() => counter._recording = false;
    }
}
