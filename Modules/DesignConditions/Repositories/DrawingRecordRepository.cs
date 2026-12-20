using System.IO;
using KanbanForOne.Modules.DesignConditions.Data;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Services;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Modules.DesignConditions.Repositories;

public sealed class DrawingRecordRepository(DesignConditionDatabaseService database)
{
    public async Task<IReadOnlyList<DrawingRecord>> GetAllAsync()
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        return DrawingRecordData.Read(connection, DesignConditionDatabaseService.CurrentSchemaVersion).ToArray();
    }

    public async Task SaveAsync(DrawingRecord record)
    {
        if (record.Id == Guid.Empty) throw new ArgumentException("图纸量记录编号不能为空。", nameof(record));
        if (!record.TryValidate(out var error)) throw new ArgumentException(error, nameof(record));

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO DrawingRecords (Id, Year, ProjectNumber, Discipline, Responsibility, CreatedAt, UpdatedAt)
            VALUES ($id, $year, $project, $discipline, $responsibility, $createdAt, $updatedAt)
            ON CONFLICT(Id) DO UPDATE SET
                Year = excluded.Year, ProjectNumber = excluded.ProjectNumber, Discipline = excluded.Discipline,
                Responsibility = excluded.Responsibility, UpdatedAt = excluded.UpdatedAt;

            DELETE FROM DrawingRecordLines WHERE RecordId = $id;

            INSERT OR IGNORE INTO DesignConditionOptions (Id, OptionType, Value, SortOrder, CreatedAt)
            VALUES ($optionId, 'Discipline', $discipline, 1000, $updatedAt);
            """;
        command.Parameters.AddWithValue("$id", record.Id.ToString());
        command.Parameters.AddWithValue("$project", WorkHourValueConverter.NormalizeProjectNumber(record.ProjectNumber));
        command.Parameters.AddWithValue("$discipline", record.Discipline.Trim());
        command.Parameters.AddWithValue("$responsibility", record.Responsibility);
        command.Parameters.AddWithValue("$year", record.Year);
        command.Parameters.AddWithValue("$createdAt", SqliteMapper.DbDate(record.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", SqliteMapper.DbDate(record.UpdatedAt));
        command.Parameters.AddWithValue("$optionId", Guid.NewGuid().ToString());
        await command.ExecuteNonQueryAsync();
        await DrawingRecordData.InsertLinesAsync(connection, transaction, record);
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

    internal static void ValidateSnapshot(SqliteConnection connection, int schemaVersion)
    {
        using var command = connection.CreateCommand();
        command.CommandText = DesignConditionDatabaseService.DrawingSchemaSql(schemaVersion);
        if (Convert.ToInt32(command.ExecuteScalar()) != 1)
            throw new InvalidDataException("备份数据库的图纸量记录表结构不完整。");
        if (schemaVersion >= 7)
        {
            command.CommandText = "PRAGMA foreign_key_check(DrawingRecordLines)";
            if (command.ExecuteScalar() is not null)
                throw new InvalidDataException("备份数据库含有无所属记录的图纸明细。");
        }

        try
        {
            // 完整读取每条记录和明细，避免恢复后才发现残缺的数据。
            foreach (var _ in DrawingRecordData.Read(connection, schemaVersion)) { }
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("备份数据库的图纸量记录时间无效。", ex);
        }
    }
}
