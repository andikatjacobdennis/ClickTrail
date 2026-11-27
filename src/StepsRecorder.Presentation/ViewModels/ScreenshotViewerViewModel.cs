using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Prism.Commands;
using Prism.Mvvm;
using StepsRecorder.Core.Editing;
using StepsRecorder.Core.Model;

namespace StepsRecorder.Presentation.ViewModels;

/// <summary>
/// Screenshot enlargement / slide show, with an optional redaction mode. Only the current image is decoded (full
/// resolution). Redaction rectangles are kept in image pixels and applied by the review editor.
/// </summary>
public sealed class ScreenshotViewerViewModel : BindableBase
{
    private readonly IReadOnlyList<StepViewModel> _steps;
    private readonly Func<StepViewModel, IReadOnlyList<PixelRect>, Task<bool>>? _redact;
    private int _index;
    private BitmapSource? _image;
    private bool _isRedacting;
    private bool _applying;

    public ScreenshotViewerViewModel(IReadOnlyList<StepViewModel> steps, StepViewModel start,
        Func<StepViewModel, IReadOnlyList<PixelRect>, Task<bool>>? redact = null, bool startRedacting = false)
    {
        _steps = steps;
        _redact = redact;
        _index = Math.Max(0, steps.ToList().FindIndex(s => ReferenceEquals(s, start)));
        PreviousCommand = new DelegateCommand(() => Index--, () => _index > 0 && !_isRedacting);
        NextCommand = new DelegateCommand(() => Index++, () => _index < _steps.Count - 1 && !_isRedacting);
        StartRedactionCommand = new DelegateCommand(() => IsRedacting = true, () => CanRedact && !_isRedacting);
        ApplyRedactionCommand = new DelegateCommand(() => _ = ApplyAsync(), () => _isRedacting && PendingRedactions.Count > 0 && !_applying);
        UndoRedactionCommand = new DelegateCommand(() => PendingRedactions.RemoveAt(PendingRedactions.Count - 1), () => _isRedacting && PendingRedactions.Count > 0);
        CancelRedactionCommand = new DelegateCommand(() => IsRedacting = false, () => _isRedacting);
        PendingRedactions.CollectionChanged += (_, _) => RaiseCommands();
        Load();
        if (startRedacting && CanRedact) IsRedacting = true;
    }

    public DelegateCommand PreviousCommand { get; }
    public DelegateCommand NextCommand { get; }
    public DelegateCommand StartRedactionCommand { get; }
    public DelegateCommand ApplyRedactionCommand { get; }
    public DelegateCommand UndoRedactionCommand { get; }
    public DelegateCommand CancelRedactionCommand { get; }

    /// <summary>Areas to black out, in image pixels of the current screenshot.</summary>
    public ObservableCollection<PixelRect> PendingRedactions { get; } = new();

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
    public string Title => Current is null ? "Steps Recorder" : $"Step {Current.Number} of {_steps.Count} - Steps Recorder";
    public ImageSource? Image => _image;
    public int ImagePixelWidth => _image?.PixelWidth ?? 0;
    public int ImagePixelHeight => _image?.PixelHeight ?? 0;

    public bool CanRedact => _redact is not null && _image is not null;

    public bool IsRedacting
    {
        get => _isRedacting;
        set
        {
            if (!SetProperty(ref _isRedacting, value && CanRedact)) return;
            PendingRedactions.Clear();
            RaisePropertyChanged(nameof(RedactionHint));
            RaiseCommands();
        }
    }

    public string RedactionHint => _isRedacting
        ? "Drag over the areas to hide, then select Apply Redaction. Hidden areas are permanently replaced with black."
        : "";

    /// <summary>Adds a rectangle drawn over the displayed image (view units of the displayed image).</summary>
    public void AddRedaction(double x1, double y1, double x2, double y2, double viewWidth, double viewHeight)
    {
        if (!_isRedacting) return;
        var r = RedactionGeometry.ViewToImage(x1, y1, x2, y2, viewWidth, viewHeight, ImagePixelWidth, ImagePixelHeight);
        if (r.Width >= 2 && r.Height >= 2) PendingRedactions.Add(r);
    }

    internal async Task<bool> ApplyAsync()
    {
        if (_redact is null || Current is null || PendingRedactions.Count == 0) return false;
        _applying = true;
        RaiseCommands();
        try
        {
            bool ok = await _redact(Current, PendingRedactions.ToList());
            if (ok)
            {
                IsRedacting = false;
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

    private void Load()
    {
        PendingRedactions.Clear();
        _image = StepViewModel.LoadImage(Current?.ScreenshotPath, maxWidth: 0);
        RaisePropertyChanged(nameof(Current));
        RaisePropertyChanged(nameof(Title));
        RaisePropertyChanged(nameof(Image));
        RaisePropertyChanged(nameof(ImagePixelWidth));
        RaisePropertyChanged(nameof(ImagePixelHeight));
        RaisePropertyChanged(nameof(CanRedact));
        if (!CanRedact && _isRedacting) IsRedacting = false;
        RaiseCommands();
    }

    private void RaiseCommands()
    {
        PreviousCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        StartRedactionCommand.RaiseCanExecuteChanged();
        ApplyRedactionCommand.RaiseCanExecuteChanged();
        UndoRedactionCommand.RaiseCanExecuteChanged();
        CancelRedactionCommand.RaiseCanExecuteChanged();
    }
}
