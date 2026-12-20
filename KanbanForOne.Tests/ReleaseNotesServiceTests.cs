using KanbanForOne.Services;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Tests;

public sealed class ReleaseNotesServiceTests
{
    [Fact]
    public void Parse_creates_release_entries_from_pipe_and_semicolon_text()
    {
        const string source = "v0.3.3|2026-06-17|增加超期未完成检查；新增超期未完成筛选入口；卡片显示超期标注";

        var entries = ReleaseNotesService.Parse(source);

        var entry = Assert.Single(entries);
        Assert.Equal("v0.3.3", entry.Version);
        Assert.Equal("2026-06-17", entry.Date);
        Assert.Equal(
            ["增加超期未完成检查", "新增超期未完成筛选入口", "卡片显示超期标注"],
            entry.Items);
    }

    [Fact]
    public void FromAssembly_reads_release_notes_from_project_metadata()
    {
        var assembly = typeof(MainWindowViewModel).Assembly;
        var history = ReleaseNotesService.FromAssembly(assembly);
        Assert.Equal($"v{assembly.GetName().Version}", history[0].Version);
        Assert.Equal("2026-12-19", history[0].Date);
        Assert.Contains(history[0].Items, item => item.Contains("修复选择配色后卡片颜色丢失问题"));
        Assert.Equal("v0.6.0.0", history[1].Version);
        Assert.Equal("2026-12-18", history[1].Date);
        Assert.Contains(history[1].Items, item => item.Contains("六套配色"));
        Assert.Contains(history[1].Items, item => item.Contains("设计文件名称"));
        IReadOnlyList<ReleaseNoteEntry> releases = history.Skip(2).ToArray();

        Assert.Equal(15, releases.Count);
        Assert.Equal("v0.5.2.2", releases[0].Version);
        Assert.Equal("2026-10-16", releases[0].Date);
        Assert.Equal("修复日历显示已完成项问题", Assert.Single(releases[0].Items));
        Assert.Equal("v0.5.2.1", releases[1].Version);
        Assert.Equal("2026-10-02", releases[1].Date);
        Assert.Contains(releases[1].Items, item => item.Contains("提出与接受两个 Tab"));
        Assert.Contains(releases[1].Items, item => item.Contains("数据库升级至 V4"));
        Assert.Contains(releases[1].Items, item => item.Contains("备份清单与数据库版本不一致"));
        Assert.Equal("v0.5.2", releases[2].Version);
        Assert.Equal("2026-09-24", releases[2].Date);
        Assert.Equal("新增卡片折叠效果，新增暗色模式UI", Assert.Single(releases[2].Items));
        Assert.Equal("v0.5.1", releases[3].Version);
        Assert.Equal("2026-09-22", releases[3].Date);
        Assert.Equal("优化了UI", Assert.Single(releases[3].Items));

        IReadOnlyList<ReleaseNoteEntry> entries = releases.Skip(4).ToArray();

        Assert.Equal(11, entries.Count);
        Assert.Equal("V0.5.0.5", entries[0].Version);
        Assert.Equal("2026-08-27", entries[0].Date);
        Assert.Contains(entries[0].Items, item => item.Contains("重构对话框、文件选择与剪贴板为接口并抽取附件事务编排"));
        Assert.Contains(entries[0].Items, item => item.Contains("修复设计条件加载在数据整体恢复时的版本竞态"));
        Assert.Equal("V0.5.0.4", entries[1].Version);
        Assert.Equal("2026-08-27", entries[1].Date);
        Assert.Contains(entries[1].Items, item => item.Contains("优化了输出excel表格中的数据内容及格式"));
        Assert.Equal("V0.5.0.3", entries[2].Version);
        Assert.Equal("2026-08-26", entries[2].Date);
        Assert.Contains(entries[2].Items, item => item.Contains("多种图幅"));
        Assert.Equal("V0.5.0.2", entries[3].Version);
        Assert.Contains(entries[3].Items, item => item.Contains("略微优化归档部分UI"));
        Assert.Equal("V0.5.0.1", entries[4].Version);
        Assert.Contains(entries[4].Items, item => item.Contains("修复可以启动多个进程的问题"));
        Assert.Equal("V0.5.0", entries[5].Version);
        Assert.Equal("2026-08-19", entries[5].Date);
        Assert.Contains(entries[5].Items, item => item.Contains("新增设计条件归档模块"));
        Assert.Equal("V0.4.3", entries[6].Version);
        Assert.Equal("2026-08-01", entries[6].Date);
        Assert.Contains(entries[6].Items, item => item.Contains("归档页 UI 重做"));
        Assert.Contains(entries[6].Items, item => item.Contains("人工时汇总页 UI 美化"));
        Assert.Equal("V0.4.2", entries[7].Version);
        Assert.Contains(entries[7].Items, item => item.Contains("新增按项目、专业、工作内容的组合筛选"));
        Assert.Equal("V0.4.1", entries[8].Version);
        Assert.Contains(entries[8].Items, item => item.Contains("设置页更新日志最高占窗体高度的 60%"));
        Assert.Equal("V0.4", entries[9].Version);
        Assert.Contains(entries[9].Items, item => item.Contains("新增人工时汇总页面"));
        Assert.Equal("v0.3.3", entries[10].Version);
        Assert.Contains(entries[10].Items, item => item.Contains("新增超期未完成筛选入口"));
    }
}
