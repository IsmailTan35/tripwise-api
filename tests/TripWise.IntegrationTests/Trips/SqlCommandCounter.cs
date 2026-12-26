using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// EF Core'un veritabanına gönderdiği her komutu sayan interceptor. N+1 sorununu yakalamanın en dolaysız yolu:
/// "bu istek kaç SQL komutu çalıştırdı?" sorusunu testte sayıyla yanıtlamak.
/// </summary>
/// <remarks>
/// DbCommandInterceptor, EF'in komut çalıştırma hattına takılan bir kancadır (Express'teki middleware gibi, ama
/// SQL komutları için). Sorgular Reader, <c>COUNT</c> gibi tek değerliler Reader ya da Scalar, yazmalar
/// Reader/NonQuery yolundan geçer; hepsi sayılır.
/// </remarks>
internal sealed class SqlCommandCounter : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _commands = new();
    private volatile bool _recording;

    public IReadOnlyList<string> Commands => [.. _commands];

    /// <summary>Kaydı başlatır; dönen nesne dispose edilince kayıt durur (<c>using</c> ile kullanılır).</summary>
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
