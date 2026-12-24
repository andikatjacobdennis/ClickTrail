namespace ClickTrail.Presentation.Services;

/// <summary>What the program says outside its windows: as it starts, and when something goes wrong.</summary>
public static class AppMessages
{
    public static string CannotCarry =>
        T("ClickTrail cannot write into its own folder, so this time it keeps your recordings and settings in your Windows profile, as an installed copy does. Move the ClickTrail folder to a place that can be written to.");

    public static string NotAnswering => T("ClickTrail is already open but is not answering right now. Wait a moment and try again.");

    public static string StopsRecording => T("ClickTrail keeps running into the same problem, so it is stopping the recording to keep the steps recorded so far.");

    public static string GoesOn(string fault) => T($"An unexpected error occurred, but ClickTrail is still running and your steps are kept. {fault}");
}
