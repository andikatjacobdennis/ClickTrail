namespace ClickTrail.Presentation.ViewModels;

/// <summary>What "Find a setting" on the settings window looks through.</summary>
internal static class SettingSearch
{
    /// <summary>Words people use for each setting, the page it is on, and what it is called there.</summary>
    public static (string Words, int Page, string Label)[] All => [
        (T("output location folder file save default path"), 0, T("Output Location")),
        (T("logo title page brand image width shrink smaller files png jpeg webp markdown front matter yaml notes callout admonition wiki copy folder command after save script hook"), 5, T("Saved documents")),
        (T("document template look brand colours colors cover page contents header footer page numbers letters font serif checklist handout report work instruction side"), 5, T("Document template")),
        (T("screen capture screenshots on off enable"), 0, T("Enable screen capture")),
        (T("recent screen captures number keep store how many"), 0, T("Number of recent screen captures")),
        (T("preset profile sop bug report tutorial training privacy first import export"), 0, T("Presets")),
        (T("appearance theme dark light modern classic style colours colors window"), 0, T("Appearance")),
        (T("language translation words windows menus") + " language", 0, T("Language")),
        (T("language guides steps sentences written") + " language", 0, T("Language of new guides")),
        (T("image picture photo paint editor another other program open screenshot change retouch"), 0, T("Image editor")),
        (T("click effects highlight marker halo pointer cursor size colour color opacity animation ripple"), 1, T("Click highlights")),
        (T("record what scope one program app application area region screen monitor"), 2, T("Record")),
        (T("countdown 3 2 1 delay start"), 2, T("Countdown")),
        (T("stop after limit steps minutes time"), 2, T("Stop after")),
        (T("keep text typed typing type write writing fields terminal console prompt code editor output mainframe green screen"), 2, T("Keep as text in the steps")),
        (T("never record ignore programs skip"), 2, T("Never record")),
        (T("black out mask hide window programs mail chat"), 2, T("Black out")),
        (T("global shortcuts hotkeys keys keyboard ctrl alt f9"), 2, T("Global shortcuts")),
        (T("lock locked pause permission administrator prompt asks"), 2, T("Pause when locked")),
        (T("web page address url browser link remote desktop terminal read screen names ocr"), 2, T("Web pages and screens")),
        (T("business program erp transaction code scripts client field names"), 2, T("Business programs")),
        (T("shortcut names what keys do program controls ids elements table grid cells row column"), 2, T("Names for programs")),
        (T("privacy private check before saving redact secrets email phone card"), 3, T("Check before saving")),
        (T("account names user subscription tenant directory signed in own name computer"), 3, T("Names of accounts")),
        (T("hide without asking automatically by itself at once"), 3, T("Hide without asking")),
        (T("password fields black out"), 3, T("Password fields")),
        (T("fields black out names card number account hide cover screenshots"), 3, T("Fields to black out")),
        (T("words patterns custom terms names customers regex"), 3, T("Words to always find")),
        (T("video mp4 gif resolution size 4k 8k vga full hd frame rate fps zoom title ripple fade quality sharp"), 4, T("Video")),
        (T("largest file size limit megabytes mb e-mail send smaller"), 4, T("Largest file")),
        (T("voice narration narrate speech read aloud sound audio click wav"), 4, T("Narration and sound")),
        (T("screen video record real film mouse pointer cursor kept apart"), SettingsViewModel.ScreenVideoPage, T("Screen video")),
        (T("speech to text transcribe transcript write down said spoken words dictation captions"), 4, T("Speech to text")),
        (T("microphone headset talk my voice sound computer plays loopback one program camera webcam face"), SettingsViewModel.ScreenVideoPage, T("Microphone, sound and camera")),
        (T("text helper ai language model rewrite introduction translate translation key address"), SettingsViewModel.TextHelperPage, T("Text helper")),
    ];
}
