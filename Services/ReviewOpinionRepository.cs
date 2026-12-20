using System.Globalization;
using KanbanForOne.Models;

namespace KanbanForOne.Services;

public sealed class ReviewOpinionRepository(DatabaseService database)
{
    public async Task<IReadOnlyList<ReviewOpinion>> GetAllAsync()
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Id, ProjectNumber, Discipline, Role, Content, CreatedAt, UpdatedAt, DesignFileName, ReviewDate
            FROM ReviewOpinions
            ORDER BY UpdatedAt DESC, Id
            """;

        var opinions = new List<ReviewOpinion>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            opinions.Add(new ReviewOpinion(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                SqliteMapper.ReadDate(reader, 5),
                SqliteMapper.ReadDate(reader, 6),
                reader.GetString(7))
            {
                ReviewDate = DateTime.ParseExact(reader.GetString(8), "yyyy-MM-dd", CultureInfo.InvariantCulture)
            });
        }

        return opinions;
    }

    public async Task UpsertAsync(ReviewOpinion opinion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(opinion.ProjectNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(opinion.Discipline);
        ArgumentException.ThrowIfNullOrWhiteSpace(opinion.Content);
        if (opinion.Role is not ("校核" or "审核"))
        {
            throw new ArgumentException("职责请选择校核或审核。", nameof(opinion));
        }

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO ReviewOpinions (Id, ProjectNumber, Discipline, Role, Content, CreatedAt, UpdatedAt, DesignFileName, ReviewDate)
            VALUES ($id, $projectNumber, $discipline, $role, $content, $createdAt, $updatedAt, $designFileName, $reviewDate)
            ON CONFLICT(Id) DO UPDATE SET
                ProjectNumber = excluded.ProjectNumber,
                Discipline = excluded.Discipline,
                Role = excluded.Role,
                Content = excluded.Content,
                DesignFileName = excluded.DesignFileName,
                ReviewDate = excluded.ReviewDate,
                UpdatedAt = excluded.UpdatedAt
            """;
        command.Parameters.AddWithValue("$id", opinion.Id.ToString());
        command.Parameters.AddWithValue("$projectNumber", opinion.ProjectNumber);
        command.Parameters.AddWithValue("$discipline", opinion.Discipline);
        command.Parameters.AddWithValue("$role", opinion.Role);
        command.Parameters.AddWithValue("$content", opinion.Content);
        command.Parameters.AddWithValue("$designFileName", ReviewOpinion.NormalizeDesignFileName(opinion.DesignFileName));
        command.Parameters.AddWithValue("$reviewDate", opinion.ReviewDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$createdAt", SqliteMapper.DbDate(opinion.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", SqliteMapper.DbDate(opinion.UpdatedAt));
        await command.ExecuteNonQueryAsync();
    }

    public async Task DeleteAsync(Guid id)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ReviewOpinions WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id.ToString());
        await command.ExecuteNonQueryAsync();
    }
}
