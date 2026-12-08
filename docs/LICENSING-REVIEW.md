# Windows distribution review

The Windows x64 candidate uses Microsoft's documented redistribution path for the two WinRT projection assemblies. The [redistribution compliance report](REDISTRIBUTION-COMPLIANCE.md) identifies every Microsoft file in the original ZIP and the disposition of each file in the candidate.

## What setup does

- The ZIP includes the unchanged assemblies listed by Microsoft, their complete SDK agreement from the NuGet licence URL, and the other dependency notices. WindowMix's original source remains under MIT. [Microsoft REDIST list](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref)
- Setup verifies prerequisites, then displays the distribution terms and SDK agreement before copying the application or creating a shortcut. Portable use presents the same agreement before opening the mixer. Acceptance is stored on the PC for the matching agreement version.
- Users get .NET 10 Desktop Runtime and WebView2 Evergreen through Microsoft. This keeps the Windows runtime and servicing outside the ZIP. Microsoft's WebView2 WPF composition control still requires the separate WinRT projection assemblies. [Microsoft .NET distribution and licensing](https://github.com/dotnet/core/blob/main/license-information-windows.md) · [Microsoft WebView2 deployment](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)

## Publisher decision required

Section 2(a) applies specifically to the distributed `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll`. Before publication, the maintainer must approve the distribution as a licensee, including the requirement in §2(a)(ii) to obtain protective agreement from distributors and external end users, display a valid copyright notice, and indemnify Microsoft for the claims described there. The setup prompt records agreement for the person who uses it. Downstream distributors must agree before redistributing and pass the terms on. The public release notice should direct people to share the official download link and require explicit agreement from anyone authorized to mirror the binary. GitHub Releases does not collect agreement before a ZIP download. [Microsoft Windows SDK terms](https://learn.microsoft.com/en-us/legal/windows-sdk/license)

Keep the desktop release gated until the maintainer expressly approves those obligations and publication. If the maintainer requires Microsoft confirmation of the downstream process, keep the desktop [build-from-source option](https://github.com/tyshkovsky/windowmix#build-from-source) available in the meantime. The standalone extension is already distributed independently.
