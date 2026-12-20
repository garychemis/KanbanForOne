using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Services;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Tests;

public sealed class ReviewOpinionRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KanbanForOne.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Opinions_round_trip_independently_and_sort_by_last_edit()
    {
        var database = await CreateDatabaseAsync();
        var repository = new ReviewOpinionRepository(database);
        var first = CreateOpinion();
        var second = first with
        {
            Id = Guid.NewGuid(),
            ReviewDate = first.ReviewDate.AddDays(-1),
            UpdatedAt = first.UpdatedAt.AddMinutes(1)
        };
        await repository.UpsertAsync(first);
        Assert.Equal("2026-11-30", await ScalarAsync(database, "SELECT ReviewDate FROM ReviewOpinions"));
        await repository.UpsertAsync(second);

        var reloaded = new ReviewOpinionRepository(new DatabaseService(database.DatabasePath));
        Assert.Equal(new[] { second, first }, await reloaded.GetAllAsync());

        var edited = first with
        {
            Role = "审核",
            ProjectNumber = "P-002",
            Discipline = "工艺",
            ReviewDate = first.ReviewDate.AddDays(-2),
            DesignFileName = "工艺流程图 B 版.dwg",
            Content = "校核意见已落实。",
            UpdatedAt = first.UpdatedAt.AddHours(1)
        };
        await reloaded.UpsertAsync(edited with { CreatedAt = edited.UpdatedAt });
        Assert.Equal(new[] { edited, second }, await repository.GetAllAsync());

        await repository.DeleteAsync(edited.Id);
        Assert.Equal(second, Assert.Single(await reloaded.GetAllAsync()));
    }

    [Fact]
    public async Task Invalid_edits_leave_the_original_opinion_intact()
    {
        var repository = new ReviewOpinionRepository(await CreateDatabaseAsync());
        var opinion = CreateOpinion();
        await repository.UpsertAsync(opinion);
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync(opinion with { Role = "设计" }));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync(opinion with { ProjectNumber = " " }));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync(opinion with { Discipline = "" }));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync(opinion with { Content = "\r\n" }));
        Assert.Equal(opinion, Assert.Single(await repository.GetAllAsync()));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    public async Task Legacy_database_and_backup_upgrade_with_existing_data(int version, bool restore)
    {
        var database = await CreateDatabaseAsync();
        await ExecuteAsync(database, "INSERT INTO AppSettings (Key, Value) VALUES ('legacy', '保留')");
        var opinion = CreateOpinion();
        if (version == 4)
        {
            await ExecuteAsync(database, "DROP TABLE ReviewOpinions; PRAGMA user_version = 4;");
        }
        else
        {
            await new ReviewOpinionRepository(database).UpsertAsync(opinion);
            if (version == 5)
                await ExecuteAsync(database, "ALTER TABLE ReviewOpinions DROP COLUMN DesignFileName;");
            await ExecuteAsync(database, $"ALTER TABLE ReviewOpinions DROP COLUMN ReviewDate; PRAGMA user_version = {version};");
        }

        if (restore)
        {
            var staged = await CopySnapshotAsync(database, "staged.db");
            await BackupService.PrepareDatabaseForRestoreAsync(staged.DatabasePath);
            Assert.Equal((long)version, await ScalarAsync(database, "PRAGMA user_version"));
            // 核心恢复只复制主文件，迁移结果不能依赖临时目录中的 WAL。
            var restored = Path.Combine(_root, "restored.db");
            File.Copy(staged.DatabasePath, restored);
            database = new DatabaseService(restored);
        }
        else
        {
            await database.InitializeAsync();
        }

        Assert.Equal(7L, await ScalarAsync(database, "PRAGMA user_version"));
        Assert.Equal("保留", await ScalarAsync(database, "SELECT Value FROM AppSettings WHERE Key = 'legacy'"));
        var repository = new ReviewOpinionRepository(database);
        if (version == 4)
        {
            Assert.Empty(await repository.GetAllAsync());
        }
        else
        {
            var migrated = opinion with
            {
                DesignFileName = version == 5 ? "" : opinion.DesignFileName,
                ReviewDate = opinion.CreatedAt.Date
            };
            Assert.Equal(migrated, Assert.Single(await repository.GetAllAsync()));
            Assert.Equal("2026-12-01", await ScalarAsync(database, "SELECT ReviewDate FROM ReviewOpinions"));
        }

        await repository.UpsertAsync(opinion);
        await database.InitializeAsync();
        Assert.Equal(opinion, Assert.Single(await repository.GetAllAsync()));
    }

    [Fact]
    public async Task Current_backup_snapshot_contains_multiline_opinions()
    {
        var database = await CreateDatabaseAsync();
        var opinion = CreateOpinion();
        await new ReviewOpinionRepository(database).UpsertAsync(opinion);
        var staged = await CopySnapshotAsync(database, "staged.db");
        await BackupService.PrepareDatabaseForRestoreAsync(staged.DatabasePath);
        Assert.Equal(opinion, Assert.Single(await new ReviewOpinionRepository(staged).GetAllAsync()));
    }

    [Theory]
    [InlineData("DROP TABLE ReviewOpinions")]
    [InlineData("ALTER TABLE ReviewOpinions DROP COLUMN Content")]
    [InlineData("ALTER TABLE ReviewOpinions DROP COLUMN DesignFileName")]
    [InlineData("ALTER TABLE ReviewOpinions DROP COLUMN ReviewDate")]
    [InlineData("ALTER TABLE ReviewOpinions DROP COLUMN DesignFileName; PRAGMA user_version = 6")]
    [InlineData("DROP TABLE ReviewOpinions; PRAGMA user_version = 5")]
    [InlineData("ALTER TABLE ReviewOpinions DROP COLUMN Content; PRAGMA user_version = 5")]
    [InlineData("DROP TABLE ReviewOpinions; DROP TABLE WorkHourEntries; PRAGMA user_version = 4")]
    [InlineData("DROP TABLE ReviewOpinions; ALTER TABLE Tasks DROP COLUMN Title; PRAGMA user_version = 4")]
    [InlineData("PRAGMA user_version = 3")]
    [InlineData("PRAGMA user_version = 8")]
    public async Task Restore_rejects_incomplete_or_unsupported_databases_before_migration(string mutation)
    {
        var database = await CreateDatabaseAsync();
        await ExecuteAsync(database, mutation);
        var staged = await CopySnapshotAsync(database, "staged.db");
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.PrepareDatabaseForRestoreAsync(staged.DatabasePath));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static ReviewOpinion CreateOpinion()
    {
        var created = new DateTime(2026, 12, 1, 10, 15, 0);
        return new ReviewOpinion(Guid.NewGuid(), "P-001", "管道", "校核", "复查 'A' 线。\r\n核对管径。",
            created, created.AddDays(1), "管道布置图 'A'.dwg")
        {
            ReviewDate = created.Date.AddDays(-1)
        };
    }

    private async Task<DatabaseService> CreateDatabaseAsync()
    {
        var database = new DatabaseService(Path.Combine(_root, "Kanban41.db"));
        await database.InitializeAsync();
        return database;
    }

    private async Task<DatabaseService> CopySnapshotAsync(DatabaseService source, string name)
    {
        await source.CheckpointAsync();
        var path = Path.Combine(_root, name);
        File.Copy(source.DatabasePath, path);
        return new DatabaseService(path);
    }

    private static async Task ExecuteAsync(DatabaseService database, string sql)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<object?> ScalarAsync(DatabaseService database, string sql)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
