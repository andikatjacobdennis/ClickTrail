# Organisation policy

For IT administrators. People who use ClickTrail do not need this page: see the [tutorial](TUTORIAL.md) and the
[user guide](USER-GUIDE.md).

To install ClickTrail for many people, run the setup or the MSI package silently. Exit codes, logs and removing it are in the
[user guide](USER-GUIDE.md#install).

```
ClickTrail-Setup-2.2.1-x64.exe --silent --dir "D:\Apps\ClickTrail" --no-desktop-shortcut
msiexec /i ClickTrail-2.2.1-x64.msi /qn
```

Administrators can set rules for everyone by writing registry values under

```
HKEY_LOCAL_MACHINE\Software\Policies\ClickTrail      (wins)
HKEY_CURRENT_USER\Software\Policies\ClickTrail
```

ClickTrail reads them at start. A rule that is set cannot be changed in Settings, and Settings lists what is managed.
Values that are missing, of the wrong type or out of range are ignored.

| Value | Type | Effect |
|---|---|---|
| `CheckBeforeSaving` | DWORD 0/1 | Always (1) or never (0) run the privacy check before saving. With 1, `ClickTrail export` checks too: a guide in which something private is found is not saved from there, and has to be looked at in ClickTrail first (unless `HideWithoutAsking` is 1). |
| `HideWithoutAsking` | DWORD 0/1 | What the privacy check before saving finds is hidden at once (1), or people always choose what is hidden (0). |
| `FindAccountNames` | DWORD 0/1 | The privacy check looks for names of accounts too: after words such as "Signed in as" and "Subscription", above an e-mail address, and the computer's own user and computer name. |
| `HidePasswordFields` | DWORD 0/1 | Black out password fields in the screenshots taken while recording. |
| `HiddenControls` | MULTI_SZ, or REG_SZ separated by `;` | Fields that are always blacked out in those screenshots, by the name that stands beside them (`Card number`, `orders: Card number` for one program, `Account *`), added to the user's own list. |
| `CustomTerms` | MULTI_SZ, or REG_SZ separated by `;` | Words or `/patterns/` always looked for, added to the user's own list. |
| `AllowedFormats` | REG_SZ, e.g. `pdf;md;docx` | Save types allowed (names: `mht`, `md`, `mdzip`, `docx`, `pdf`, `html`, `htmlzip`, `txt`, `json`, `wiki`, `ps1`, `ctrail`, `mp4`, `gif`, `wav`, `m4a`). Applies to Save, `/stop /output`, `ClickTrail export`, and what the `guide` and `video` commands save of these types. |
| `DisableAiFeatures` | DWORD 0/1 | Turns off Copy for AI, the text helper and `ClickTrail mcp`. |
| `GlobalHotkeys` | DWORD 0/1 | Global shortcuts on or off. |
| `MaxScreenshots` | DWORD 1–999 | At most this many screenshots kept per recording. |
| `DisableSoundRecording` | DWORD 0/1 | No sound is recorded: no microphone, nothing the computer plays, and no voice in the video editor. |
| `DisableCameraRecording` | DWORD 0/1 | No camera is opened: none is recorded beside a screen video, and nobody can film their face in the video editor. |
| `DisableTextRecording` | DWORD 0/1 | No texts are kept in the steps: neither what is typed into fields nor what terminals and code editors show. |
| `DisableUpdateCheck` | DWORD 0/1 | Turns off **Check for a new version** in the Help menu. ClickTrail never looks by itself. |
| `SaveFolder` | REG_SZ, a full path | The folder offered first when a guide is saved. It is made when it is not there. People can still choose another one. |
| `DataFolder` | REG_SZ, a full path | Where ClickTrail keeps its own data instead of `%LOCALAPPDATA%\ClickTrail`: recordings that are not saved yet, settings, drafts and earlier versions of videos, and the error log. |
| `StepLibrary` | REG_SZ, a full path | The folder of the step library, which holds steps to be put into many guides. Everybody then uses this one. People who may only read the folder can use the steps and cannot change them. |

A path may use the system's variables, such as `%USERPROFILE%\Guides` or `D:\ClickTrail\%USERNAME%`. Give every person a
`DataFolder` of their own. Data that is already in the usual folder is not moved: set this rule before people use ClickTrail, or
move the contents yourself. When the folder cannot be written to, the usual one is used, so that no recording is lost. The natural
voices, the model for speech to text and the caches, which can be made again, always stay on the computer.

### With Group Policy

The same rules come as an administrative template, so they can be set in the Group Policy editor with an explanation for each:
[ClickTrail.admx](policy/ClickTrail.admx) and [en-US/ClickTrail.adml](policy/en-US/ClickTrail.adml). Copy the first file into
`PolicyDefinitions` and the second one into its `en-US` folder, on the computer (`C:\Windows\PolicyDefinitions`) or in the central
store of the domain. The rules are then under **Administrative Templates → ClickTrail**, for the computer and for the user.

Example (an elevated PowerShell prompt):

```powershell
New-Item -Path HKLM:\Software\Policies\ClickTrail -Force | Out-Null
Set-ItemProperty HKLM:\Software\Policies\ClickTrail CheckBeforeSaving 1 -Type DWord
Set-ItemProperty HKLM:\Software\Policies\ClickTrail AllowedFormats 'pdf;docx'
Set-ItemProperty HKLM:\Software\Policies\ClickTrail CustomTerms @('CUST-', '/PRJ-\d{4}/') -Type MultiString
```
