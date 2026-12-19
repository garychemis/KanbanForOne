using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

public sealed class DesignConditionEditorViewModel : ObservableObject
{
    private string _projectNumber = string.Empty;
    private string _issuingDiscipline = string.Empty;
    private string _receivingDiscipline = string.Empty;
    private string _receiver = string.Empty;
    private DateTime? _issuedDate = DateTime.Today;
    private DateTime? _receivedDate;
    private string _conditionName = string.Empty;
    private string _revision = string.Empty;
    private string _validationMessage = string.Empty;
    private readonly List<string> _unknownDrawingSizes = [];

    public DesignConditionEditorViewModel(
        DesignConditionEntry? source,
        DateTime defaultIssuedDate,
        IReadOnlyList<string> disciplines,
        IReadOnlyList<string> receivers,
        DesignConditionArchiveKind archiveKind = DesignConditionArchiveKind.Issued)
    {
        Source = source;
        ArchiveKind = source?.ArchiveKind ?? archiveKind;
        Disciplines = disciplines;
        Receivers = receivers;
        AttachFilesCommand = new RelayCommand(AttachDroppedFiles);
        AddDrawingRowCommand = new RelayCommand(() => AddDrawingRow());
        RemoveDrawingRowCommand = new RelayCommand(RemoveDrawingRow);
        DrawingRows.CollectionChanged += OnDrawingRowsChanged;
        if (source is null)
        {
            _issuedDate = defaultIssuedDate.Date;
            _receivedDate = IsReceived ? defaultIssuedDate.Date : null;
            Id = Guid.NewGuid();
            CreatedAt = DateTime.Now;
            DrawingRows.Add(new DesignConditionDrawingRow());
        }
        else
        {
            Id = source.Id;
            CreatedAt = source.CreatedAt;
            _projectNumber = source.ProjectNumber;
            _issuingDiscipline = source.IssuingDiscipline;
            _receivingDiscipline = source.ReceivingDiscipline;
            _receiver = source.Receiver;
            _issuedDate = source.IssuedDate;
            _receivedDate = source.ReceivedDate;
            _conditionName = source.ConditionName;
            _revision = source.Revision;
            LoadDrawingRows(source);
            foreach (var attachment in source.Attachments)
            {
                Attachments.Add(attachment);
            }
            if (_unknownDrawingSizes.Count > 0)
            {
                ValidationMessage = $"记录“{ConditionName}”包含无法计算折 A1 的历史图幅：{string.Join("、", _unknownDrawingSizes.Distinct(StringComparer.OrdinalIgnoreCase))}。请重新选择固定图幅后保存。";
            }
        }
        RefreshDrawingStatistics();
    }

    public DesignConditionEntry? Source { get; }
    public DesignConditionArchiveKind ArchiveKind { get; }
    public bool IsReceived => ArchiveKind == DesignConditionArchiveKind.Received;
    public string ArchiveKindDisplay => IsReceived ? "接受条件" : "提出条件";
    public string EditorTitle => $"{(Source is null ? "新增" : "编辑")}{ArchiveKindDisplay}";
    public string DateLabel => IsReceived ? "接受日期" : "提出日期";
    public string ReceiverLabel => IsReceived ? "条件提出人" : "接收人";
    public string EditorDescription => IsReceived
        ? "记录接受的设计条件、提出日期与接受日期，并归档图纸及附件。"
        : "记录提出的设计条件、专业流向，并归档图纸及附件。";
    public Guid Id { get; }
    public DateTime CreatedAt { get; }
    public IReadOnlyList<string> Disciplines { get; }
    public IReadOnlyList<string> Receivers { get; }
    public IReadOnlyList<string> DrawingSizes { get; } = DesignConditionDrawingSizeCatalog.Names;
    public ObservableCollection<DesignConditionDrawingRow> DrawingRows { get; } = new();
    public ObservableCollection<DesignConditionAttachment> Attachments { get; } = new();
    public ObservableCollection<DesignConditionAttachment> DeletedAttachments { get; } = new();
    public ObservableCollection<string> PendingFilePaths { get; } = new();
    public RelayCommand AttachFilesCommand { get; }
    public RelayCommand AddDrawingRowCommand { get; }
    public RelayCommand RemoveDrawingRowCommand { get; }

    public string ProjectNumber { get => _projectNumber; set => SetProperty(ref _projectNumber, value); }
    public string IssuingDiscipline { get => _issuingDiscipline; set => SetProperty(ref _issuingDiscipline, value); }
    public string ReceivingDiscipline { get => _receivingDiscipline; set => SetProperty(ref _receivingDiscipline, value); }
    public string Receiver { get => _receiver; set => SetProperty(ref _receiver, value); }
    public DateTime? IssuedDate { get => _issuedDate; set => SetProperty(ref _issuedDate, value?.Date); }
    public DateTime? ReceivedDate { get => _receivedDate; set => SetProperty(ref _receivedDate, value?.Date); }
    public string ConditionName { get => _conditionName; set => SetProperty(ref _conditionName, value); }
    public string Revision { get => _revision; set => SetProperty(ref _revision, value); }
    public int DrawingSpecificationCount => DrawingRows.Count(item => !string.IsNullOrWhiteSpace(item.DrawingSize));
    public int TotalDrawingCount
    {
        get
        {
            long total = 0;
            foreach (var row in DrawingRows)
            {
                if (!int.TryParse(row.DrawingCountText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0) continue;
                total += count;
                if (total > int.MaxValue) return int.MaxValue;
            }
            return (int)total;
        }
    }
    public string ValidationMessage { get => _validationMessage; private set { if (SetProperty(ref _validationMessage, value)) OnPropertyChanged(nameof(HasValidationMessage)); } }
    public bool HasValidationMessage => ValidationMessage.Length > 0;

    public DesignConditionDrawingRow AddDrawingRow()
    {
        var existingBlank = DrawingRows.LastOrDefault(item => string.IsNullOrWhiteSpace(item.DrawingSize));
        if (existingBlank is not null) return existingBlank;
        var row = new DesignConditionDrawingRow();
        DrawingRows.Add(row);
        return row;
    }

    public void AddPendingFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths.Where(File.Exists))
        {
            if (!PendingFilePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                PendingFilePaths.Add(path);
            }
        }
    }

    private void AttachDroppedFiles(object? parameter)
    {
        if (parameter is FileDropPayload payload && ReferenceEquals(payload.Owner, this))
        {
            AddPendingFiles(payload.FilePaths);
        }
    }

    public void RemovePendingFile(string path) => PendingFilePaths.Remove(path);

    public void ShowOperationError(string message)
    {
        ValidationMessage = message;
    }

    public void RemoveAttachment(DesignConditionAttachment attachment)
    {
        if (Attachments.Remove(attachment))
        {
            DeletedAttachments.Add(attachment);
        }
    }

    public bool TryBuild(out DesignConditionEntry entry)
    {
        entry = new DesignConditionEntry();
        var project = NormalizeProject(ProjectNumber);
        if (project.Length == 0) return Fail("请输入项目。", out entry);
        if (string.IsNullOrWhiteSpace(IssuingDiscipline)) return Fail("请输入提出专业。", out entry);
        if (string.IsNullOrWhiteSpace(ReceivingDiscipline)) return Fail("请输入接收专业。", out entry);
        if (string.IsNullOrWhiteSpace(Receiver)) return Fail($"请输入{ReceiverLabel}。", out entry);
        if (IssuedDate is null) return Fail("请选择提出日期。", out entry);
        if (IsReceived && ReceivedDate is null) return Fail("请选择接受日期。", out entry);
        if (string.IsNullOrWhiteSpace(ConditionName)) return Fail("请输入条件名称。", out entry);
        if (!TryBuildDrawings(out var drawingStorage, out var drawingError)) return Fail(drawingError, out entry);

        ValidationMessage = string.Empty;
        entry = new DesignConditionEntry
        {
            Id = Id,
            ArchiveKind = ArchiveKind,
            ProjectNumber = project,
            IssuingDiscipline = IssuingDiscipline.Trim(),
            ReceivingDiscipline = ReceivingDiscipline.Trim(),
            Receiver = Receiver.Trim(),
            IssuedDate = IssuedDate.Value,
            ReceivedDate = IsReceived ? ReceivedDate : null,
            ConditionName = ConditionName.Trim(),
            Revision = Revision.Trim(),
            DrawingSize = drawingStorage.DrawingSizes,
            DrawingCounts = drawingStorage.DrawingCounts,
            DrawingCount = drawingStorage.TotalDrawingCount,
            CreatedAt = CreatedAt,
            UpdatedAt = DateTime.Now
        };
        foreach (var attachment in Attachments)
        {
            entry.Attachments.Add(attachment);
        }
        return true;
    }

    private bool TryBuildDrawings(out DesignConditionDrawingStorage storage, out string errorMessage)
    {
        storage = new DesignConditionDrawingStorage(string.Empty, string.Empty, 0);
        var rows = DrawingRows.Where(item =>
            !string.IsNullOrWhiteSpace(item.DrawingSize) || !string.IsNullOrWhiteSpace(item.DrawingCountText)).ToArray();
        if (rows.Length == 0)
        {
            errorMessage = "请至少添加一种图幅。";
            return false;
        }

        var specifications = new List<DesignConditionDrawingSpec>(rows.Length);
        for (var index = 0; index < rows.Length; index++)
        {
            var size = rows[index].DrawingSize.Trim();
            if (size.Length == 0)
            {
                errorMessage = $"第 {index + 1} 行：条件图幅不能为空。";
                return false;
            }
            if (size.Contains(DesignConditionDrawingCodec.Separator))
            {
                errorMessage = $"第 {index + 1} 行：自定义图幅不能包含半角竖线 |。";
                return false;
            }
            if (!DesignConditionDrawingSizeCatalog.TryGetDefinition(size, out var definition))
            {
                errorMessage = $"第 {index + 1} 行：请选择固定图幅。";
                return false;
            }
            if (!int.TryParse(rows[index].DrawingCountText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0)
            {
                errorMessage = $"第 {index + 1} 行：条件数量必须是大于 0 的整数。";
                return false;
            }
            specifications.Add(new DesignConditionDrawingSpec(definition.Name, count));
        }

        if (!DesignConditionDrawingCodec.TrySerialize(specifications, out storage, out errorMessage))
        {
            return false;
        }
        return true;
    }

    private void RemoveDrawingRow(object? parameter)
    {
        if (parameter is not DesignConditionDrawingRow row || !DrawingRows.Remove(row)) return;
        if (DrawingRows.Count == 0) DrawingRows.Add(new DesignConditionDrawingRow());
    }

    private void LoadDrawingRows(DesignConditionEntry source)
    {
        if (source.DrawingSpecifications.Count > 0)
        {
            foreach (var item in source.DrawingSpecifications)
            {
                DrawingRows.Add(new DesignConditionDrawingRow(
                    GetEditableDrawingSize(item.DrawingSize),
                    item.DrawingCount.ToString(CultureInfo.InvariantCulture)));
            }
            return;
        }

        var sizes = source.DrawingSize.Split(DesignConditionDrawingCodec.Separator, StringSplitOptions.None);
        var counts = source.EffectiveDrawingCounts.Split(DesignConditionDrawingCodec.Separator, StringSplitOptions.None);
        var rowCount = Math.Max(sizes.Length, counts.Length);
        for (var index = 0; index < rowCount; index++)
        {
            DrawingRows.Add(new DesignConditionDrawingRow(
                index < sizes.Length ? GetEditableDrawingSize(sizes[index]) : string.Empty,
                index < counts.Length ? counts[index] : string.Empty));
        }
        if (DrawingRows.Count == 0) DrawingRows.Add(new DesignConditionDrawingRow());
    }

    private string GetEditableDrawingSize(string drawingSize)
    {
        if (DesignConditionDrawingSizeCatalog.TryGetDefinition(drawingSize, out var definition))
        {
            return definition.Name;
        }

        var unknown = drawingSize.Trim();
        if (unknown.Length > 0)
        {
            _unknownDrawingSizes.Add(unknown);
        }
        return string.Empty;
    }

    private void OnDrawingRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (DesignConditionDrawingRow row in e.OldItems) row.PropertyChanged -= OnDrawingRowPropertyChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (DesignConditionDrawingRow row in e.NewItems) row.PropertyChanged += OnDrawingRowPropertyChanged;
        }
        RefreshDrawingStatistics();
    }

    private void OnDrawingRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshDrawingStatistics();
    }

    private void RefreshDrawingStatistics()
    {
        OnPropertyChanged(nameof(DrawingSpecificationCount));
        OnPropertyChanged(nameof(TotalDrawingCount));
    }

    private bool Fail(string message, out DesignConditionEntry entry)
    {
        ValidationMessage = message;
        entry = new DesignConditionEntry();
        return false;
    }

    public static string NormalizeProject(string value) => string.Concat(value.Where(ch => !char.IsWhiteSpace(ch))).ToUpperInvariant();
}
