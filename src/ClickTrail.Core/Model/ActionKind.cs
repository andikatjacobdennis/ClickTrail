namespace ClickTrail.Core.Model;

public enum ActionKind
{
    LeftClick,
    RightClick,
    MiddleClick,
    DoubleClick,
    Drag,
    MouseWheel,
    KeyPress,
    Comment,
    /// <summary>A text-only step added in the review (tip, warning, heading). Never has a screenshot.</summary>
    Note,
    /// <summary>Text typed into a field; recorded only when the user turned that on.</summary>
    TypeText,
}

public enum ScreenshotStatus
{
    /// <summary>A screenshot file exists in the session store.</summary>
    Captured,
    /// <summary>Screen capture was turned off in Settings when the step was recorded.</summary>
    Disabled,
    /// <summary>The screenshot was removed because only the most recent N screenshots are kept.</summary>
    Expired,
    /// <summary>Capturing or saving the screenshot failed; see <see cref="RecordedStep.ScreenshotNote"/>.</summary>
    Failed,
    /// <summary>The screenshot was skipped because the capture pipeline was overloaded.</summary>
    Dropped,
    /// <summary>The step never has a screenshot (a note added in the review).</summary>
    NotApplicable,
}
