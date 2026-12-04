# Altium SDK

The SDK binaries in this folder are **not** part of the source tree. Altium's SDK assemblies are
proprietary binaries owned by Altium Ltd. and are **not redistributed** with
this open-source plugin.

On Windows, the build automatically fetches missing SDK assemblies from a detected local Altium installation. To select an installation manually, run:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
```

The script copies `Altium.SDK.Interfaces.dll`, `Altium.Dxp.Classes.dll` and
`Altium.Dxp.Interfaces.dll` from a local Altium Designer installation into
`SDK\Current\` (they are build-time references only - `Private=False`, never
deployed with the plugin). The project defaults to `SDK\Current\`. Set
`AltiumSDKPath` explicitly to build against a different SDK directory.

If you have Altium Designer installed in a non-default location, pass the
installation root:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot $env:ALTIUM_ROOT
```

If multiple versions are installed, select the desired one explicitly. A build
against strong-named Dxp assemblies cannot load against older versions' unsigned Dxp
assemblies. `InstallToAltium.bat` builds against each detected installation's SDK;
the standalone installer packages the SDK build selected in Visual Studio. Test
the plugin in each intended Altium version.
