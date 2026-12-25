# Tests

Every test class carries a `Kind` and the `Component`s it covers, so a change runs only the tests it can break. Run the
components you touched while working, and the whole suite once, before merging.

```pwsh
# What a change to the engine menu can break
dotnet test --project tests/Dockyard.Dashboard.Tests --filter-trait "Component=EngineMenu"

# Everything that renders the window, or everything but it
dotnet test --project tests/Dockyard.Dashboard.Tests --filter-trait "Kind=Ui"
dotnet test --project tests/Dockyard.Dashboard.Tests --filter-not-trait "Kind=Ui"

# The whole suite, once, before merging (as the build workflow runs it)
dotnet test --solution Dockyard.slnx --filter-not-trait "Category=Install"
```

## Kinds

| Kind | What it is | Runs |
|---|---|---|
| `Unit` | Plain logic and view models, no I/O. | Always |
| `Ui` | The real window drawn headless: layout and overlap at narrow widths, focus and keyboard, the real click path. | Always |
| `Integration` | A real process, socket, pipe or file watcher of our own, on this machine only. | Always |
| `Architecture` | Source and reflection scans that hold a rule of the codebase. | Always |
| `Engine` | A real Docker engine (and kind for the cluster tests). Opt-in: `DOCKYARD_ENGINE_TESTS=1`, plus `DOCKYARD_TEST_ENDPOINT` or `DOCKYARD_TEST_KIND` naming a throwaway engine. | Opt-in |
| `RealCli` | The docker command installed on this machine, with a context that does not exist. Opt-in: `DOCKYARD_CLI_TESTS=1`. | Opt-in |
| `Keychain` | Adds a throwaway keychain to this Mac's keychain search list and removes it again. Opt-in: `DOCKYARD_KEYCHAIN_TESTS=1`. | Opt-in |
| `Install` | Installs Dockyard for real (`tests/Dockyard.InstallTests`, `Category=Install`). Opt-in: `DOCKYARD_INSTALL_TESTS=1`. See [Install tests](#install-tests). | Opt-in |

A class can carry more than one kind when it mixes them. The opt-in kinds sit on the test itself, never on the class
(`[OptInFact(OptIn.Engine)]`, `[OptInFact(OptIn.RealCli)]`, `[OptInFact(OptIn.Keychain)]`, from `tests/Shared/OptIn.cs`,
which also gives the test its `Kind` trait), so `--filter-trait Kind=RealCli` finds every such test and a plain `dotnet test`
never touches this machine's engine, images, docker config or keychains. The build workflow's Linux job, on a throwaway
runner, sets the engine and docker command ones.

The dashboard's screens are not tests: `dotnet run --project tools/Dockyard.Screens -- [--scale <n>] [--os macos|windows] <folder> [<name prefix>]` draws them, or those whose name starts with the prefix (`engine-menu`), over fictive data, light and dark, at the default and the minimum window size, as PNGs in that folder, for looking at; the README's screenshots in `branding/` come from it; `--scale 2` draws them at twice the pixels, sharp enough for a website; `--os windows` draws them on a Windows PC (title row, winget catalog, both engines, Windows paths) instead of a Mac, except the screens whose name names their platform (`setup-*` is a Mac install, `tools-windows`, `volume-*`, `engine-*`). The README, the website and other public shots are drawn with `--os windows`.

## Components

| Project | Components |
|---|---|
| Dashboard | `Builds`, `CliContext`, `ClusterAddons`, `ClusterLifecycle`, `ClusterStorage`, `Clusters`, `CodeEditor`, `Compose`, `Containers`, `Controls`, `Dialogs`, `Domains`, `EngineMenu`, `ExternalEdit`, `Failures`, `FileBrowser`, `GlobalSearch`, `HeaderRow`, `Images`, `Kubeconfig`, `ListSort`, `LoadBalancer`, `Logs`, `Networks`, `Notices`, `PanelLayout`, `PathLinks`, `Registries`, `ReportIssue`, `Selection`, `Settings`, `Setup`, `Shell`, `Store`, `Theme`, `Tools`, `Volumes` |
| Setup | `BackgroundDuties`, `ClusterWants`, `ComponentIds`, `ComponentRules`, `DashboardChoice`, `Elevation`, `EngineConfig`, `EngineUpdate`, `Failures`, `HostDns`, `Hosts.Linux`, `Hosts.Mac`, `Hosts.Windows`, `Https`, `Kubeconfig`, `Pipes`, `Registries`, `ReportIssue`, `ResourceSaver`, `Settings`, `Setup`, `ShellProfiles`, `Tools`, `Tray`, `TrayInstance`, `Updates` |
| Agent | `Agent.ClusterServices`, `Agent.Control`, `Agent.DiskTrim`, `Agent.Domains`, `Agent.NameServices`, `Agent.Network`, `Agent.Paths`, `Agent.Ports`, `Agent.Proxy`, `Agent.ResourceSaver`, `Agent.SwiftContract`, `Agent.WindowsEngine`, `Agent.Wire`, `Hosts.Linux` |
| Engine | `Engine.Client`, `Engine.Contexts`, `Engine.Failures`, `Engine.Files`, `Engine.Importer`, `Engine.Logs`, `Engine.Scanner`, `Engine.Transport` |
| Cli | `Cli`, `Cli.Clusters`, `Cli.Contexts`, `ReportIssue`, `Settings`, `Setup` |
| Tray | `Tray` |
| InstallTests | `Hosts.Linux`, `Hosts.Mac`, `Hosts.Windows` |

A component is a part of the app that can be tested on its own, named as the code names it. Rules over the whole codebase (layering, one type per file, the docs and script layout) and the tests of the test helpers are `Kind=Architecture` or `Unit` with no component, and run with the full suite.

A component that spans projects (`Settings`, `ReportIssue`, `Kubeconfig`, `Failures`, `Hosts.Linux`) runs across them with
`dotnet test --solution Dockyard.slnx --filter-trait "Component=Settings"`.

Tests that must not run at the same time share a named collection (`[Collection(...)]`), such as the install tests'
`Machine`; nothing serialises a whole project.

## Install tests

The install tests (`tests/Dockyard.InstallTests`, `Category=Install`) run `dockyard setup`, `component`, `uninstall`, the dashboard and Docker, kind and kubectl against a real machine, so a release never waits for them and `dotnet test` skips them: they run only with `DOCKYARD_INSTALL_TESTS=1`, and every build job filters them out with `--filter-not-trait "Category=Install"`.

On GitHub, tick the systems to run on (`windows`, `macos`, `linux`, and `vm` for the VM image test); an empty `version` builds the ref, and `-f version=0.12.0` installs that CLI release instead:

```sh
gh workflow run install-tests -f windows=true
```

On your own Windows PC (from an administrator PowerShell) or Mac, against a local build with the other assets next to it, or against a release:

```pwsh
$env:DOCKYARD_INSTALL_TESTS = "1"
$env:DOCKYARD = "C:\build\dockyard-windows-x64.exe"   # or DOCKYARD_VERSION=0.12.0 for a release
$env:DOCKYARD_ASSETS = "C:\build"                        # passed as --assets
dotnet test --project tests/Dockyard.InstallTests --filter-trait "Category=Install"
```

On a Mac the same with `export`, and `dockyard-macos-arm64` in place of the exe. A Mac run installs into a throwaway home; `DOCKYARD_INSTALL_BOOT=1` also boots the VM and runs a kind cluster, and `DOCKYARD_INSTALL_ADMIN=1` lets setup change system files (the resolver, the trust store).

**A local run installs Dockyard on that machine, with its engine, the CA and the name routing, and removes it again at the end** (images and volumes stay, and the WSL distro on Windows). A run that fails midway leaves it installed: `dockyard uninstall`.
