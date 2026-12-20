using System.IO;
using KanbanForOne.Modules.DesignConditions.Data;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Services;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Modules.DesignConditions.Repositories;

public sealed class DrawingRecordRepository(DesignConditionDatabaseService database)
{
    private const string SelectSql = """
        SELECT Id, ProjectNumber, Discipline, Responsibility, DrawingSizes, DrawingCounts, CreatedAt, UpdatedAt
        FROM DrawingRecords
        """;

    public async Task<IReadOnlyList<DrawingRecord>> GetAllAsync()
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = SelectSql + " ORDER BY UpdatedAt DESC, Id";
        await using var reader = await command.ExecuteReaderAsync();
        var records = new List<DrawingRecord>();
        while (await reader.ReadAsync()) records.Add(ReadRecord(reader));
        return records;
    }

    public async Task SaveAsync(DrawingRecord record)
    {
        if (record.Id == Guid.Empty) throw new ArgumentException("图纸量记录编号不能为空。", nameof(record));
        if (!record.TryValidate(out var storage, out var error)) throw new ArgumentException(error, nameof(record));

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO DrawingRecords (Id, ProjectNumber, Discipline, Responsibility, DrawingSizes, DrawingCounts, CreatedAt, UpdatedAt)
            VALUES ($id, $project, $discipline, $responsibility, $sizes, $counts, $createdAt, $updatedAt)
            ON CONFLICT(Id) DO UPDATE SET
                ProjectNumber = excluded.ProjectNumber, Discipline = excluded.Discipline,
                Responsibility = excluded.Responsibility, DrawingSizes = excluded.DrawingSizes,
                DrawingCounts = excluded.DrawingCounts, UpdatedAt = excluded.UpdatedAt;

            INSERT OR IGNORE INTO DesignConditionOptions (Id, OptionType, Value, SortOrder, CreatedAt)
            VALUES ($optionId, 'Discipline', $discipline, 1000, $updatedAt);
            """;
        command.Parameters.AddWithValue("$id", record.Id.ToString());
        command.Parameters.AddWithValue("$project", WorkHourValueConverter.NormalizeProjectNumber(record.ProjectNumber));
        command.Parameters.AddWithValue("$discipline", record.Discipline.Trim());
        command.Parameters.AddWithValue("$responsibility", record.Responsibility);
        command.Parameters.AddWithValue("$sizes", storage.DrawingSizes);
        command.Parameters.AddWithValue("$counts", storage.DrawingCounts);
        command.Parameters.AddWithValue("$createdAt", SqliteMapper.DbDate(record.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", SqliteMapper.DbDate(record.UpdatedAt));
        command.Parameters.AddWithValue("$optionId", Guid.NewGuid().ToString());
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task DeleteAsync(Guid id)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM DrawingRecords WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id.ToString());
        await command.ExecuteNonQueryAsync();
    }

    internal static void ValidateSnapshot(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = DesignConditionDatabaseService.DrawingRecordSchemaSql;
        if (Convert.ToInt32(command.ExecuteScalar()) != 1)
            throw new InvalidDataException("备份数据库的图纸量记录表结构不完整。");

        // 与实际加载共用校验逻辑，在替换本机数据前拦截无法读取的记录。
        command.CommandText = SelectSql;
        using var reader = command.ExecuteReader();
        try
        {
            while (reader.Read()) ReadRecord(reader);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("备份数据库的图纸量记录时间无效。", ex);
        }
    }

    private static DrawingRecord ReadRecord(SqliteDataReader reader)
    {
        if (!Guid.TryParse(reader.GetString(0), out var id) || id == Guid.Empty)
            throw new InvalidDataException("图纸量记录编号无效。");
        if (!DesignConditionDrawingCodec.TryParse(reader.GetString(4), reader.GetString(5), out var specs, out var error))
            throw new InvalidDataException($"图纸量记录 {id} 无效：{error}");
        var record = new DrawingRecord
        {
            Id = id,
            ProjectNumber = reader.GetString(1),
            Discipline = reader.GetString(2),
            Responsibility = reader.GetString(3),
            DrawingSpecifications = specs,
            CreatedAt = SqliteMapper.ReadDate(reader, 6),
            UpdatedAt = SqliteMapper.ReadDate(reader, 7)
        };
        if (!record.TryValidate(out _, out error)) throw new InvalidDataException($"图纸量记录 {id} 无效：{error}");
        return record;
    }
}
