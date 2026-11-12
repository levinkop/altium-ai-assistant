# Altium SDK

This folder is **not** part of the source tree. Altium's SDK assemblies are
proprietary binaries owned by Altium Ltd. and are **not redistributed** with
this open-source plugin.

Before building, fetch the unsigned AD17 SDK assemblies with:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
```

The script copies `Altium.SDK.Interfaces.dll`, `Altium.Dxp.Classes.dll` and
`Altium.Dxp.Interfaces.dll` from a local Altium Designer installation into
`SDK\AD17\` (they are build-time references only - `Private=False`, never
deployed with the plugin). The unsigned AD17 build target is what makes the
single universal binary load in every Altium version.

If you have Altium Designer installed in a non-default location, pass the
installation root:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot "D:\Altium\AD24"
```
