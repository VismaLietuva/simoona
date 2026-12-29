using System;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using NUnit.Framework;
using Shrooms.DataLayer.EFCoreMigrations;

namespace Shrooms.Tests.DataLayer
{
    /// <summary>
    /// Runs the AddNotificationUsersUserSeenIndex migration on a real SQL Server (LocalDB), in a
    /// throwaway database that holds only the NotificationUsers table. The migration is guarded
    /// SQL, so nothing else executes it before a deployment does. Ignored where LocalDB is not
    /// available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NotificationUsersIndexMigrationSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string Composite = "IX_NotificationUsers_UserId_IsAlreadySeen (UserId, IsAlreadySeen)";
        private const string SeenOnly = "ix_notification_IsAlreadySeen (IsAlreadySeen)";

        private string _database;
        private SqlConnection _connection;
        private SqlServerContext _context;

        [SetUp]
        public void CreateDatabase()
        {
            var database = "NotificationUsersIndexTests_" + Guid.NewGuid().ToString("N");

            try
            {
                using var master = new SqlConnection(Server + ";Database=master");
                master.Open();
                Execute(master, $"CREATE DATABASE [{database}]");
            }
            catch (Exception e) when (e is SqlException or PlatformNotSupportedException or InvalidOperationException)
            {
                Assert.Ignore("Needs SQL Server LocalDB: " + e.Message);
            }

            _database = database;
            _connection = new SqlConnection(Server + ";Database=" + database);
            _connection.Open();
            _context = new SqlServerContext(new DbContextOptionsBuilder<SqlServerContext>().UseSqlServer(_connection).Options);

            Execute(@"
CREATE TABLE dbo.NotificationUsers (
    [NotificationId] int NOT NULL,
    [UserId] nvarchar(128) NOT NULL,
    [IsAlreadySeen] bit NOT NULL,
    CONSTRAINT PK_NotificationUsers PRIMARY KEY ([NotificationId], [UserId]));
CREATE NONCLUSTERED INDEX [ix_notification_IsAlreadySeen] ON dbo.NotificationUsers ([IsAlreadySeen]);
INSERT dbo.NotificationUsers VALUES (1, N'a', 0), (1, N'b', 1), (2, N'a', 1);");
        }

        [TearDown]
        public void DropDatabase()
        {
            _context?.Dispose();
            _connection?.Dispose();

            if (_database == null)
            {
                return;
            }

            using var master = new SqlConnection(Server + ";Database=master");
            master.Open();
            Execute(master, $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
            _database = null;
        }

        // IX_NotificationUsers_UserId is what EF Core scaffolds; IX_UserId is what a database
        // restored from the EF6 schema has.
        [TestCase("IX_NotificationUsers_UserId")]
        [TestCase("IX_UserId")]
        public void Up_Replaces_The_Single_Column_Index_Whatever_Its_Name(string oldName)
        {
            Execute($"CREATE NONCLUSTERED INDEX [{oldName}] ON dbo.NotificationUsers ([UserId])");

            Run(new AddNotificationUsersUserSeenIndex().UpOperations);

            Assert.That(NonClusteredIndexes(), Is.EquivalentTo(new[] { Composite, SeenOnly }));
        }

        [Test]
        public void Up_Without_A_Single_Column_Index_Only_Adds_The_New_One()
        {
            Run(new AddNotificationUsersUserSeenIndex().UpOperations);

            Assert.That(NonClusteredIndexes(), Is.EquivalentTo(new[] { Composite, SeenOnly }));
        }

        [Test]
        public void Up_Twice_Changes_Nothing_The_Second_Time()
        {
            Execute("CREATE NONCLUSTERED INDEX [IX_UserId] ON dbo.NotificationUsers ([UserId])");

            Run(new AddNotificationUsersUserSeenIndex().UpOperations);
            Run(new AddNotificationUsersUserSeenIndex().UpOperations);

            Assert.That(NonClusteredIndexes(), Is.EquivalentTo(new[] { Composite, SeenOnly }));
        }

        [Test]
        public void Down_Brings_Back_The_Single_Column_Index_Under_The_EF_Core_Name()
        {
            Execute("CREATE NONCLUSTERED INDEX [IX_UserId] ON dbo.NotificationUsers ([UserId])");
            Run(new AddNotificationUsersUserSeenIndex().UpOperations);

            Run(new AddNotificationUsersUserSeenIndex().DownOperations);

            Assert.That(NonClusteredIndexes(), Is.EquivalentTo(new[] { "IX_NotificationUsers_UserId (UserId)", SeenOnly }));
        }

        // Executes the migration's operations the way the migrator does.
        private void Run(IReadOnlyList<MigrationOperation> operations)
        {
            var connection = _context.GetService<IRelationalConnection>();

            foreach (var command in _context.GetService<IMigrationsSqlGenerator>().Generate(operations))
            {
                command.ExecuteNonQuery(connection);
            }
        }

        // Every nonclustered index on the table as "name (key columns in order)".
        private List<string> NonClusteredIndexes()
        {
            using var command = new SqlCommand(
                @"SELECT i.name + N' (' + STRING_AGG(c.name, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal) + N')'
                  FROM sys.indexes i
                  JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                  JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE i.object_id = OBJECT_ID(N'dbo.NotificationUsers') AND i.type = 2
                  GROUP BY i.name",
                _connection);
            using var reader = command.ExecuteReader();
            var indexes = new List<string>();

            while (reader.Read())
            {
                indexes.Add(reader.GetString(0));
            }

            return indexes;
        }

        private void Execute(string sql) => Execute(_connection, sql);

        private static void Execute(SqlConnection connection, string sql)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private sealed class SqlServerContext : DbContext
        {
            public SqlServerContext(DbContextOptions<SqlServerContext> options)
                : base(options)
            {
            }
        }
    }
}
