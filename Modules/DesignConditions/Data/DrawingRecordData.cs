using System.Globalization;
using System.IO;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Services;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Modules.DesignConditions.Data;

// 实际加载、旧库迁移和备份校验共用同一套图纸解析规则。
internal static class DrawingRecordData
{
    internal const string CreatedYearSql = "CAST(substr(CreatedAt, 1, 4) AS INTEGER)";

    public static IEnumerable<DrawingRecord> Read(SqliteConnection connection, int version, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = version switch
        {
            5 => $"""
                SELECT Id, {CreatedYearSql}, ProjectNumber, Discipline, Responsibility, CreatedAt, UpdatedAt,
                       DrawingSizes, DrawingCounts, '', NULL, NULL FROM DrawingRecords
                """,
            6 => """
                SELECT Id, Year, ProjectNumber, Discipline, Responsibility, CreatedAt, UpdatedAt,
                       DrawingSizes, DrawingCounts, DrawingName, SignedDate, IssueDate FROM DrawingRecords
                """,
            _ => """
                SELECT r.Id, r.Year, r.ProjectNumber, r.Discipline, r.Responsibility, r.CreatedAt, r.UpdatedAt,
                       l.SortOrder, l.DrawingSize, l.DrawingCount, l.DrawingName, l.SignedDate, l.IssueDate
                FROM DrawingRecords r LEFT JOIN DrawingRecordLines l ON l.RecordId = r.Id
                ORDER BY r.UpdatedAt DESC, r.Id, l.SortOrder
                """
        };
        using var reader = command.ExecuteReader();
        var hasRecord = reader.Read();
        while (hasRecord)
        {
            var key = reader.GetString(0);
            if (!Guid.TryParse(key, out var id) || id == Guid.Empty)
                throw new InvalidDataException("图纸量记录编号无效。");
            if (reader.GetValue(1) is not long year || year is < 1 or > 9999)
                throw new InvalidDataException($"图纸量记录 {id} 年份无效。");
            var lines = new List<DrawingRecordLine>();
            var record = new DrawingRecord
            {
                Id = id,
                Year = (int)year,
                ProjectNumber = reader.GetString(2),
                Discipline = reader.GetString(3),
                Responsibility = reader.GetString(4),
                CreatedAt = SqliteMapper.ReadDate(reader, 5),
                UpdatedAt = SqliteMapper.ReadDate(reader, 6),
                DrawingSpecifications = lines
            };

            if (version < 7)
            {
                if (!DesignConditionDrawingCodec.TryParse(reader.GetString(7), reader.GetString(8), out var sizes, out var problem))
                    throw new InvalidDataException($"图纸量记录 {id} 无效：{problem}");
                var name = reader.GetString(9);
                var signed = ReadDay(reader, 10);
                var issued = ReadDay(reader, 11);
                foreach (var size in sizes)
                    lines.Add(new DrawingRecordLine(size.DrawingSize, size.DrawingCount, name, signed, issued));
                hasRecord = reader.Read();
            }
            else
            {
                do
                {
                    if (reader.GetValue(7) is not long order || order != lines.Count)
                        throw new InvalidDataException($"图纸量记录 {id} 缺少明细或行号不连续。");
                    if (reader.GetValue(9) is not long count || count is < 1 or > int.MaxValue)
                        throw new InvalidDataException($"图纸量记录 {id} 的图纸张数无效。");
                    lines.Add(new DrawingRecordLine(reader.GetString(8), (int)count, reader.GetString(10),
                        ReadDay(reader, 11), ReadDay(reader, 12)));
                    hasRecord = reader.Read();
                } while (hasRecord && reader.GetString(0) == key);
            }
            if (!record.TryValidate(out var error)) throw new InvalidDataException($"图纸量记录 {id} 无效：{error}");
            yield return record;
        }
    }

    public static async Task InsertLinesAsync(SqliteConnection connection, SqliteTransaction transaction, DrawingRecord record)
    {
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO DrawingRecordLines (RecordId, SortOrder, DrawingName, DrawingSize, DrawingCount, SignedDate, IssueDate)
            VALUES ($id, $order, $name, $size, $count, $signed, $issued)
            """;
        insert.Parameters.AddWithValue("$id", record.Id.ToString());
        var order = insert.Parameters.Add("$order", SqliteType.Integer);
        var name = insert.Parameters.Add("$name", SqliteType.Text);
        var size = insert.Parameters.Add("$size", SqliteType.Text);
        var count = insert.Parameters.Add("$count", SqliteType.Integer);
        var signed = insert.Parameters.Add("$signed", SqliteType.Text);
        var issued = insert.Parameters.Add("$issued", SqliteType.Text);
        for (var i = 0; i < record.DrawingSpecifications.Count; i++)
        {
            var line = record.DrawingSpecifications[i];
            order.Value = i;
            name.Value = line.DrawingName.Trim();
            size.Value = line.DrawingSize.Trim();
            count.Value = line.DrawingCount;
            signed.Value = DbDay(line.SignedDate);
            issued.Value = DbDay(line.IssueDate);
            await insert.ExecuteNonQueryAsync();
        }
    }

    private static object DbDay(DateTime? date) =>
        date is { } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value;

    private static DateTime? ReadDay(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : DateTime.ParseExact(reader.GetString(index), "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
