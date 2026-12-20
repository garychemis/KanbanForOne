using KanbanForOne.Models;
using KanbanForOne.Services;

namespace KanbanForOne.ViewModels;

/// <summary>日历和人工时汇总共用的录入、校验和保存流程。</summary>
public sealed class WorkHourEntryEditor(
    WorkHourRepository repository,
    WorkHourOptionsViewModel options,
    NotificationService notifications,
    IDialogService dialogs)
{
    /// <summary>只有保存或删除成功后才返回结果，供调用方刷新数据。</summary>
    public async Task<WorkHourEntryDialogResult?> ShowAsync(
        WorkHourEntry? entry, DateTime defaultDate, bool startInEditMode = false)
    {
        var result = dialogs.EditWorkHourEntry(
            entry, defaultDate, options.WorkDisciplines, options.WorkActivities, startInEditMode);

        if (result?.Action == WorkHourDialogAction.Delete)
        {
            await repository.DeleteAsync(result.Id);
            notifications.Notify("已删除人工时记录");
            return result;
        }

        if (result?.Action != WorkHourDialogAction.Save) return null;

        var otherUnits = await repository.GetTotalUnitsByDateAsync(result.WorkDate, entry?.Id);
        if (otherUnits + result.HourUnits > WorkHourValueConverter.MaximumEntryUnits &&
            !dialogs.Confirm(
                "当天工时超过 24 小时",
                $"保存后 {result.WorkDate:yyyy/M/d} 的总工时将超过 24 小时，是否继续？",
                "继续保存"))
        {
            notifications.Notify("已取消保存人工时");
            return null;
        }

        var savedEntry = new WorkHourEntry
        {
            Id = result.Id,
            WorkDate = result.WorkDate,
            ProjectNumber = WorkHourValueConverter.NormalizeProjectNumber(result.ProjectNumber),
            Discipline = result.Discipline.Trim(),
            WorkActivity = result.WorkActivity.Trim(),
            HourUnits = result.HourUnits,
            Remark = result.Remark.Trim(),
            CreatedAt = result.CreatedAt,
            UpdatedAt = DateTime.Now
        };

        await options.AddOptionsFromEntryAsync(savedEntry.Discipline, savedEntry.WorkActivity);
        await repository.UpsertAsync(savedEntry);
        notifications.Notify(entry is null ? "已添加人工时" : "已保存人工时");
        return result;
    }
}
