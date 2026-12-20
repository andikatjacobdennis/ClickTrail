# Organisation policy

For IT administrators. People who use ClickTrail do not need this page: see the [tutorial](TUTORIAL.md) and the
[user guide](USER-GUIDE.md).

To install ClickTrail for many people, run the setup or the MSI package silently. Exit codes, logs and removing it are in the
[user guide](USER-GUIDE.md#install).

```
ClickTrail-Setup-2.0.0-x64.exe --silent --dir "D:\Apps\ClickTrail" --no-desktop-shortcut
msiexec /i ClickTrail-2.0.0-x64.msi /qn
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
| `CheckBeforeSaving` | DWORD 0/1 | Always (1) or never (0) run the privacy check before saving. |
| `HidePasswordFields` | DWORD 0/1 | Black out clicked password fields while recording. |
| `CustomTerms` | MULTI_SZ, or REG_SZ separated by `;` | Words or `/patterns/` always looked for, added to the user's own list. |
| `AllowedFormats` | REG_SZ, e.g. `pdf;md;docx` | Save types allowed (names: `mht`, `md`, `mdzip`, `docx`, `pdf`, `html`, `htmlzip`, `txt`, `json`, `ctrail`, `mp4`, `gif`, `wav`). Applies to Save, `/stop /output` and `ClickTrail export`. |
| `DisableAiFeatures` | DWORD 0/1 | Turns off Copy for AI and `ClickTrail mcp`. |
| `GlobalHotkeys` | DWORD 0/1 | Global shortcuts on or off. |
| `MaxScreenshots` | DWORD 1–999 | At most this many screenshots kept per recording. |

Example (an elevated PowerShell prompt):

```powershell
New-Item -Path HKLM:\Software\Policies\ClickTrail -Force | Out-Null
Set-ItemProperty HKLM:\Software\Policies\ClickTrail CheckBeforeSaving 1 -Type DWord
Set-ItemProperty HKLM:\Software\Policies\ClickTrail AllowedFormats 'pdf;docx'
Set-ItemProperty HKLM:\Software\Policies\ClickTrail CustomTerms @('CUST-', '/PRJ-\d{4}/') -Type MultiString
```
