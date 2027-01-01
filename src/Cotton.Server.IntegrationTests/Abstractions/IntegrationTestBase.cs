// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cotton.Server.IntegrationTests.Abstractions
{
    public abstract class IntegrationTestBase : IDisposable
    {
        private readonly List<NpgsqlDataSource> _isolatedDataSources = [];
        private NpgsqlDataSource? _testDataSource;

        public const string DatabaseName = "cotton_dev_tests";
        protected string CurrentDatabaseName { get; }
        protected CottonDbContext DbContext { get; private set; }

        protected IntegrationTestBase()
            : this(GetTestSetting("COTTON_TEST_PG_DATABASE", DatabaseName))
        {
        }

        protected IntegrationTestBase(string databaseName)
        {
            CurrentDatabaseName = databaseName;
            DbContextOptionsBuilder<CottonDbContext> optionsBuilder = new();
            NpgsqlConnectionStringBuilder userBuilder = new NpgsqlConnectionStringBuilder
            {
                Host = TestPostgresHost,
                Port = TestPostgresPort,
                Username = TestPostgresUsername,
                Password = TestPostgresPassword,
                Database = databaseName,
                Pooling = false,
                PersistSecurityInfo = true,
            };
            optionsBuilder.UseNpgsql(userBuilder.ConnectionString, x =>
            {
                x.UseAdminDatabase("postgres");
            });
            DbContext = new(optionsBuilder.Options);
        }

        protected NpgsqlDataSource TestDataSource => _testDataSource
            ?? throw new InvalidOperationException("Recreate the test database before creating additional contexts.");

        protected async Task RecreateDatabaseAsync()
        {
            DbContext.ChangeTracker.Clear();
            await DbContext.Database.EnsureDeletedAsync();
            await DbContext.Database.EnsureCreatedAsync();
            string connectionString = DbContext.Database.GetConnectionString()!;
            await DbContext.DisposeAsync();
            if (_testDataSource is not null)
            {
                await _testDataSource.DisposeAsync();
            }
            _testDataSource = NpgsqlDataSource.Create(connectionString);
            DbContextOptionsBuilder<CottonDbContext> options = new();
            options.UseNpgsql(_testDataSource);
            DbContext = new(options.Options);
        }

        protected CottonDbContext CreateIsolatedDbContext(
            Action<DbContextOptionsBuilder<CottonDbContext>>? configure = null)
        {
            NpgsqlDataSource dataSource = NpgsqlDataSource.Create(DbContext.Database.GetConnectionString()!);
            _isolatedDataSources.Add(dataSource);
            DbContextOptionsBuilder<CottonDbContext> options = new();
            options.UseNpgsql(dataSource);
            configure?.Invoke(options);
            return new(options.Options);
        }

        protected static string TestPostgresHost => GetTestSetting("COTTON_TEST_PG_HOST", "localhost");

        protected static int TestPostgresPort
            => int.Parse(GetTestSetting("COTTON_TEST_PG_PORT", "5432"));

        protected static string TestPostgresUsername
            => GetTestSetting("COTTON_TEST_PG_USERNAME", "postgres");

        protected static string TestPostgresPassword
            => GetTestSetting("COTTON_TEST_PG_PASSWORD", "postgres");

        private static string GetTestSetting(string key, string fallback)
        {
            string? value = Environment.GetEnvironmentVariable(key);
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        public void Dispose()
        {
            DbContext?.Dispose();
            _testDataSource?.Dispose();
            _isolatedDataSources.ForEach(dataSource => dataSource.Dispose());
            GC.SuppressFinalize(this);
        }
    }
}
