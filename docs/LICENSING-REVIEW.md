# Windows distribution review

Reviewed 8 December 2026. This is a release-engineering assessment, not a legal opinion.

## Exact issue

The framework-dependent Windows build includes `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll` from `Microsoft.Windows.SDK.NET.Ref`. The current targeting pack is 10.0.19041.57. The versioned Windows target and the WebView2 WPF assembly introduce this dependency; removing either DLL from the ZIP is not a supported solution. The WebView2 package's `build/Common.targets` selects its `net5.0-windows10.0.17763.0` WPF assembly for modern .NET.

Microsoft's [redistribution list](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref) names these assemblies. Permission is conditional, not an unrestricted MIT grant. The [SDK terms](https://learn.microsoft.com/en-us/legal/windows-sdk/license), sections 1(a), 2(a)(i)–(iii), require protective downstream terms, notices, significant application functionality, Windows-only distribution and publisher obligations including indemnification. The exact bundled SDK agreement is in `licenses/Windows-SDK-LICENSE.rtf`.

## Distribution design

The original WindowMix code uses MIT. The release script ships the Microsoft binaries unmodified with the complete vendor agreements and notices. It also embeds the terms and SDK agreement into the packaged build. The mixer opens only after explicit acceptance or a matching local receipt. Printing or removing the separate copies has no effect on that startup check. The installer preserves the same application binary. Distributors must carry the terms forward.

The public desktop release remains gated until the publisher reviews and accepts its distribution obligations, including indemnification and obtaining agreement from distributors and external end users. Leave `WINDOWMIX_DESKTOP_REDISTRIBUTION_APPROVED` unset while that decision is pending. The independent extension contains none of these Microsoft binaries. Users can also build the desktop app from the MIT source with the [.NET SDK instructions](../README.md#build-from-source), with Microsoft dependencies restored under their own terms.

## Self-contained assessment

A self-contained x64 build removes the separate .NET Desktop Runtime installation, but still needs WebView2 Evergreen. It increases download size and requires republishing for .NET security fixes. It does not eliminate proprietary terms: Microsoft's [Windows .NET licence inventory](https://github.com/dotnet/core/blob/main/license-information-windows.md) identifies `coreclr.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll` and any included `Microsoft.DiaSymReader.Native.*.dll` under the [.NET Library terms](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm); `D3DCompiler_47_cor3.dll` has Windows SDK terms. Other runtime files are generally MIT, with accompanying third-party notices. Inventory the actual output rather than assuming every listed file ships.

For this first beta, retain the smaller framework-dependent candidate and provide prerequisite detection and Microsoft installation instructions. A self-contained variant is an internal comparison candidate until its exact runtime inventory and notices have been approved. Do not substitute locally installed Windows DLLs or delete essential runtime files to evade licensing.

## WebView2

The pinned WebView2 SDK package is 1.0.3650.58. Its `LICENSE.txt` and `NOTICE.txt` are copied verbatim into packages. The Evergreen Runtime is installed by Microsoft separately. Follow [Microsoft's distribution guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution); detecting Edge itself is insufficient. Offer runtime installation explicitly and verify the Microsoft installer signature before executing a downloaded bootstrapper. Do not silently accept third-party terms for the user.

## Remaining release decisions

- Public copyright holder confirmed: Volodymyr Tyshkivskyi. Publisher acceptance of SDK obligations remains pending.
- Review the scope and enforceability of downstream acceptance for the intended jurisdictions before public binary publication.
- Verify a clean Windows x64 installation, including missing-runtime and offline paths.
- Keep runtime servicing and dependency updates in the maintenance plan.
