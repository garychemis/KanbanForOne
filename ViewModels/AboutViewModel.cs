using System.Reflection;
using KanbanForOne.Services;

namespace KanbanForOne.ViewModels;

/// <summary>
/// 关于页展示应用信息、联系邮箱和版本日志。
/// </summary>
public sealed class AboutViewModel
{
    private static readonly Assembly AppAssembly = typeof(AboutViewModel).Assembly;

    public string AppVersion => AppAssembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion
        ?? AppAssembly.GetName().Version?.ToString()
        ?? string.Empty;

    public string CopyrightText => AppAssembly
        .GetCustomAttribute<AssemblyCopyrightAttribute>()?
        .Copyright
        ?? string.Empty;

    public string ContactEmail => "pipingcalculator@163.com";

    public IReadOnlyList<ReleaseNoteEntry> ReleaseNotes => ReleaseNotesService.FromAssembly(AppAssembly);
}
