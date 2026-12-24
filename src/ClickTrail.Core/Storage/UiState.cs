using System.Text.Json;

namespace ClickTrail.Core.Storage;

/// <summary>Where things were left: toolbar position, review window size and the last save location.</summary>
public sealed record UiStateData
{
    public double? ToolbarLeft { get; init; }
    public double? ToolbarTop { get; init; }
    public double? ReviewWidth { get; init; }
    public double? ReviewHeight { get; init; }
    public bool ReviewMaximized { get; init; }
    /// <summary>The last file saved: its folder and type are offered first next time.</summary>
    public string? LastSavePath { get; init; }
    /// <summary>The first-run tour was shown.</summary>
    public bool TourSeen { get; init; }
    /// <summary>The version whose "What's new" was shown.</summary>
    public string? WhatsNewSeen { get; init; }
    /// <summary>The kinds of file ticked last when several guides were saved, by their short names, and the folder they went to.</summary>
    public string? SeveralForms { get; init; }
    public string? SeveralFolder { get; init; }
    /// <summary>Review tips the user chose not to see again.</summary>
    public IReadOnlyList<string> DismissedTips { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Remembers <see cref="UiStateData"/> in <c>ui-state.json</c>. A convenience only: reading never fails and a failed
/// write is ignored, so it can never get in the way of recording or saving.
/// </summary>
public sealed class UiState
{
    private readonly string _path;
    private readonly object _gate = new();
    private UiStateData _data;

    public UiState() : this(Path.Combine(AppPaths.Root, "ui-state.json")) { }

    public UiState(string path)
    {
        _path = path;
        _data = Load(path);
    }

    public UiStateData Current { get { lock (_gate) return _data; } }

    public void Update(Func<UiStateData, UiStateData> change)
    {
        UiStateData next;
        lock (_gate)
        {
            next = change(_data);
            if (next == _data) return;
            _data = next;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(next);
            ResilientIO.WriteAtomic(_path, s => s.Write(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The initial save path: the default name in the folder and with the type of the last save.</summary>
    /// <param name="folder">The folder an organisation wants guides in; it comes before the last one used.</param>
    public string? SuggestSavePath(string defaultName, string? folder = null)
    {
        var last = Current.LastSavePath;
        if (folder is not null && Made(folder)) return Path.Combine(folder, defaultName + (string.IsNullOrWhiteSpace(last) ? ".zip" : Path.GetExtension(last)));
        if (string.IsNullOrWhiteSpace(last)) return null;
        var dir = Path.GetDirectoryName(last);
        return string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? null : Path.Combine(dir, defaultName + Path.GetExtension(last));
    }

    /// <summary>The folder is there, or could be made: a rule for everyone names it, and a new user has none yet.</summary>
    private static bool Made(string folder)
    {
        try { return Directory.CreateDirectory(folder).Exists; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    private static UiStateData Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new UiStateData();
            var data = JsonSerializer.Deserialize<UiStateData>(File.ReadAllBytes(path)) ?? new UiStateData();
            static bool Sane(double? v) => v is null || (double.IsFinite(v.Value) && Math.Abs(v.Value) < 100_000);
            if (!Sane(data.ToolbarLeft) || !Sane(data.ToolbarTop) || !Sane(data.ReviewWidth) || !Sane(data.ReviewHeight)) return new UiStateData();
            if (data.LastSavePath is { } p && !Path.IsPathFullyQualified(p)) data = data with { LastSavePath = null };
            return data;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new UiStateData();
        }
    }
}
