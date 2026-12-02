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
| `Install` | Installs Dockyard for real (`tests/Dockyard.InstallTests`, `Category=Install`). Opt-in: `DOCKYARD_INSTALL_TESTS=1`. See the README. | Opt-in |

A class can carry more than one kind when it mixes them; the opt-in kinds sit on the test itself (`[OptInFact(OptIn.Engine)]`,
`[OptInFact(OptIn.RealCli)]`, from `tests/Shared/OptIn.cs`), so a plain `dotnet test` never touches this machine's engine,
images or docker config. The build workflow's Linux job, on a throwaway runner, sets both.

The dashboard's screens are not tests: `dotnet run --project tools/Dockyard.Screens -- <folder>` draws them as PNGs.

## Components

| Project | Components |
|---|---|
| Dashboard | `Builds`, `CliContext`, `ClusterAddons`, `ClusterLifecycle`, `ClusterStorage`, `Clusters`, `CodeEditor`, `Compose`, `Containers`, `Controls`, `Dialogs`, `Domains`, `EngineMenu`, `ExternalEdit`, `Failures`, `FileBrowser`, `GlobalSearch`, `Images`, `Kubeconfig`, `Layering`, `Layout`, `LoadBalancer`, `Logs`, `Networks`, `Notices`, `PathLinks`, `Registries`, `ReportIssue`, `Selection`, `Settings`, `Setup`, `Shell`, `Sorting`, `Store`, `TestHarness`, `Theme`, `Tools`, `Volumes` |
| Setup | `BackgroundDuties`, `ClusterWants`, `Components`, `Docs`, `Elevation`, `EngineConfig`, `Failures`, `GuestStep`, `HostDns`, `Hosts.Linux`, `Hosts.Mac`, `Hosts.Windows`, `Https`, `Kubeconfig`, `Layering`, `Pipes`, `Registries`, `ReportIssue`, `ResourceSaver`, `Scripts`, `Settings`, `Setup`, `ShellProfiles`, `Tray`, `Updates` |
| Agent | `Agent.ClusterServices`, `Agent.Control`, `Agent.Domains`, `Agent.Network`, `Agent.Paths`, `Agent.Ports`, `Agent.Proxy`, `Agent.ResourceSaver`, `Agent.SwiftContract`, `Agent.WindowsEngine`, `Agent.Wire` |
| Engine | `Engine.Client`, `Engine.Contexts`, `Engine.Failures`, `Engine.Files`, `Engine.Importer`, `Engine.Logs`, `Engine.Scanner`, `Engine.Transport` |
| Cli | `Cli`, `Cli.Clusters`, `Cli.Contexts`, `ReportIssue`, `Settings`, `Setup` |
| Tray | `Tray` |
| InstallTests | `Hosts.Linux`, `Hosts.Mac`, `Hosts.Windows`, `Install.Gate` |

A component that spans projects (`Settings`, `ReportIssue`, `Kubeconfig`, `Failures`) runs across them with
`dotnet test --solution Dockyard.slnx --filter-trait "Component=Settings"`.

Tests that must not run at the same time share a named collection (`[Collection(...)]`), such as the install tests'
`Machine`; nothing serialises a whole project.
