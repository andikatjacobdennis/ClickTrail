using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Prism.Commands;
using Prism.Mvvm;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The tools of the screenshot editor.</summary>
public enum EditTool { Hide, Pixelate, Blur, Box, Ellipse, Arrow, Text, Number, Highlight, Crop, CloseUp }

/// <summary>
/// Screenshot enlargement / slide show with an image editor: hide (box, pixelate, blur), draw (box, ellipse, arrow,
/// text, numbers, highlight), crop and close-up. Only the current image is decoded (full resolution). Everything
/// drawn is kept in image pixels until Apply, and each addition can be undone one by one before that.
/// </summary>
public sealed class ScreenshotViewerViewModel : BindableBase
{
    private readonly IReadOnlyList<StepViewModel> _steps;
    private readonly Func<StepViewModel, IReadOnlyList<PixelRect>, Task<bool>>? _redact;
    private readonly Func<StepViewModel, ImageEdit, Task<bool>>? _edit;
    private readonly Func<StepViewModel, Task<bool>>? _revert;
    private readonly Func<StepViewModel, bool>? _canRevert;
    private readonly Stack<Action> _undo = new();
    private int _index;
    private BitmapSource? _image;
    private bool _isEditing;
    private bool _applying;
    private EditTool _tool = EditTool.Hide;
    private string _calloutText = "";
    private PixelRect? _crop;
    private CloseUp? _closeUp;

    public ScreenshotViewerViewModel(IReadOnlyList<StepViewModel> steps, StepViewModel start,
        Func<StepViewModel, IReadOnlyList<PixelRect>, Task<bool>>? redact = null, bool startRedacting = false,
        Func<StepViewModel, ImageEdit, Task<bool>>? edit = null, EditTool? startTool = null,
        Func<StepViewModel, Task<bool>>? revert = null, Func<StepViewModel, bool>? canRevert = null)
    {
        _steps = steps;
        _redact = redact;
        _edit = edit;
        _revert = revert;
        _canRevert = canRevert;
        _index = Math.Max(0, steps.ToList().FindIndex(s => ReferenceEquals(s, start)));
        PreviousCommand = new DelegateCommand(() => Index--, () => _index > 0 && !_isEditing);
        NextCommand = new DelegateCommand(() => Index++, () => _index < _steps.Count - 1 && !_isEditing);
        StartRedactionCommand = new DelegateCommand(() => Begin(EditTool.Hide), () => CanRedact && !_isEditing);
        StartEditCommand = new DelegateCommand(() => Begin(EditTool.Arrow), () => CanEdit && !_isEditing);
        SelectToolCommand = new DelegateCommand<object>(p => { if (ParseTool(p) is { } t) Tool = t; }, p => _isEditing && ParseTool(p) is { } t && IsToolAvailable(t));
        ApplyCommand = new DelegateCommand(() => _ = ApplyAsync(), () => _isEditing && HasPending && !_applying);
        UndoCommand = new DelegateCommand(UndoLast, () => _isEditing && _undo.Count > 0);
        CancelCommand = new DelegateCommand(() => IsEditing = false, () => _isEditing);
        CloseUpOfClickCommand = new DelegateCommand(AddCloseUpOfClick, () => _isEditing && CanEdit && ClickPoint is not null && _closeUp is null);
        RevertCommand = new DelegateCommand(() => _ = RevertAsync(), () => !_isEditing && !_applying && Current is { } c && _canRevert?.Invoke(c) == true);
        PendingMarks.CollectionChanged += (_, _) => Changed();
        Load();
        if (startTool is { } tool && CanEdit) Begin(tool);
        else if (startRedacting && CanRedact) Begin(EditTool.Hide);
    }

    public DelegateCommand PreviousCommand { get; }
    public DelegateCommand NextCommand { get; }
    public DelegateCommand StartRedactionCommand { get; }
    public DelegateCommand StartEditCommand { get; }
    public DelegateCommand<object> SelectToolCommand { get; }
    public DelegateCommand ApplyCommand { get; }
    public DelegateCommand UndoCommand { get; }
    public DelegateCommand CancelCommand { get; }
    public DelegateCommand CloseUpOfClickCommand { get; }
    public DelegateCommand RevertCommand { get; }
    // Names kept for the redaction-only flow.
    public DelegateCommand ApplyRedactionCommand => ApplyCommand;
    public DelegateCommand UndoRedactionCommand => UndoCommand;
    public DelegateCommand CancelRedactionCommand => CancelCommand;

    /// <summary>Marks waiting to be applied, in image pixels of the current screenshot.</summary>
    public ObservableCollection<ImageMark> PendingMarks { get; } = new();

    /// <summary>The pending black boxes (the redaction-only view of <see cref="PendingMarks"/>).</summary>
    public IReadOnlyList<PixelRect> PendingRedactions => PendingMarks.Where(m => m.Kind == MarkKind.Hide).Select(m => m.Area).ToList();

    public PixelRect? PendingCrop
    {
        get => _crop;
        private set { if (SetProperty(ref _crop, value)) Changed(); }
    }

    public CloseUp? PendingCloseUp
    {
        get => _closeUp;
        private set { if (SetProperty(ref _closeUp, value)) Changed(); }
    }

    public bool HasPending => PendingMarks.Count > 0 || _crop is not null || _closeUp is not null;

    /// <summary>Raised when anything pending changes (the view redraws its preview).</summary>
    public event EventHandler? PendingChanged;

    public int Index
    {
        get => _index;
        set
        {
            value = Math.Clamp(value, 0, Math.Max(0, _steps.Count - 1));
            if (!SetProperty(ref _index, value)) return;
            Load();
        }
    }

    public StepViewModel? Current => _steps.Count == 0 ? null : _steps[_index];
    public string Title => Current is null ? "ClickTrail" : T($"Step {Current.Number} of {_steps.Count} - ClickTrail");
    public ImageSource? Image => _image;
    public int ImagePixelWidth => _image?.PixelWidth ?? 0;
    public int ImagePixelHeight => _image?.PixelHeight ?? 0;

    public bool CanRedact => (_redact is not null || _edit is not null) && _image is not null;
    /// <summary>Drawing, cropping and close-ups need the full editor (not only redaction).</summary>
    public bool CanEdit => _edit is not null && _image is not null;

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (!SetProperty(ref _isEditing, value && CanRedact)) return;
            ClearPending();
            RaisePropertyChanged(nameof(IsRedacting));
            RaisePropertyChanged(nameof(Hint));
            RaisePropertyChanged(nameof(RedactionHint));
            RaiseCommands();
        }
    }

    /// <summary>Same as <see cref="IsEditing"/> (the editor opens with the Hide tool for redaction).</summary>
    public bool IsRedacting
    {
        get => _isEditing;
        set
        {
            if (value && !_isEditing) Begin(EditTool.Hide);
            else if (!value) IsEditing = false;
        }
    }

    public EditTool Tool
    {
        get => _tool;
        set
        {
            if (!IsToolAvailable(value) || !SetProperty(ref _tool, value)) return;
            RaisePropertyChanged(nameof(Hint));
            RaisePropertyChanged(nameof(RedactionHint));
            RaisePropertyChanged(nameof(IsTextTool));
        }
    }

    public bool IsTextTool => _tool == EditTool.Text;

    /// <summary>Text placed by the Text tool.</summary>
    public string CalloutText
    {
        get => _calloutText;
        set => SetProperty(ref _calloutText, value ?? "");
    }

    public int NextNumber => PendingMarks.Count(m => m.Kind == MarkKind.Number) + 1;

    public bool IsToolAvailable(EditTool tool) => tool == EditTool.Hide ? CanRedact : CanEdit;

    public string Hint => !_isEditing ? "" : _tool switch
    {
        EditTool.Hide => T("Drag over the areas to hide, then select Apply. Hidden areas are permanently replaced with black: the safe choice for passwords, names and numbers."),
        EditTool.Pixelate => T("Drag over the areas to pixelate. Short text can sometimes be guessed from pixelation: use Hide for anything secret."),
        EditTool.Blur => T("Drag over the areas to blur. Blur is the weakest way to hide: use it for faces and backgrounds, never for secrets."),
        EditTool.Arrow => T("Drag from the tail of the arrow to its point."),
        EditTool.Text => T("Type the text in the box on the toolbar, then click where it should go."),
        EditTool.Number => T($"Click to place numbered circles; the next one is {NextNumber}."),
        EditTool.Crop => T("Drag over the part of the screenshot to keep. Everything outside it is removed."),
        EditTool.CloseUp => T("Drag over a small area to magnify; the close-up is placed in the opposite corner."),
        _ => T("Drag to draw."),
    };

    public string RedactionHint => Hint;

    /// <summary>Where the step's click was, in image pixels (for the automatic close-up).</summary>
    public PixelPoint? ClickPoint => Current is null || _image is null ? null : ImageOps.ClickInImage(Current.Step, ImagePixelWidth, ImagePixelHeight);

    private void Begin(EditTool tool)
    {
        if (!IsToolAvailable(tool)) tool = EditTool.Hide;
        IsEditing = true;
        Tool = tool;
    }

    private static EditTool? ParseTool(object? p) => p switch
    {
        EditTool t => t,
        string s when Enum.TryParse<EditTool>(s, out var t) => t,
        _ => null,
    };

    private PixelPoint ToImage(double x, double y, double viewWidth, double viewHeight) =>
        new((int)Math.Round(Math.Clamp(x, 0, viewWidth) * ImagePixelWidth / viewWidth),
            (int)Math.Round(Math.Clamp(y, 0, viewHeight) * ImagePixelHeight / viewHeight));

    /// <summary>Adds what the current tool makes from a drag (or a click: both points equal), in displayed-image units.</summary>
    public void AddMark(double x1, double y1, double x2, double y2, double viewWidth, double viewHeight)
    {
        if (!_isEditing || viewWidth <= 0 || viewHeight <= 0 || ImagePixelWidth == 0) return;
        var area = RedactionGeometry.ViewToImage(x1, y1, x2, y2, viewWidth, viewHeight, ImagePixelWidth, ImagePixelHeight);
        var from = ToImage(x1, y1, viewWidth, viewHeight);
        var to = ToImage(x2, y2, viewWidth, viewHeight);
        switch (_tool)
        {
            case EditTool.Crop:
                if (area.Width < 8 || area.Height < 8) return;
                var previousCrop = _crop;
                PendingCrop = area;
                _undo.Push(() => PendingCrop = previousCrop);
                break;
            case EditTool.CloseUp:
                if (area.Width < 8 || area.Height < 8) return;
                if (CloseUpFrom(area) is not { } c) return;
                var previous = _closeUp;
                PendingCloseUp = c;
                _undo.Push(() => PendingCloseUp = previous);
                break;
            default:
                var mark = _tool switch
                {
                    EditTool.Hide or EditTool.Pixelate or EditTool.Blur or EditTool.Box or EditTool.Ellipse or EditTool.Highlight
                        => new ImageMark(KindOf(_tool), new PixelPoint(area.X, area.Y), new PixelPoint(area.Right, area.Bottom)),
                    EditTool.Arrow => new ImageMark(MarkKind.Arrow, from, to),
                    EditTool.Text => new ImageMark(MarkKind.Text, to, to, CalloutText.Trim()),
                    _ => new ImageMark(MarkKind.Number, to, to, Number: NextNumber),
                };
                if (!mark.IsUsable) return;
                PendingMarks.Add(mark);
                _undo.Push(() => PendingMarks.Remove(mark));
                if (_tool == EditTool.Number) RaisePropertyChanged(nameof(Hint));
                break;
        }
        RaiseCommands();
    }

    /// <summary>Kept for the redaction-only flow: adds a black box whatever the tool.</summary>
    public void AddRedaction(double x1, double y1, double x2, double y2, double viewWidth, double viewHeight)
    {
        var tool = _tool;
        _tool = EditTool.Hide;
        try { AddMark(x1, y1, x2, y2, viewWidth, viewHeight); }
        finally { _tool = tool; }
    }

    private static MarkKind KindOf(EditTool t) => t switch
    {
        EditTool.Hide => MarkKind.Hide,
        EditTool.Pixelate => MarkKind.Pixelate,
        EditTool.Blur => MarkKind.Blur,
        EditTool.Ellipse => MarkKind.Ellipse,
        EditTool.Highlight => MarkKind.Highlight,
        _ => MarkKind.Box,
    };

    /// <summary>A close-up of a chosen area: twice its size (at most 45% of the screenshot), in the farthest corner.</summary>
    private CloseUp? CloseUpFrom(PixelRect source)
    {
        int w = ImagePixelWidth, h = ImagePixelHeight;
        double scale = Math.Min(2.0, Math.Min(w * 0.45 / source.Width, h * 0.45 / source.Height));
        if (scale < 1.2) return null; // a close-up that is barely bigger does not help
        int tw = (int)(source.Width * scale), th = (int)(source.Height * scale);
        int cx = source.X + source.Width / 2, cy = source.Y + source.Height / 2;
        const int margin = 12;
        int tx = cx < w / 2 ? w - tw - margin : margin, ty = cy < h / 2 ? h - th - margin : margin;
        return new CloseUp(source, new PixelRect(Math.Max(0, tx), Math.Max(0, ty), tw, th));
    }

    private void AddCloseUpOfClick()
    {
        if (ClickPoint is not { } p || ImageOps.CloseUpFor(ImagePixelWidth, ImagePixelHeight, p) is not { } c) return;
        var previous = _closeUp;
        PendingCloseUp = c;
        _undo.Push(() => PendingCloseUp = previous);
        RaiseCommands();
    }

    private void UndoLast()
    {
        if (_undo.Count == 0) return;
        _undo.Pop()();
        RaisePropertyChanged(nameof(Hint));
        RaiseCommands();
    }

    private void ClearPending()
    {
        _undo.Clear();
        PendingMarks.Clear();
        PendingCrop = null;
        PendingCloseUp = null;
    }

    internal async Task<bool> ApplyAsync()
    {
        if (Current is null || !HasPending) return false;
        _applying = true;
        RaiseCommands();
        try
        {
            bool onlyHiding = _crop is null && _closeUp is null && PendingMarks.All(m => m.Kind == MarkKind.Hide);
            bool ok;
            if (_edit is not null && !(onlyHiding && _redact is not null)) ok = await _edit(Current, new ImageEdit(PendingMarks.ToList(), _crop, _closeUp));
            else if (_redact is not null && onlyHiding) ok = await _redact(Current, PendingRedactions);
            else ok = false;
            if (ok)
            {
                IsEditing = false;
                Load();
            }
            return ok;
        }
        finally
        {
            _applying = false;
            RaiseCommands();
        }
    }

    private async Task RevertAsync()
    {
        if (Current is null || _revert is null) return;
        _applying = true;
        RaiseCommands();
        try
        {
            if (await _revert(Current)) Load();
        }
        finally
        {
            _applying = false;
            RaiseCommands();
        }
    }

    private void Load()
    {
        ClearPending();
        _image = StepViewModel.LoadImage(Current?.ScreenshotPath, maxWidth: 0);
        RaisePropertyChanged(nameof(Current));
        RaisePropertyChanged(nameof(Title));
        RaisePropertyChanged(nameof(Image));
        RaisePropertyChanged(nameof(ImagePixelWidth));
        RaisePropertyChanged(nameof(ImagePixelHeight));
        RaisePropertyChanged(nameof(CanRedact));
        RaisePropertyChanged(nameof(CanEdit));
        RaisePropertyChanged(nameof(ClickPoint));
        if (!CanRedact && _isEditing) IsEditing = false;
        RaiseCommands();
    }

    private void Changed()
    {
        RaisePropertyChanged(nameof(PendingRedactions));
        RaisePropertyChanged(nameof(HasPending));
        PendingChanged?.Invoke(this, EventArgs.Empty);
        RaiseCommands();
    }

    private void RaiseCommands()
    {
        PreviousCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        StartRedactionCommand.RaiseCanExecuteChanged();
        StartEditCommand.RaiseCanExecuteChanged();
        SelectToolCommand.RaiseCanExecuteChanged();
        ApplyCommand.RaiseCanExecuteChanged();
        UndoCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        CloseUpOfClickCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
    }
}
