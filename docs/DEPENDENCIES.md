# Dependencies

For developers: the packages ClickTrail is built with, and their licences. Using ClickTrail? Start with the [tutorial](TUTORIAL.md) and the [user guide](USER-GUIDE.md).

All versions are pinned centrally in `Directory.Packages.props`. `global.json` asks for the .NET SDK 10.0.100 or any later one
(`latestMajor`); it was built and tested with 10.0.401 and 11.0.101. The program itself runs on .NET 10.

| Package | Version | Used by | Licence | Why this version |
|---|---|---|---|---|
| Prism.Wpf | 8.1.97 | Presentation | MIT | Last MIT-licensed Prism release. Prism 9.x (9.0.537) uses a dual community/commercial licence that requires registration for some organisations; 8.1.97 avoids that obligation and provides everything used here (commands, `BindableBase`, `IDialogService`). Targets `net5.0-windows`, runs on .NET 10. |
| Prism.DryIoc | 8.1.97 | App | MIT | Prism-supported container matching Prism.Wpf 8.1.97 (brings DryIoc.dll 4.7.7, MIT). |
| xunit | 2.9.3 | tests | Apache-2.0 | Stable xUnit v2. |
| xunit.runner.visualstudio | 4.0.2 | tests | Apache-2.0 | Runner supporting xUnit v2 on .NET 10. |
| Microsoft.NET.Test.Sdk | 18.13.0 | tests | MIT | |
| org.k2fsa.sherpa.onnx (+ `runtime.win-x64`) | 1.13.8 | Windows | Apache-2.0 | Runs the optional models for natural voices and for speech to text on this computer. The newest 1.x release: 2.0.4 leaves out words that are not in the model's word list ("references", "examples") and does not speak French; tests check both. Only the 64-bit Windows native engine is shipped (the other platform runtimes are referenced with `ExcludeAssets="all"`). Its native engine includes a pronunciation library under GPL-3.0: check this before distributing builds under another licence. |
| SharpZipLib | 1.4.2 | Windows | MIT | Unpacks the models' `.tar.bz2` downloads (tar itself is read with `System.Formats.Tar`). |
| MimeKit | 5.2.0 | unit tests only | MIT | Parses the generated MHTML to prove it is a valid `multipart/related` document. Not shipped. |

Every copy of the program holds `LICENSE.txt` (ClickTrail's own licence, MIT) and `THIRD-PARTY-NOTICES.txt` with the copyright
lines and the licence texts of the packages above that are shipped, and of the parts inside them. When a package gets another
version, change it there too; a test looks for it. The voice engine's library contains eSpeak NG, which is under the GNU General
Public License 3 or later. ClickTrail's own code stays under MIT, but whoever passes on the program with this library has to
keep to that licence as well: above all, the source code of everything in it must stay available.

Two models are not part of ClickTrail. Each is downloaded once from its makers' page of releases, only when somebody selects
**Download** in Settings → Video:

| Model | Used for | Licence and credit |
|---|---|---|
| `kokoro-multi-lang-v1_0` (334 MB) | Natural voices | Apache-2.0. Made by hexgrad (Kokoro-82M), put into this form by the k2-fsa project. |
| `sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8` (466 MB) | Speech to text | [CC-BY-4.0](https://creativecommons.org/licenses/by/4.0/). Made by NVIDIA ([parakeet-tdt-0.6b-v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3)), put into this form (smaller numbers, one archive) by the k2-fsa project. |

Platform APIs (no packages): WPF, UI Automation client (`UIAutomationClient`), WIC through WPF imaging,
Win32 (`user32`, `gdi32`, `kernel32`, `dwmapi`, `shcore`), `System.IO.Compression`, `System.Text.Json`.

Upgrading to Prism 9 is a licence decision for the project owner; the code only needs namespace changes
(`Prism.Services.Dialogs` → `Prism.Dialogs`).
