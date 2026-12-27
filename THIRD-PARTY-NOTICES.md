# Third-party notices

Keyline is built with the following third-party components. Their licenses apply to those components; see the linked license texts and package sources for full terms.

## Runtime libraries

| Component | Version | License | Source |
|---|---|---|---|
| WPF-UI (Wpf.Ui) | 4.3.0 | MIT | https://github.com/lepoco/wpfui |
| Hardcodet.NotifyIcon.Wpf | 2.0.1 | MIT | https://github.com/hardcodet/wpf-notifyicon |
| .NET runtime and WPF | 10.0 | MIT | https://github.com/dotnet/runtime |

## Bundled fonts

| Font | License | Source |
|---|---|---|
| Inter (Regular, Medium, SemiBold, Bold) | SIL Open Font License 1.1 | https://rsms.me/inter/ |
| JetBrains Mono (Regular, Medium, SemiBold, Bold) | SIL Open Font License 1.1 | https://www.jetbrains.com/lp/mono/ |

The font license texts are included in `src/AutoClicker.App/Assets/Fonts/` (`Inter-LICENSE.txt`, `JetBrainsMono-OFL.txt`) and are copied alongside published builds in `licenses/`.

## Development and test dependencies

| Component | License |
|---|---|
| xUnit.net | Apache-2.0 |
| Microsoft.NET.Test.Sdk | MIT |
| coverlet.collector | MIT |

No third-party code is bundled into the application beyond the runtime libraries and fonts listed above.
