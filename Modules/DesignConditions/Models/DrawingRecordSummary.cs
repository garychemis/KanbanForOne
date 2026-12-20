namespace KanbanForOne.Modules.DesignConditions.Models;

public sealed record DrawingRecordSummary(
    int Year,
    string ProjectNumber,
    string Discipline,
    string Responsibility,
    int RecordCount,
    long DrawingCount,
    decimal FoldedA1,
    string DrawingSummary);
