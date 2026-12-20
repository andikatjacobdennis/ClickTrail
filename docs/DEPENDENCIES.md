# Dependencies

For developers: the packages ClickTrail is built with, and their licences. Using ClickTrail? Start with the [tutorial](TUTORIAL.md) and the [user guide](USER-GUIDE.md).

All versions are pinned centrally in `Directory.Packages.props`. The SDK is pinned by `global.json`
(10.0.100, `latestFeature` roll-forward; built and tested with 10.0.401).

| Package | Version | Used by | Licence | Why this version |
|---|---|---|---|---|
| Prism.Wpf | 8.1.97 | Presentation | MIT | Last MIT-licensed Prism release. Prism 9.x (9.0.537) uses a dual community/commercial licence that requires registration for some organisations; 8.1.97 avoids that obligation and provides everything used here (commands, `BindableBase`, `IDialogService`). Targets `net5.0-windows`, runs on .NET 10. |
| Prism.DryIoc | 8.1.97 | App | MIT | Prism-supported container matching Prism.Wpf 8.1.97 (brings DryIoc.dll 4.7.7, MIT). |
| xunit | 2.9.3 | tests | Apache-2.0 | Stable xUnit v2. |
| xunit.runner.visualstudio | 3.1.5 | tests | Apache-2.0 | Runner supporting xUnit v2 on .NET 10. |
| Microsoft.NET.Test.Sdk | 18.10.1 | tests | MIT | |
| org.k2fsa.sherpa.onnx (+ `runtime.win-x64`) | 1.13.8 | Windows | Apache-2.0 | Runs the optional natural-voice model on this computer for narration. Only the 64-bit Windows native engine is shipped (the other platform runtimes are referenced with `ExcludeAssets="all"`). Its native engine includes a pronunciation library under GPL-3.0: check this before distributing builds under another licence. |
| SharpZipLib | 1.4.2 | Windows | MIT | Unpacks the voice model's `.tar.bz2` download (tar itself is read with `System.Formats.Tar`). |
| MimeKit | 4.18.2 | unit tests only | MIT | Parses the generated MHTML to prove it is a valid `multipart/related` document. Not shipped. |

Platform APIs (no packages): WPF, UI Automation client (`UIAutomationClient`), WIC through WPF imaging,
Win32 (`user32`, `gdi32`, `kernel32`, `dwmapi`, `shcore`), `System.IO.Compression`, `System.Text.Json`.

Upgrading to Prism 9 is a licence decision for the project owner; the code only needs namespace changes
(`Prism.Services.Dialogs` → `Prism.Dialogs`).
