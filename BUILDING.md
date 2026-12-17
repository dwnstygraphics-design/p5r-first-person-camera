# Building First Person Camera

Requirements: .NET SDK 9.0 or newer (https://dotnet.microsoft.com/download), Windows, Linux or macOS.

```
cd p5r-first-person-camera   (repository root, or the "source" folder of the Nexus download)
dotnet build -c Release
```

The finished mod is written to `bin/mod/` (p5rpc.firstpersoncamera.dll, ModConfig.json and the
Reloaded libraries). Copy that folder's contents into `Reloaded-II/Mods/p5rpc.firstpersoncamera/`.

NuGet packages used (restored automatically): Reloaded.Memory.Sigscan 3.1.9,
Reloaded.Memory.SigScan.ReloadedII.Interfaces 1.2.0, Reloaded.Mod.Interfaces 2.4.0, Reloaded.SharedLib.Hooks 1.9.0.
