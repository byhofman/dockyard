<img src="branding/app-icon/icon.svg" alt="" width="96" height="96">

# Dockyard

**Your featherlight container development environment, fully managed and installed with one command.**

Docker without Docker Desktop, on Windows, macOS and Linux. One line installs Docker's own open-source engine, local Kubernetes with its networking, HTTPS and storage wired up, and every tool around them, and keeps all of it up to date from one place.

No account, no licence, free and open source (GPL 3.0). The tray and the dashboard are optional: without them Dockyard is the engines and the `dockyard` command, which suits a server or a machine without a desktop.

## Why Dockyard

- **Container-native: it hides nothing.** What Dockyard adds runs as ordinary containers from images you know: [CoreDNS](https://coredns.io) answers the names, [Traefik](https://traefik.io) routes HTTP and HTTPS, etcd holds what clusters publish, kind's [cloud-provider-kind](https://github.com/kubernetes-sigs/cloud-provider-kind) gives load balancers their addresses, [external-dns](https://github.com/kubernetes-sigs/external-dns) publishes a cluster's host names, and [Grype](https://github.com/anchore/grype) scans your images. Cluster add-ons are plain Helm releases. `docker ps` shows the containers, as does the dashboard with **Show Dockyard's containers**. Dockyard wires them together, so you don't have to.
- **It stays out of the way.** Its engine is a small Alpine image of its own with Docker's static binaries. The tray, the dashboard and the agent inside the engine are compiled to native code. An idle engine gives its memory back to your computer, and can stop until the next `docker` command.
- **Kubernetes is wired up for you.** kind clusters get load balancers on `127.0.0.1`, host names with HTTPS your browser trusts, storage every node shares, add-ons by ticking a box, and the images you just built without a registry.
- **Containers have names.** Every container answers at `http://<name>.dockyard.internal`, without publishing a port.
- **One place for updates.** The engine, the Docker CLI, Compose, Buildx, kind, kubectl, Helm and Dockyard itself, each with its version and its newest, updated with one click or one command.
- **The real thing.** `docker`, Compose and Buildx are Docker's own and work as usual, as do kind, kubectl and Helm.

![The dashboard: containers grouped by kind cluster and Compose project, with their ports, CPU and memory](branding/dashboard.png)

It runs on Windows 11 (x64) with Linux and Windows containers side by side, macOS 14 or newer on Apple silicon, and Linux (x86_64) on the machine's own Docker CE: see [what runs where](docs/reference.md#platforms).

## Install

**Windows 11**, in PowerShell:

```pwsh
irm https://raw.githubusercontent.com/byhofman/dockyard/main/install.ps1 | iex
```

**macOS** (Apple silicon, macOS 14 or newer) and **Linux** (x86_64):

```sh
curl -fsSL https://raw.githubusercontent.com/byhofman/dockyard/main/install.sh | sh
```

The line downloads the `dockyard` command, checks it and runs `dockyard setup`, which asks which optional components you want. Your system may ask for an administrator's approval.

> **Beta, not yet signed on Windows.** Dockyard's Windows builds don't have a code-signing certificate yet, so antivirus can block a new one.
> On Windows, Defender's rule against unknown executables may stop the downloaded command with *Access is denied*. To allow
> it, run this once in PowerShell **as administrator**, then run the one-liner again:
>
> ```pwsh
> Add-MpPreference -AttackSurfaceReductionOnlyExclusions "$env:USERPROFILE\Downloads\dockyard-windows-x64.exe"
> ```
>
> Setup changes nothing in Defender. When Windows blocks one of the files it installs, Dockyard names the file and the
> command that allows it; whether to is yours to decide. On a work device whose security is managed (Intune), a local
> exclusion may not count; ask your administrator to allow the file.

- **Update:** from the app. The tray and the dashboard tell you when updates are there, and **Update all** in **Settings › Updates & components** brings everything up to date; `dockyard update` does the same in a terminal. What you chose, and your images, containers and settings, stay.
- **Without a UI,** for a server or CI: add `--silent --without tray --without dashboard`. `--with` and `--without` add or remove any component (`tray`, `dashboard`, `compose`, `buildx`, `kind`, `kubectl`, `helm`, and on Windows `linux-engine`, `windows-engine`).

  ```sh
  curl -fsSL https://raw.githubusercontent.com/byhofman/dockyard/main/install.sh | sh -s -- --silent --without tray --without dashboard
  ```

  ```pwsh
  & ([scriptblock]::Create((irm https://raw.githubusercontent.com/byhofman/dockyard/main/install.ps1))) --silent --without tray --without dashboard
  ```
- **From Docker Desktop:** `dockyard import` copies images, volumes and containers, and Docker Desktop keeps them.
- **Uninstall:** `dockyard uninstall` keeps images and containers; `dockyard uninstall --remove-data` takes them too.

Every argument and exit code, installing the dashboard without the command, and the release downloads: [Install in detail](docs/reference.md#install-in-detail).

## Use

### Dashboard

- **Containers, Compose projects and kind clusters** in one list, with ports to click, live CPU and memory, logs side by side, and up, stop, restart, pull and down per project.
- **Files** inside containers, images and volumes, also in stopped containers and images without a shell; paths in a container's details open that folder or file.
- **Images, volumes, networks, builds and disk**, each with what uses it and what can go. **Scan** lists an image's known vulnerabilities.
- **Search everything** with `Ctrl+K` (`⌘K` on macOS).
- **Settings** sit behind the gear at the top right; the engine menu in the status bar starts, stops and switches engines.

![Two containers' logs side by side in the dashboard, scrolled together](branding/dashboard-logs.png)

Every section, setting and key: [The dashboard](docs/reference.md#the-dashboard).

### Tray

An icon in the tray or menu bar shows the engine's state. Click it to open the dashboard; right-click for Start and Stop, switching engines, the containers, the Kubernetes context and updates. See [The tray](docs/reference.md#the-tray).

### The dockyard command

It does from a terminal what the tray and the dashboard do; `dockyard --help` lists everything.

```sh
dockyard engine ls                      # the engines, whether they run, their version and containers
dockyard cluster create dev --workers 2 --addons metrics-server,traefik,cert-manager --storage nfs
dockyard cluster load dev myapp:1.0     # an image you built, into the cluster without a registry
dockyard image scan myapp:1.0 --fail-on high   # exits 3 for high or critical, for CI
dockyard settings set trusted-https on
dockyard update
dockyard ctx kind-dev                   # a shell pinned to one kube context (also dockctx)
```

Every `ls` takes `--format json` and `-q`. All commands and exit codes: [The dockyard command](docs/reference.md#the-dockyard-command).

### Kubernetes with kind

- **Clusters from the dashboard or one command**, with kind's config shown before it is made. Creating one adds its context to your kubeconfig; deleting it takes exactly that out again.
- **Load balancers:** a `type: LoadBalancer` service opens as `http://127.0.0.1:<port>`; fixed ports such as 8080 are optional.
- **Add-ons in one tick:** metrics-server, Traefik, cert-manager, VictoriaMetrics and [Headlamp](https://headlamp.dev).
- **Shared storage:** a folder on the engine or an NFS server, ReadWriteMany for every node and every cluster.
- **Ingress by name, with trusted HTTPS:** `shop.dev.dockyard.internal` reaches the cluster's ingress controller.
- **Upgrades** to the next Kubernetes minor version keep what runs in the cluster.
- **kubectl shortcuts** in the shells you choose: `k` with completion, `$do` and `$now`.

Details: [Kubernetes with kind](docs/reference.md#kubernetes-with-kind).

### Container domains and HTTPS

- `http://<container>.dockyard.internal`, and `http://<project>-<service>.dockyard.internal` for Compose, in your browser and in every container.
- **Trusted HTTPS** from a certificate authority of Dockyard's own, valid only for `dockyard.internal`, whose key stays on your computer.
- **Domains of your own:** `dockyard domain add dev.example.com` lets clusters publish under it.

How names get there: [Container domains](docs/reference.md#container-domains).

### Updates

**Settings › Updates & components** and `dockyard component ls` list every component with its version, its source and the newest. **Update all** or `dockyard update` brings everything. The tools come from winget, Homebrew or apt/dnf where they can, and Dockyard looks for updates every six hours. See [Components and updates](docs/reference.md#components-and-updates).

Before you rely on it, read the [known limits](docs/reference.md#known-limits).

## Issues and development

Something not working is a [GitHub issue](https://github.com/byhofman/dockyard/issues/new?template=bug.yml): **Report an issue** in the dashboard, or `dockyard issue`, fills in your version and OS. What is planned is in the [issues](https://github.com/byhofman/dockyard/issues), by milestone.

To build, you need the .NET SDK 10.0.403 or newer; `dotnet test --solution Dockyard.slnx` runs the tests. [tests/README.md](tests/README.md) has the test kinds, the filters, the install tests and the screens tool; [Building and releasing](docs/reference.md#building-and-releasing) has the release builds, and [How it fits together](docs/reference.md#how-it-fits-together) the parts.

## License

[GPL 3.0](LICENSE). The dashboard icons are [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (MIT, Microsoft); the Kubernetes logo is from [Simple Icons](https://simpleicons.org) (CC0), and Kubernetes is a trademark of The Linux Foundation.
