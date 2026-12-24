namespace ClickTrail.Presentation.Services;

/// <summary>The kinds of files that a dialog offers. Only their names are words: the endings are put in here, so that a translation cannot break the dialog.</summary>
internal static class FileKinds
{
    public static string Of(string name, string endings) => $"{name} ({endings})|{endings}";

    public static string Of(params (string Name, string Endings)[] kinds) => string.Join("|", kinds.Select(k => Of(k.Name, k.Endings)));
}
