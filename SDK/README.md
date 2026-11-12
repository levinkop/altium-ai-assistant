# Altium SDK

The SDK binaries in this folder are **not** part of the source tree. Altium's SDK assemblies are
proprietary binaries owned by Altium Ltd. and are **not redistributed** with
this open-source plugin.

Before building, fetch SDK assemblies from a local Altium installation with:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
```

The script copies `Altium.SDK.Interfaces.dll`, `Altium.Dxp.Classes.dll` and
`Altium.Dxp.Interfaces.dll` from a local Altium Designer installation into
`SDK\Current\` (they are build-time references only - `Private=False`, never
deployed with the plugin). Set `AltiumSDKPath` to build directly against another
directory. The project falls back to `SDK\AD17\` if `SDK\Current\` is absent.

If you have Altium Designer installed in a non-default location, pass the
installation root:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot $env:ALTIUM_ROOT
```

If multiple versions are installed, select the desired one explicitly. A build
against strong-named Dxp assemblies cannot load against AD17's unsigned Dxp
assemblies. Use an unsigned AD17 SDK when AD17 compatibility is required, and
test the build on each intended Altium version.
