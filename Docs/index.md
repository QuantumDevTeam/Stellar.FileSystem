# Stellar.FileSystem

File system of the engine

A `CoreModule` module of [StellarEngine](prometheus:stellar-engine). Its documentation is on the [docs site](prometheus:stellar-filesystem), built from the Markdown files of `Docs/`; the whole engine, with every module, is on the [site of the engine](prometheus:stellar-engine).

## Using it

Add `Stellar.FileSystem` to `Dependencies` of your module or project descriptor, then:

```powershell
stellar modules sync
```

```csharp
using var files = VirtualFileSystem.CreateDefault();
files.Mount(new DomainMount("assets", DomainScheme.Directory, assetsDirectory));
files.Mount(new DomainMount("mods", DomainScheme.Directory, modsDirectory));
files.Mount(new DomainMount("game", DomainScheme.Overlay, "mods,assets"));

var level = files.ReadAllText(FilePath.Parse("game://levels/1.json"));
```

The code names domains, never places of the machine: those are given once, when the runtime mounts the domains.

## Drivers

| Scheme | Source | What it can do |
|---|---|---|
| `dir` | A full path of a directory | Everything; `readonly=true` reads only. Links out of the directory are refused (`links=follow` allows them); atomic writes go beside the file as `*.stellar-tmp` |
| `asm` | The name of an assembly | Reads embedded resources at their logical names, without a copy; `prefix=` takes a part of them |
| `mem` | Not used | Everything, in memory: a write becomes the file when its stream closes |
| `overlay` | Domains, first wins: `mods,dlc,base` | Reads the first layer that has a file; `write=<layer>` sends writes there, copying a file of a lower layer up first |

A driver of another scheme (an archive, a network, a world of a game) implements `IFileDriver` and is registered
with `AddDriver` (the catalog `Drivers`); the contracts are in `Stellar.Kernel.FileSystem`.

## Settings

The module has its own: the `Runtime` section of `Stellar.FileSystem.stellar.project`, baked into the module. A game
changes them with keys `Stellar.FileSystem:<Setting>` in the `Runtime` section of its `.stellar.project`, or on the
command line (`--stellar:Stellar.FileSystem:AssetsFolder=Content`), which wins.

| Setting | Default | What it is |
|---|---|---|
| `AssetsFolder` | `Assets` of the application | The folder of `assets://`, relative to the application or full |
| `ResourcesFolder` | `Resources` of the application | The folder of `resources://`, relative to the application or full |

A folder nobody named may be missing; one named must be there.

## Working on it

```powershell
stellar modules build Stellar.FileSystem --tests
```

See [the README](https://github.com/QuantumDevTeam/Stellar.FileSystem#readme) for the layout of the module.
