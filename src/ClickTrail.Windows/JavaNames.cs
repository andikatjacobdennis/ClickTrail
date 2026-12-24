using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Text;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// The names of controls in windows that are made with Java's own toolkits (see <see cref="JavaAccess"/>), asked from a second ClickTrail that has no window
/// and does nothing else. The bridge comes with Java, not with ClickTrail, and it waits for the other program: when it fails or stands still, only
/// this helper does. The recording goes on, and the helper is started again for a later step.
/// </summary>
public sealed class JavaNames : IDisposable
{
    /// <summary>The word that starts ClickTrail as the helper.</summary>
    public const string Command = "java-names";

    /// <summary>What a step notes when Java told no names because its bridge is turned off.</summary>
    public const string OffNote = "this Java program does not tell the names of its controls: turn on the Java Access Bridge (jabswitch -enable) and start the program again";


    /// <summary>How long a step waits for the answer: the first time the helper has to be started and to get to know the Java programs.</summary>
    private const int First = 1800, Later = 900;

    /// <summary>After so many failures there is a rest.</summary>
    private const int MostFailures = 3;
    private static readonly TimeSpan Rest = TimeSpan.FromMinutes(5);

    /// <summary>The helper ends by itself when nothing is asked for so long.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Func<(TextWriter Asks, TextReader Answers, Action Stop)?> _start;
    private (TextWriter Asks, TextReader Answers, Action Stop)? _helper;
    private bool _answered;
    private int _failures, _number;
    private long _resting;

    public JavaNames() : this(() => Helpers.Program is { } program ? Helpers.Start(program, Command) : null) { }
    internal JavaNames(Func<(TextWriter, TextReader, Action)?> start) => _start = start;

    /// <summary>One question to the helper: a window and a point of the screen.</summary>
    internal sealed record Question(int Number, long Window, int X, int Y);

    /// <summary>Its answer to the question of that number: what was found, or why there is nothing.</summary>
    internal sealed record Answer(int Number, JavaFound? Found = null, string? Why = null);

    private const string Off = "off", NoBridge = "no bridge", Nothing = "nothing";

    /// <summary>The window of a Java program at a point, or zero when it belongs to another kind of program or to the system, as a title bar does.</summary>
    internal static IntPtr WindowAt(PixelPoint point)
    {
        var at = new POINT { X = point.X, Y = point.Y };
        var window = GetAncestor(WindowFromPoint(at), 2);
        if (!IsJava(window) || !ScreenToClient(window, ref at) || !GetClientRect(window, out var inside)) return IntPtr.Zero;
        return at.X >= 0 && at.Y >= 0 && at.X < inside.Right && at.Y < inside.Bottom && FieldFinder.MayLookInto(window) ? window : IntPtr.Zero;
    }

    /// <summary>
    /// Starts the helper when a Java program is open, so that the first click in it does not have to wait: the helper needs a moment to start and to get to
    /// know the programs. What it answers here is passed over later.
    /// </summary>
    internal void GetReady()
    {
        if (_helper is not null || _failures > 0) return;
        var window = new[] { "SunAwtFrame", "SunAwtDialog" }.Select(kind => FindWindowEx(IntPtr.Zero, IntPtr.Zero, kind, null)).FirstOrDefault(w => w != IntPtr.Zero);
        if (window == IntPtr.Zero || (_helper = _start()) is not { } helper) return;
        try { Ask(helper.Asks, window, new PixelPoint(int.MinValue, int.MinValue)); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { Stop(); }
    }

    private int Ask(TextWriter asks, IntPtr window, PixelPoint point)
    {
        asks.WriteLine(JsonSerializer.Serialize(new Question(++_number, window.ToInt64(), point.X, point.Y), Json));
        asks.Flush();
        return _number;
    }

    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref POINT point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? title);

    internal static bool IsJava(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        var name = new StringBuilder(64);
        return GetClassName(window, name, name.Capacity) > 0 && name.ToString().StartsWith("SunAwt", StringComparison.Ordinal);
    }

    /// <summary>What is at a point of a Java window; null when it is not known, with a note that says why when somebody can do something about it.</summary>
    internal (UiElementInfo? Info, string? Note) At(IntPtr window, PixelPoint point)
    {
        if (_failures >= MostFailures)
        {
            if (Stopwatch.GetElapsedTime(_resting) < Rest) return default;
            _failures = 0;
        }
        if ((_helper ??= _start()) is not { } helper) return default;
        Answer? answer = null;
        try
        {
            int number = Ask(helper.Asks, window, point), patience = _answered ? Later : First;
            long start = Stopwatch.GetTimestamp();
            while (answer is null)
            {
                var line = helper.Answers.ReadLineAsync();
                if (!line.Wait(Math.Max(0, patience - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds)) || line.Result is not { } told) break;
                if (JsonSerializer.Deserialize<Answer>(told, Json) is { } its && its.Number == number) answer = its;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or AggregateException or ObjectDisposedException or InvalidOperationException) { }
        _answered = answer is not null;
        if (answer is null)
        {
            // It does not answer or is gone.
            Stop();
            _failures++;
            _resting = Stopwatch.GetTimestamp();
            return default;
        }
        _failures = 0;
        if (answer.Found is not { } found) return (null, answer.Why == Off ? OffNote : null);
        var (name, note) = TargetNamePolicy.Choose(found.Kind == TargetKind.Other ? found.Name : null, found.Kind, found.Name);
        return (new UiElementInfo(name, found.Role, found.Bounds, note, found.Kind == TargetKind.Password, found.Path, found.State, Cell: found.Cell), null);
    }


    private void Stop()
    {
        _helper?.Stop();
        _helper = null;
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ the helper

    /// <summary>
    /// The helper: answers questions, one in each line, until there are no more. Between them it fetches the messages of its hidden window, so that no
    /// Java program has to wait for it.
    /// </summary>
    public static int Serve(TextReader asked, TextWriter told)
    {
        using var questions = new BlockingCollection<string>();
        using var ready = new AutoResetEvent(false);
        var reader = new Thread(() =>
        {
            try { while (asked.ReadLine() is { } line) { questions.Add(line); ready.Set(); } }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
            try { questions.CompleteAdding(); ready.Set(); }
            catch (ObjectDisposedException) { }
        }) { IsBackground = true, Name = "ClickTrail questions about Java" };
        reader.Start();

        JavaAccess? java = null;
        long last = Stopwatch.GetTimestamp();
        try
        {
            while (!questions.IsCompleted && Stopwatch.GetElapsedTime(last) < Idle)
            {
                while (questions.TryTake(out var line))
                {
                    last = Stopwatch.GetTimestamp();
                    told.WriteLine(JsonSerializer.Serialize(Reply(line, ref java), Json));
                    told.Flush();
                }
                JavaAccess.Wait(ready, 60_000);
            }
        }
        catch (IOException) { /* the one who asked is gone */ }
        finally { java?.Dispose(); }
        return 0;
    }

    private static Answer Reply(string line, ref JavaAccess? java)
    {
        int number = 0;
        try
        {
            if (JsonSerializer.Deserialize<Question>(line, Json) is not { } question) return new Answer(number, Why: Nothing);
            number = question.Number;
            var window = new IntPtr(question.Window);
            bool isNew = java is null;
            if (java is null)
            {
                GetWindowThreadProcessId(window, out int process);
                if (JavaAccess.FileFor(process) is not { } file) return new Answer(number, Why: NoBridge);
                java = new JavaAccess(file);
            }
            if (!java.Knows(window, TimeSpan.FromMilliseconds(isNew ? 900 : 250))) return new Answer(number, Why: Off);
            return new Answer(number, java.At(window, new PixelPoint(question.X, question.Y)), Nothing);
        }
        catch (Exception ex) when (ex is JsonException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException) { return new Answer(number, Why: NoBridge); }
    }
}
