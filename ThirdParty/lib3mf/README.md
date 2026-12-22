# lib3mf (vendored binary)

The library of the 3MF Consortium that reads and writes 3MF files, loaded by `ThreeMF.dll` through P/Invoke
(`3MF/Lib3MF.cs`).

| File | Version | Notes |
|---|---|---|
| `lib3mf.dll` | lib3mf 2.4.1 | x64, imports `KERNEL32.dll`, `ADVAPI32.dll`, `ole32.dll` and the Visual C++ runtime (`MSVCP140.dll`, `VCRUNTIME140.dll`, `VCRUNTIME140_1.dll`), which `lib\gmsh-4.13.dll` needs as well |

The unmodified `lib3mf.dll` of the release 2.4.1 (2,386,432 bytes, SHA-256
`7d59bc34ac8d27f458e9d4dffcc8ec45eb888e3ca41c30202cdf6ce1850c9196`) from
https://github.com/3MFConsortium/lib3mf/releases/tag/v2.4.1: `bin\lib3mf.dll` of `lib3mf-2.4.1-Windows.zip`, the same
file as in `lib3mf_sdk_v2.4.1.zip` and in the Python wheel of the release.

Upstream: https://github.com/3MFConsortium/lib3mf - BSD-2-Clause. The license texts that ship alongside the binary
are in `Licenses/lib3mf/`, not here.

The `PostBuildEvent` in `PrePoMax.csproj` copies the dll into `$(TargetDir)lib`, next to `ThreeMF.dll`.
