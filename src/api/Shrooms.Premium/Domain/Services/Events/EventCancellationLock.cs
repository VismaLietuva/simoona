using System;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models.Events;

namespace Shrooms.Premium.Domain.Services.Events
{
    /// <summary>
    /// A SQL Server application lock per event, so it holds across every instance of the API.
    /// The connection owns it rather than a transaction: the work inside saves several times,
    /// waits for the wall service's own lock and queues jobs that read what was saved. One
    /// transaction around all of that could deadlock, and would queue the jobs before the commit.
    /// </summary>
    public class EventCancellationLock : IEventCancellationLock
    {
        private const string Shared = "Shared";
        private const string Exclusive = "Exclusive";

        private readonly DbSet<Event> _eventsDbSet;

        public EventCancellationLock(IUnitOfWork2 uow)
        {
            _eventsDbSet = uow.GetDbSet<Event>();
        }

        public Task WhileNotCancellingAsync(Guid eventId, Func<Task> work) => RunAsync(eventId, Shared, work);

        public Task WhileCancellingAsync(Guid eventId, Func<Task> work) => RunAsync(eventId, Exclusive, work);

        private async Task RunAsync(Guid eventId, string mode, Func<Task> work)
        {
            var database = _eventsDbSet.GetService<ICurrentDbContext>().Context.Database;
            var resource = $"EventCancellation:{eventId:N}";

            // Keeps the work on the one connection that owns the lock.
            await database.OpenConnectionAsync();
            try
            {
                await AcquireAsync(database, resource, mode);
                try
                {
                    await work();
                }
                finally
                {
                    await ReleaseAsync(database, resource);
                }
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        }

        private static async Task AcquireAsync(DatabaseFacade database, string resource, string mode)
        {
            var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
            await database.ExecuteSqlRawAsync(
                "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = @mode, @LockOwner = 'Session', @LockTimeout = 15000",
                result,
                new SqlParameter("@resource", resource),
                new SqlParameter("@mode", mode));

            if ((int)result.Value < 0)
            {
                throw new TimeoutException($"Could not get the lock {resource} ({mode}): sp_getapplock returned {result.Value}.");
            }
        }

        private static async Task ReleaseAsync(DatabaseFacade database, string resource)
        {
            try
            {
                await database.ExecuteSqlRawAsync(
                    "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session'",
                    new SqlParameter("@resource", resource));
            }
            catch (Exception e) when (e is SqlException or InvalidOperationException)
            {
                // The connection is broken, and an error from the work itself must not be hidden
                // by this one. Dropping the pooled connections ends the session, and the lock with
                // it, instead of leaving it held until the connection is next used.
                SqlConnection.ClearPool((SqlConnection)database.GetDbConnection());
            }
        }
    }
}
