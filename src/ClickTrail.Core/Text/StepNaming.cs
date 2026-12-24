using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;

namespace ClickTrail.Core.Text;

/// <summary>
/// What shortcuts do and what controls are called in the program a step happened in: the user's own names first, then the
/// shortcuts that are known (<see cref="ShortcutNames"/>).
/// </summary>
public sealed class StepNaming
{
    private readonly IReadOnlyList<NamingProfile> _own;
    private readonly Dictionary<string, Names> _programs = new(StringComparer.Ordinal);

    /// <summary>Only the names ClickTrail knows by itself.</summary>
    public static StepNaming Known { get; } = new(Array.Empty<NamingProfile>());

    public StepNaming(IEnumerable<NamingProfile> own) => _own = own.ToList();

    /// <summary>All names that count in one program.</summary>
    private sealed class Names : IKeySequences
    {
        public readonly Dictionary<string, string> Shortcuts = new(StringComparer.Ordinal);
        /// <summary>The shortcuts that are the user's own, or that belong to a key's place whatever is printed on it.</summary>
        public readonly HashSet<string> ByPlace = new(StringComparer.Ordinal);
        public readonly HashSet<string> Beginnings = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Controls = new(StringComparer.OrdinalIgnoreCase);
        public TableNaming? Tables;
        public bool NoteIds;

        public bool Begin(string keys) => Beginnings.Contains(ShortcutNames.Same(keys));
        public bool Are(string keys) => Shortcuts.ContainsKey(ShortcutNames.Same(keys));
    }

    private Names In(string? program)
    {
        var name = ProgramNames.Normalize(program);
        lock (_programs)
        {
            if (_programs.TryGetValue(name, out var known)) return known;
            var names = new Names();
            foreach (var profile in _own.Where(p => name.Length > 0 && p.IsFor(name)))
            {
                foreach (var (keys, does) in profile.Shortcuts) if (names.Shortcuts.TryAdd(ShortcutNames.Same(keys), does)) names.ByPlace.Add(ShortcutNames.Same(keys));
                foreach (var (now, better) in profile.Controls) names.Controls.TryAdd(now.Trim(), better);
                names.Tables ??= profile.Tables;
                names.NoteIds |= profile.NoteIds;
            }
            var kind = ShortcutNames.KindOf(name);
            foreach (var (keys, does) in ShortcutNames.For(kind)) if (names.Shortcuts.TryAdd(keys, does) && ShortcutNames.TakesPlaces(kind)) names.ByPlace.Add(keys);
            foreach (var keys in names.Shortcuts.Keys)
                for (int at = keys.IndexOf(", ", StringComparison.Ordinal); at > 0; at = keys.IndexOf(", ", at + 2, StringComparison.Ordinal)) names.Beginnings.Add(keys[..at]);
            if (_programs.Count > 256) _programs.Clear();
            return _programs[name] = names;
        }
    }

    /// <summary>What keys do in a program, in words that follow "to"; null when nobody has said.</summary>
    /// <param name="us">The same keys by their names on a US keyboard, when other signs are printed on them (<see cref="RecordedStep.UsKeys"/>).</param>
    public string? CommandOf(string? program, string? keys, string? us = null)
    {
        var names = In(program);
        string? does = null;
        if (keys is { Length: > 0 }) names.Shortcuts.TryGetValue(ShortcutNames.Same(keys), out does);
        if (does is null && us is { Length: > 0 } && ShortcutNames.Same(us) is var there && names.ByPlace.Contains(there)) does = names.Shortcuts[there];
        return does is null ? null : UntrustedText.SingleLine(does, NamingProfile.LongestName);
    }

    /// <summary>The program's shortcuts of several keys, one after the other.</summary>
    public IKeySequences SequencesIn(string? program) => In(program);

    /// <summary>What a control is called: by the name it has now, or by its id; null when it is not in the lists.</summary>
    public string? ControlOf(string? program, string? name, string? id)
    {
        var controls = In(program).Controls;
        if (controls.Count == 0) return null;
        return id?.Trim() is { Length: > 0 } i && controls.TryGetValue(i, out var byId) ? byId : name?.Trim() is { Length: > 0 } n && controls.TryGetValue(n, out var byName) ? byName : null;
    }

    /// <summary>How the cells of the program's tables are named by their place; null when what stands in them is their name.</summary>
    public TableNaming? TablesIn(string? program) => In(program).Tables;

    /// <summary>Whether each control's id is written into the step's details.</summary>
    public bool NotesIds(string? program) => In(program).NoteIds;

    /// <summary>
    /// Gives a recorded step its names, as if they had been there when it was recorded, and says whether anything
    /// changed. A sentence that was written by hand stays.
    /// </summary>
    /// <param name="shortcuts">Say what shortcuts do.</param>
    public bool Rename(RecordedStep step, bool shortcuts = true)
    {
        string? command = step.Command, target = step.TargetName, path = step.TargetPath, dropped = step.DropTargetName;
        if (shortcuts && step.Action == ActionKind.KeyPress) step.Command = CommandOf(step.ProcessName, step.KeyChord, step.UsKeys) ?? step.Command;
        if (ControlOf(step.ProcessName, step.TargetName, null) is { } better)
        {
            // The last part of a way through menus is the control itself.
            if (step.TargetName is { } old && step.TargetPath is { } way && way.EndsWith(" › " + old, StringComparison.Ordinal)) step.TargetPath = way[..^old.Length] + better;
            step.TargetName = better;
        }
        if (ControlOf(step.ProcessName, step.DropTargetName, null) is { } there) step.DropTargetName = there;
        if (command == step.Command && target == step.TargetName && path == step.TargetPath && dropped == step.DropTargetName) return false;
        if (!step.DescriptionEdited) step.Description = StepText.Describe(step);
        return true;
    }
}
