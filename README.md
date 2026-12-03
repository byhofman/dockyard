<img src="branding/app-icon/icon.svg" alt="" width="96" height="96">

# Dockyard

Docker without Docker Desktop, on Windows, macOS and Linux. One line installs Docker's own open-source engine, local Kubernetes with its networking, HTTPS and storage wired up, and every tool around them, and keeps all of it up to date from one place.

No account, no licence, free and open source (MIT). The tray and the dashboard are optional: without them Dockyard is the engines and the `dockyard` command, which suits a server or a machine without a desktop.

**Why Dockyard**

- **It stays out of the way.** Its engine is a small Alpine image of its own with Docker's static binaries. The tray, the dashboard and the agent inside the engine are compiled to native code. An idle engine gives its memory back to your computer, and can stop until the next `docker` command.
- **Container-native: it hides nothing.** What Dockyard adds runs as ordinary containers from images you know: [CoreDNS](https://coredns.io) answers the names, [Traefik](https://traefik.io) routes HTTP and HTTPS, etcd holds what clusters publish, kind's [cloud-provider-kind](https://github.com/kubernetes-sigs/cloud-provider-kind) gives load balancers their addresses, [external-dns](https://github.com/kubernetes-sigs/external-dns) publishes a cluster's host names, and [Grype](https://github.com/anchore/grype) scans your images. Add-ons are plain Helm releases. `docker ps` shows the containers, as does the dashboard with **Show Dockyard's containers**; `kubectl` and `helm list -A` show what went into a cluster. Dockyard wires it all together, so you don't have to.
- **Kubernetes is wired up for you.** kind clusters get load balancers on `127.0.0.1`, host names with HTTPS your browser trusts, storage every node shares, add-ons by ticking a box, and the images you just built without a registry.
- **Containers have names.** Every container answers at `http://<name>.dockyard.internal`, without publishing a port.
- **One place for updates.** The engine, the Docker CLI, Compose, Buildx, kind, kubectl, Helm and Dockyard itself, each with its version and its newest, updated with one click or one command.
- **The real thing.** `docker`, Compose and Buildx are Docker's own and work as usual, as do kind, kubectl and Helm.

![The dashboard: containers grouped by kind cluster and Compose project, with their ports, CPU and memory](branding/dashboard.png)

## What you get

### Light on your computer

- **Dockyard's own engine image** on Windows and macOS: Alpine with Docker's static engine, Compose and Buildx, and Dockyard's agent, every download checked against a SHA-256 kept in the repository. On Windows it is a small WSL distro, on macOS a VM on Apple's Virtualization.framework.
- **Engines start when they are needed.** The Windows engine is a service started on demand. Switching between the Linux and the Windows engine stops the other one, unless you turn that off.
- **Memory goes back when the engine is idle.** Once no container of yours has run and no docker command was connected for 5 minutes, the Linux engine drops its page cache, so `vmmemWSL` or the Mac's VM shrinks again. **Stop the engine when idle** (off by default) also stops it after 30 minutes to 4 hours; the next docker command starts it again. Your `.wslconfig` is left alone.
- **Only the services you use run.** `dockyard-dns`, `dockyard-proxy` and `dockyard-etcd` use upstream images pinned by digest. Turn container domains off and the proxy and etcd go; the load balancer runs only while a cluster wants one.
- **The dashboard closes to the background** and opens again at once, and updates from the engine's events.

### The same on Windows, macOS and Linux

| | Windows 11 (x64) | macOS 14 or newer (Apple silicon) | Linux (x86_64) |
|---|---|---|---|
| Linux containers | Dockyard's WSL distro | Dockyard's VM, with Rosetta for `linux/amd64` images | The machine's own Docker CE |
| Windows containers | Yes, next to the Linux ones (ltsc2025, process isolation) | No | No |
| Tools from | winget | Homebrew | Docker's, Kubernetes' and Helm's apt or dnf repositories; kind from Dockyard |
| Memory back when idle | Yes | Yes | Not needed: there is no VM |
| Tray, dashboard, command | All three | All three | All three |

kind clusters, container domains and the build history are the Linux engine's: on Windows they work with the `linux` context, the default.

### Kubernetes with kind, ready to use

- **Clusters from the dashboard or one command:** workers, Kubernetes version, storage, load balancer and add-ons, with kind's cluster config shown before it is made. Creating one adds its context to your kubeconfig; deleting it takes exactly that out again.
- **Load balancers:** a `type: LoadBalancer` service gets an address, and its ports open as `http://127.0.0.1:<port>` links. Fixed ports such as 8080 are optional per cluster.
- **Add-ons in one tick:** metrics-server, Traefik, cert-manager, VictoriaMetrics and the [Headlamp](https://headlamp.dev) web UI, installed with Helm at versions fixed per Dockyard release. Add or remove them on a running cluster.
- **Shared storage:** a folder on the engine or an NFS server, as a ReadWriteMany storage class that every node and every cluster can use.
- **Your own images without a registry:** **Load into cluster…** or `dockyard cluster load dev myapp:1.0`.
- **Ingress by name, with trusted HTTPS:** `shop.dev.dockyard.internal` reaches the cluster's ingress controller, and cert-manager's `dockyard` ClusterIssuer gives it a certificate your browser already trusts.
- **Upgrades:** **Upgrade…** saves what runs in a cluster, makes it again on the next Kubernetes minor version and puts it back.

### Container domains and HTTPS

- `http://<container>.dockyard.internal` and `http://<project>-<service>.dockyard.internal` for Compose, in your browser and in every container, without publishing a port.
- **Trusted HTTPS** from a certificate authority of Dockyard's own, valid only for `dockyard.internal`, whose key stays on your computer.
- **Domains of your own:** `dockyard domain add dev.example.com` lets clusters publish under it, with a certificate authority for that domain alone.

### A dashboard that saves you clicks

- **Containers, Compose projects and kind clusters** in one list, with ports to click, live CPU and memory, and up, stop, restart, pull and down per project. Sort by type, name, image or state.
- **Logs side by side**, with timestamps, scrolled together by time.
- **Files** inside containers, images and volumes: read, edit, download and upload, also in stopped containers and images without a shell.
- **Paths that lead somewhere:** a path in a container's details opens that folder or file, a named volume opens its files, and a bind mount opens its folder on your computer.
- **Search everything** with `Ctrl+K` (`⌘K` on macOS): containers, projects, images, volumes, networks and clusters at once.
- **Vulnerability scans on demand:** **Scan** on an image lists its known vulnerabilities by severity, found by [Grype](https://github.com/anchore/grype) in a container.
- **Compose files** edited with a live check, then applied. **Builds** from BuildKit's history, step by step with their logs.
- **The engine menu** in the status bar starts, stops and switches engines. **daemon.json** is edited with a check, and the previous one comes back if the engine does not start.
- **Day or night** with one button, and registry logins that work on the command line too.

![Two containers' logs side by side in the dashboard, scrolled together](branding/dashboard-logs.png)

### Updates for the whole environment

- **Settings › Updates & components** and `dockyard component ls` list every component with its version, its source and the newest version. **Update all** or `dockyard update` brings everything.
- The tools come from winget, Homebrew or apt/dnf where they can, so they also update the way the rest of your computer does. Without a package manager, Dockyard uses its own pinned downloads.
- The tray, or the dashboard without it, looks for updates every six hours. Your images, containers and settings stay.

### At home in a terminal

- **The `dockyard` command** does everything the tray and the dashboard do: setup, updates, engines, clusters, domains and settings, with `--format json` and `-q` for scripts.
- **`dockyard ctx dev`** (or `dockctx dev`) opens a shell pinned to one kube context, and your current context stays as it is.
- **kubectl shortcuts** in the shells you choose: `k` with completion, `$do` and `$now`, as the Kubernetes exams have them.
- **Testcontainers** finds the Linux engine without extra setup on Windows and macOS.
- **`dockyard image scan myapp:1.0 --fail-on high`** exits with 3 for CI.

## Install

Run one line. It downloads the `dockyard` command and runs `dockyard setup`, which asks in the terminal which optional components you want and sets up everything, including what Docker needs from your system. When you choose the dashboard, setup opens it at **Settings › Updates & components** once it is done, with every component and its version.

**Windows 11**, in PowerShell:

```pwsh
irm https://raw.githubusercontent.com/byhofman/dockyard/main/install.ps1 | iex
```

**macOS** (Apple silicon, macOS 14 or newer) and **Linux** (x86_64):

```sh
curl -fsSL https://raw.githubusercontent.com/byhofman/dockyard/main/install.sh | sh
```

> **Beta, not yet signed on Windows.** Dockyard's Windows builds don't have a code-signing certificate yet, so antivirus can block a new one.
> On Windows, Defender's rule against unknown executables may stop the downloaded command with *Access is denied*. To allow
> it, run this once in PowerShell **as administrator**, then run the one-liner again:
>
> ```pwsh
> Add-MpPreference -AttackSurfaceReductionOnlyExclusions "$env:USERPROFILE\Downloads\dockyard-windows-x64.exe"
> ```
>
> Setup excludes the files it installs by itself. On a work device whose security is managed (Intune), a local exclusion
> may not count; ask your administrator to allow the file.

The line only reads `components.json` to find the command's latest release, downloads the command, checks it against that release's `SHA256SUMS` and runs `dockyard setup`. Your system may ask for an administrator's approval during setup, and if Windows has to restart, Dockyard carries on by itself afterwards.

Run the same line again at any time: setup brings what is installed up to date and keeps what you chose. Your images, containers and settings stay. `dockyard import` copies images, volumes and containers from Docker Desktop, which keeps them (**Import…** in **Settings › Updates & components** does the same). `dockyard uninstall` removes Dockyard and keeps images and containers; `dockyard uninstall --remove-data` takes them too.

Dockyard is two apps that stand on their own: the **`dockyard` command** and the **dashboard**. Each carries the whole setup, installs and removes the other components, and can be installed or uninstalled without the other. The one-liner starts with the command because it is a small download that needs no display; see [The dashboard on its own](#the-dashboard-on-its-own) for the other way round.

## Without a UI

Dockyard works without the tray and the dashboard at all: the engine, the docker CLI and the `dockyard` command, for a server, a CI machine or anyone who lives in a terminal. Add `dockyard setup`'s arguments to the same line:

```pwsh
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/byhofman/dockyard/main/install.ps1))) --silent --without tray --without dashboard
```

```sh
curl -fsSL https://raw.githubusercontent.com/byhofman/dockyard/main/install.sh | sh -s -- --silent --without tray --without dashboard
```

Everything the dashboard does has a command (see [The dockyard command](#the-dockyard-command)). Without `--with` and `--without`, a new install gets everything and an existing install keeps what it has.

These are setup's arguments:

| Argument | Meaning |
|---|---|
| `--silent` | Do not ask: install, or bring what is installed up to date. Progress goes to the console. Needs no display or terminal. |
| `--with <names>` | Add components, comma separated or repeated, also on an existing install: `tray`, `dashboard`, `compose`, `buildx`, `kind`, `kubectl`, `helm`, and on Windows `linux-engine`, `windows-engine`. |
| `--without <names>` | Leave them out, or remove them, also when the package manager brought them. Asking for a required one or for the last engine exits 2 and changes nothing. With `--remove-data`, an engine's images go too. A later run leaves a tool that stayed out alone, also one you installed yourself. |
| `--source dockyard`, `--source package-manager` | Where the tools come from: Dockyard's own pinned downloads, or winget, Homebrew or apt/dnf (the default). Remembered for later runs. |
| `--kubectl-shell` | Add the kubectl shell setup (`k`, completion, `$do`, `$now`; `@do` and `@now` in PowerShell). `dockyard settings set kubectl-shell off` takes it out. |
| `--shells <ids>` | The shells that get the kubectl setup and `dockctx`, comma separated, as `dockyard settings describe shells` lists them: `pwsh`, `powershell`, `bash`, `zsh`, `fish`, `wsl:<distro>`. Remembered; a shell left out loses both. |
| `--no-start` | Do not start Dockyard afterwards. |
| `--assets <folder>` | Take Dockyard's own release files (image, tray, dashboard, packages, the macOS app, the VM helper) from this folder instead of downloading them, for an install without internet or a build before its release. They are not checked, so only name a folder you filled yourself. |
| `--trust-https` | Add Dockyard's own certificate to the trust store, for HTTPS on container domains. |
| `--open-dashboard` | Open the dashboard at Settings › Updates & components when done. |

The exit code is `0` when done, `1` on failure with the reason on stderr, `2` for wrong arguments, and `3010` when Windows has to restart to finish. A silent install still needs administrator rights at some point: on Windows run it elevated to skip the prompt, on Linux run it as root or with passwordless sudo. On macOS it shows no prompt at all: without passwordless sudo it leaves out the `docker` entry on the PATH, `/usr/local/bin/dockyard` and Rosetta, says so, and running `dockyard setup` later with an administrator's approval adds them.

### The dashboard on its own

The dashboard takes the same arguments as `dockyard setup`. Without the command at all, in a script or from a download of the dashboard's release:

```sh
dockyard-dashboard --setup --silent --without cli
```

```pwsh
.\dockyard-dashboard.exe --setup --silent --without cli
```

Setup then installs the dashboard, the tray and the engine, and no `dockyard` command, and it is the dashboard that updates and removes them later. `--with cli` adds the command to such an install, and `--without cli` takes it out of one that has it; `dockyard-dashboard --component remove cli` does the same. The exit codes are the command's.

### Without the one-liner

Each release of the command (tagged `cli/v<version>`, and marked as the latest release) has `dockyard-windows-x64.exe` for Windows, `dockyard-macos-arm64` for macOS and `dockyard-linux-x64` for Linux: download it and run `dockyard setup`. The same release carries `dockyard-host-macos-arm64` (the signed VM helper for a Mac without the dashboard), the `dockyard` deb and rpm (the command) and `Dockyard-<version>-linux-x64.tar.gz` for distributions without apt or dnf.

The dashboard has releases of its own (`dashboard/v<version>`): `Dockyard.Dashboard.zip` for Windows, `Dockyard-<version>-macos.zip` and `.dmg` (`Dockyard.app`: the dashboard and the VM helper, with neither the tray nor the command inside), `dockyard-dashboard-<version>-linux-x64.tar.gz`, and the `dockyard-dashboard` deb and rpm, which do not depend on `dockyard`. The tray has releases of its own too (`tray/v<version>`): `Dockyard.Tray.zip` for Windows, `Dockyard-Tray-<version>-macos.zip` (`Dockyard Tray.app`), `dockyard-tray-<version>-linux-x64.tar.gz`, and the `dockyard-tray` deb and rpm; neither app carries a copy, so a tray fix is a tray release alone. Set `DOCKYARD_VERSION` to have the one-liner take a particular version of the command. On macOS both apps, the disk image, the command and its VM helper are signed with a Developer ID and notarized, so macOS opens them without asking and keeps the permissions you gave Dockyard across updates. Setup only ever puts an app in place or removes it as a whole and never changes one that is installed, so that signature stays valid.

## Components and updates

`dockyard setup` asks which optional components to install. Afterwards the dashboard's **Settings › Updates & components**, and `dockyard component ls` in a terminal, list every component in groups (Dockyard, Docker, Kubernetes) with its version, where it came from (winget, Homebrew, apt, dnf or Dockyard's own download), the newest version and **Update to** it, plus **Add** or **Remove** where that is possible. Each row says what it needs or why it cannot go. The dashboard's **Settings** (the gear at the top right) and `dockyard settings` show the same settings.

| Component | | |
|---|---|---|
| `dockyard` command | Optional app | A terminal app with the whole setup; see [The dockyard command](#the-dockyard-command). One of the two apps has to stay |
| Tray | Optional | An icon and its menu, no window, with a Kubernetes context submenu that switches the kubectl context; an app of its own on every OS, with its own release, one copy per machine |
| Dashboard | Optional app | The only Dockyard window: containers, clusters, Setup and Settings. Installs everything on its own, without the command |
| Docker Compose, Docker Buildx | Optional | Need the Docker CLI |
| kind | Optional | Kubernetes clusters in containers, on the Linux engine |
| kubectl, Helm | Optional | The Kubernetes command line, and the charts a cluster's add-ons are |
| Windows engine, Linux engine (Windows) | Optional, one has to stay | Removing keeps its images; adding it again brings them back |
| Docker CLI | Required | Everything else goes through it |
| Docker Engine (macOS VM, Linux) | Required | The only engine there. On Linux, Docker stays yours to remove with your package manager |

What you removed stays removed when you run setup again or update.

Dockyard's own parts are released on their own, each with its own version: the `dockyard` command, the tray, the dashboard and the engine image. A fix to one of them does not wait for a release of everything.

The tray, or the dashboard when there is no tray, looks for updates by itself every six hours. A blue dot on the tray's icon and its tooltip say one is there; `dockyard update` or **Update all** in the dashboard's **Settings › Updates & components** brings everything, Dockyard itself last, and `dockyard update <component>` or **Update** on its row brings one. When the dashboard or the tray would replace itself, a `dockyard` command of its own does that step and the app closes meanwhile. Newest means the highest version by semver, so a fix released for an older version is never offered over a newer one. Betas and release candidates are left out unless **Include prereleases** is on, in the dashboard's **Settings › Updates & components** or with `dockyard settings set include-prereleases on`; turning it off again keeps what is installed until a release is newer than it.

The command-line tools (the Docker CLI, Compose, Buildx, kind, kubectl and Helm) come from the system's package manager wherever it has them: winget on Windows, Homebrew on macOS, and on Linux the Docker, Kubernetes and Helm apt or dnf repositories. They then update the way everything else on the computer does (`winget upgrade`, `brew upgrade`, `apt upgrade`), and Dockyard's **Update** offers what the package manager has. Where there is no package manager, where it fails, or when you choose **Dockyard** as the **Download source** in setup or the dashboard's **Settings › Updates & components**, the source is Dockyard: its own pinned downloads. In a terminal both take the same two words: `--source dockyard` or `--source package-manager` for setup, and `dockyard settings set source dockyard` or `package-manager` afterwards. On Windows, winget installs them for all users (`C:\Program Files\WinGet`), and Defender's prevalence rule gets an exclusion for exactly those files, so a brand-new release of a tool is not blocked.

Everything Dockyard downloads itself (its own downloads of those tools, the engines and the credential helpers) has its version fixed per Dockyard release and is checked against a SHA-256 kept in Dockyard (`image/versions.env`, `image/versions.sha256`), so a replaced file upstream is refused. A new Dockyard release is what moves them.

### Shell helpers

With kubectl comes an optional shell setup (**kubectl shortcuts in my shell**, `--kubectl-shell`): `k` for kubectl with its completion, `$do` for `--dry-run=client -o yaml` and `$now` for `--force --grace-period 0`, as the Kubernetes exams have it; in PowerShell you splat them, `kubectl run web --image nginx @do`. It is a marked block in the profiles of the shells chosen under **Shells** in the dashboard's Settings (`dockyard settings set shells pwsh,bash`, or `--shells` for setup, which also asks on a new install), and Dockyard takes it out again when you turn it off or take a shell off the list. The shells on offer are those installed or with a profile: PowerShell 7, Windows PowerShell 5, Git Bash and each WSL distro on Windows; bash, zsh, fish and PowerShell on macOS and Linux. Until you choose, they are the system's own (both PowerShells, zsh on macOS, bash on Linux) and those that already have a profile. A WSL distro gets the block in its user's login shell (`.bashrc`, `.zshrc` or fish's `config.fish`), and only the kubectl setup, since `dockctx` needs the `dockyard` command.

`dockyard ctx <context>`, or `dockctx <context>`, starts a new shell pinned to one kube context without changing the current one in `~/.kube/config`: it gets `KUBECONFIG` pointing at a private copy that holds only that context, with its certificates inlined, and `DOCKYARD_CONTEXT` set to the name, and the copy is deleted when the shell exits. Without a name it offers the contexts; without a terminal it lists them and exits with 2. The tray's **Open a shell on…** submenu opens a terminal running the same command. `dockctx` is a marked block of its own in the same profiles as the kubectl setup, written while the `dockyard` command is installed; `dockyard settings set dockctx off`, or **One cluster per terminal (dockctx)** in the dashboard's Settings, takes it out.

Setup points [Testcontainers](https://testcontainers.com) at Dockyard through `~/.testcontainers.properties`: on Windows at the Linux engine's pipe, and on macOS at Dockyard's socket when no other Docker app has `/var/run/docker.sock` and the file is not there yet.

## What it sets up

**Windows.** WSL if it is missing, the Windows `Containers` feature, Docker's static engine in `C:\Program Files\Docker`, the docker CLI with compose and buildx, kind, kubectl and helm from winget (for all users; `~/.docker/config.json` gets winget's folder in `cliPluginsExtraDirs` so `docker compose` finds it), Dockyard itself in `C:\Program Files\Dockyard` (`bin\dockyard.exe` on the PATH when the command is chosen, `dockyard-tray.exe`, `dockyard-dashboard.exe` and `dockyard-host.exe`), the `docker` service started on demand, a small `dockyard` WSL distro for Linux containers, the `linux` and `win` docker contexts, Defender exclusions for Dockyard, mirrored WSL networking unless you chose otherwise in `.wslconfig`, and autostart at logon.

| Context | Engine | Endpoint |
|---|---|---|
| `linux` (default) | Docker in the `dockyard` WSL distro (Alpine with Docker's static binaries) | `npipe:////./pipe/dockyard_linux` |
| `win` | `dockerd.exe` Windows service (ltsc2025 images, process isolation) | `npipe:////./pipe/docker_windows` |

The Linux engine has no open port on Windows: `dockyard-host`, a small background process of yours that starts at logon, keeps it running and serves it on a named pipe only you can open, and passes it to the distro with a secret only you can read. Tools that need `DOCKER_HOST` use that pipe. There is no TCP port, because every user of the PC and any web page could reach it.

Bind mounts of Windows folders work as you would write them: `docker run -v C:\src:/src` and Compose's `./src:/src` reach the Linux engine as `/c/src`, which the engine links to the drive.

**macOS.** Docker's `docker` CLI with compose and buildx, kind, kubectl and helm, from Homebrew when it is there, Rosetta for `linux/amd64` images, a small Linux VM on Apple's Virtualization.framework in `~/.dockyard`, the `dockyard` docker context, `docker`, `kind`, `kubectl` and `helm` on the PATH through `/usr/local/dockyard/bin` (small scripts that run your copy for your account only, or Homebrew's), `~/Applications/Dockyard.app` when the dashboard is chosen (the dashboard, the VM helper and the VM files), `~/Applications/Dockyard Tray.app` and a login item for it when the tray is chosen, the `dockyard` command as an app of its own in `~/.dockyard/cli` (linked from `/usr/local/bin/dockyard`), with the helper and the VM files in `~/.dockyard` when there is no dashboard, and `dockyard-host`, which runs the VM under a LaunchAgent of its own (`com.byhofman.dockyard.host`), so the engine keeps running when the tray and the dashboard are closed, with `gvproxy` in `~/.dockyard/bin` as the VM's network: the VM's connections are your own, so they follow your VPN, and Cloudflare WARP and other DNS proxies keep working next to it. It makes `/var/run/docker.sock` point at the engine unless another Docker app has it, and `docker login` keeps credentials in the Keychain. In the VM: `/Users`, `/Volumes` and the temp folders are shared at the same paths, so `-v $PWD:/app` works; published ports reach `127.0.0.1`, and so do servers in `--network host` containers; memory the guest does not use goes back to macOS.

**Linux.** Docker CE with buildx and compose from Docker's repository on Debian, Ubuntu, Fedora, RHEL and their derivatives, or from the distribution on Arch and openSUSE; kubectl from the Kubernetes project's apt or dnf repository and helm from Helm's apt repository or Fedora's own, with kind (and the others where there is neither apt nor dnf) as Dockyard's own copy in `/usr/local/bin`; the Dockyard packages, one per app and none needing another (`dockyard` with the command in `/usr/lib/dockyard`, `/usr/bin/dockyard` being the command, `dockyard-dashboard` with the dashboard in `/usr/lib/dockyard-dashboard`, and `dockyard-tray` with the tray in `/usr/lib/dockyard-tray`), or the same folders in `~/.local/lib` on distributions without apt or dnf; the engine started on demand; `dockyard-host.service`, which comes and goes with the engine; docker access for you right away; the tray with its GNOME extension where needed, started at login.

## How it fits together

```mermaid
flowchart LR
  subgraph Computer["Your computer"]
    CLI["dockyard command<br/>installs, updates, settings"]
    Tray["Tray<br/>icon and menu"]
    Dashboard["Dashboard<br/>containers, clusters, Setup, Settings"]
    Host["dockyard-host<br/>keeps the engine running,<br/>docker pipe or socket, relays"]
  end
  subgraph Engine["Linux engine: WSL distro, macOS VM or the Linux host itself"]
    Docker["dockerd"]
    Agent["dockyard-agent"]
    subgraph Group["Dockyard group"]
      DNS["dockyard-dns<br/>CoreDNS"]
      Proxy["dockyard-proxy<br/>Traefik"]
      Etcd["dockyard-etcd"]
      CPK["dockyard-cloud-provider-kind"]
      NFS["dockyard-nfs"]
    end
    Yours["Your containers"]
    subgraph Kind["A kind cluster"]
      ExtDNS["external-dns"]
      CM["cert-manager<br/>ClusterIssuer dockyard"]
      CSI["NFS CSI driver"]
      Ingress["Ingress controller"]
    end
  end
  CLI -- "installs, starts, stops" --> Host
  CLI -- "settings, certificate" --> Agent
  CLI -- "installs" --> Tray
  CLI -- "installs" --> Dashboard
  Tray -- "engine, updates" --> Host
  Dashboard -- "docker API" --> Host
  CLI -- "cluster" --> Host
  Host -- "docker API, relays" --> Docker
  Docker --> Yours
  Docker --> Kind
  Agent -- "watches" --> Docker
  Agent -- "starts, writes config" --> DNS
  Agent -- "starts, writes routes" --> Proxy
  Agent -- "reads published names" --> Etcd
  ExtDNS -- "publishes Ingress hosts" --> Etcd
  CSI -- "volumes" --> NFS
  CPK -- "LoadBalancer addresses" --> Ingress
  Proxy -- "cluster names" --> Ingress
  CLI -- "cluster CA" --> CM
  Dashboard -- "cluster CA" --> CM
```

- **The `dockyard` command** installs, updates and removes every component, holds the settings, and does what needs an administrator: the DNS rule that sends `dockyard.internal` to Dockyard, and trusting Dockyard's certificate authority. On Windows the installed command is also the elevated worker the others hand those steps to. The tray and the dashboard do the same things through the same library, `Dockyard.Setup`, so a rule exists once.
- **The tray** is an icon and its menu, with no window: the engine's state and Start/Stop, switching engines, the containers, and links into the dashboard. While it runs it checks for updates and keeps the certificate current; without it, the dashboard does. It listens on no port and holds no engine: quitting it changes nothing that runs.
- **The dashboard** is the only Dockyard window: containers, images, volumes, networks, builds and clusters, and **Setup** and **Settings**.
- **dockyard-host** is the small OS-native part that has to run while the engine does. On Windows it keeps the WSL distro running, serves the engine's named pipe, answers container domains on `127.77.0.1` and relays requests there and published ports into it; on macOS it runs the VM, under a LaunchAgent of its own; on Linux, where the engine is the machine's own Docker, it is a systemd unit next to it.
- **The dashboard and the `dockyard` command** talk to the engine over the docker API, as any docker client does.
- **The agent**, inside the engine, watches the containers and kind clusters and runs Dockyard's service containers. It writes what they serve; they do the serving.
- **Everything else is containers too:** kind's cloud provider gives LoadBalancer services an address, `dockyard-nfs` serves NFS storage to the clusters that use it, and in each cluster external-dns, cert-manager and the NFS CSI driver are ordinary pods that talk to Dockyard's containers. The dashboard shows Dockyard's own with **Show Dockyard's containers**.
- **The Windows engine** (`dockerd.exe`, Windows containers) is a Windows service of its own. It has no container domains and no kind: both are Linux only.

## Using it

Dockyard sits in the tray or menu bar. The icon is the Dockyard crane and container: blue with a green dot when the engine runs, gray when stopped, amber with a ring while busy, and a blue arrow when an update is ready; on Windows a badge shows the active context (`L` or `W`). Click to open the dashboard; right-click for the rest: **Update Dockyard to** the new version at the top when there is one, the engine's state with **Start** or **Stop** (and what failed last, with **Try again**), **Linux** and **Windows** to switch the docker context on Windows (which starts that engine and by default stops the other one), **Containers** grouped by Compose project and cluster, with start, stop, restart and open for each container, **Kubernetes context** and **Open a shell on…**, **Open dashboard**, **Updates & components…** and **Settings…**.

In the dashboard:

- **Settings › Updates & components**: every component with its version, where it came from, the newest version and **Update to** it, plus **Add** or **Remove** where that is possible, and **Import…** from Docker Desktop. Checked when it opens, at most every 6 hours, or on **Check for updates**. Updating an engine keeps its images and containers. **Uninstall…** sits at the foot of the page.
- **Settings** (the gear at the top right; the sidebar stays in view): **Domains**, with dockyard.internal's names and HTTPS and your own domains, the engine (stop the other engine when switching, start the active engine at logon, and its `daemon.json`, checked before it is applied, with the previous one put back if the engine does not start; the keys Dockyard sets itself are kept; it can also open a copy in your own `.json` editor, and **Apply** applies what you saved), where the tools come from, the shell helpers, and **Registries**.
- **The engine menu** at the bottom right, next to the version: the active engine with its state, and per installed engine its containers and **Start** or **Stop**. With two engines, picking the other one switches to it.
- **Day or night**: the sun or moon button left of the gear shows the mode the dashboard is in, and a click flips it. Until you first click it the dashboard follows Windows or macOS; **Settings › Appearance** picks that again. The choice is kept in `dashboard.json`.
- **Setup**: what `dockyard setup` is doing, step by step, with its log.

On Windows and macOS the Linux engine gives its memory back when it is idle: once no container of yours has run and no docker command was connected for 5 minutes, Linux drops its page cache, so `vmmemWSL` or the Mac's VM shrinks again. Your `.wslconfig` is left alone. **Stop the engine when idle** (off by default) also stops it after 30 minutes to 4 hours; the next docker command starts it again and waits for it, while the tray and the dashboard show it stopped instead of starting it. Both are in **Settings** and `dockyard settings` (`free-memory-when-idle`, `stop-engine-when-idle`). A running kind cluster counts as use.

### Dashboard

Its process is called `dockyard-dashboard` in Task Manager, Activity Monitor and `ps` (`Dockyard Dashboard` inside the macOS app).

It follows the active docker context and updates live from the engine's events. Closing its window leaves it running in the background, so it opens again at once; **Quit** in the tray menu ends it too.

- **Containers**: running and stopped, with ports (click to open `http://127.0.0.1:<port>`) and live CPU and memory. Compose projects and kind clusters are expandable rows, with their containers under them. Sort by **Type** (the default: clusters, then Compose projects, then the rest), **Name**, **Image** or **State**; the choice is kept per list. Per container: logs, **Files** (read, edit, download and upload, also in stopped containers and images without a shell), inspect, graphs, and **Terminal**. A compose project has up, stop, restart, pull and down, and three tabs: its services, its **Compose file** (edit it with a live check by `docker compose config`, then **Save** or **Save and apply**, which runs `up -d`) and its merged **Logs**. **Open compose file…** starts a project from a file. Dockyard's own containers (`dockyard-dns`, `dockyard-proxy`, `dockyard-etcd`, kind's cloud provider, the NFS server) show, read-only, with **Show Dockyard's containers**.
- **Paths in a container's details** are links. A path inside the container opens that folder in **Files**, or a read-only copy of that file in the app your system opens it with. Under **Mounts**, a named volume opens its files in Volumes and a bind mount opens its folder on this computer. Compose's project folder and files, and Windows paths in labels and environment, open on this computer.
- **Logs side by side**: logs open as tabs in the log panel at the bottom; side by side, each has its own column, with timestamps and **Scroll together**, which keeps them at the same moment. A cluster's nodes go side by side with one click.
- **Images**: pull with progress, tags, size, which containers use them, **All / In use / Unused**, sort by name, usage, created or size, remove, **Remove untagged…**. **Scan** lists an image's known vulnerabilities, found by [Grype](https://github.com/anchore/grype) in a container on the Linux engine: the count per severity, which filters the list, and per package its installed and fixed version and the CVE or advisory, linked. The first scan downloads Grype's database into the volume `dockyard-grype-db` (about 3.5 GB, a few minutes); later scans update it, and removing the volume in Volumes takes it away. `dockyard image scan <image>` does the same on the command line, and `--fail-on high` exits with 3 when something that severe or worse is found, for CI.
- **Volumes**: size, which containers use them, **All / In use / Unused**, remove, **Remove unused…**. **Files** shows what is in a volume, to read, edit, download or upload; on Windows **Open in Explorer** opens its folder.
- **Builds**: every `docker build` on the engine from BuildKit's history, with a check or a cross, when it started, how long it took and its steps (`7/8 (2 cached)`). A build shows its error, where it came from, and each step with its time, its share of the build as a bar, and its logs to expand.
- **Networks**: subnet, connected containers, connect, disconnect, create, remove, **Remove unused…**.
- **Disk**: `docker system df` per category; **Remove unused…** per category or **Remove all unused…**.
- **Settings › Registries**: the registries docker is logged in to, with the user, and **Log in…**, **Log in again…** and **Log out…**. They run `docker login --password-stdin` and `docker logout`, so the credential goes to the same store as on the command line (the OS credential store where there is one) and works there too; the password is never written anywhere else.

Volumes, Networks and Builds sort by a column too.

**Search** (`Ctrl+K`, `⌘K` on macOS) finds containers, compose projects, images, volumes, networks and clusters at once, grouped by kind; `Up`/`Down` and `Enter` open a result in its section. It also filters the section on screen.

Keys: `S` start/stop, `R` restart, `E` terminal, `L` logs, `Del` remove (with confirmation), `Left`/`Right` collapse or expand a compose project.

The status bar shows the step at hand; the log icon at its left opens the activity log across the window, with each action, the commands it ran and their output. At its right are **Report an issue**, the engine menu and the version. When the docker command, Compose or Buildx is missing, a line at the top says so and what is off until you add it in **Settings › Updates & components**.

## Kubernetes with kind

Dockyard installs [kind](https://kind.sigs.k8s.io), which runs a Kubernetes cluster as containers on the Linux engine, with kubectl and [Helm](https://helm.sh): from winget on Windows and Homebrew on macOS, like the other tools. Without them, and for kind on Linux, which has no repository, they come from Dockyard, as its own downloads in `C:\Program Files\Docker`, `~/.dockyard/bin` or `/usr/local/bin`, with a version fixed per Dockyard release and checked against a checksum kept in Dockyard. A kind, kubectl or helm that someone else put in `/usr/local/bin` on Linux is left alone and used.

From a terminal it is kind itself:

```sh
kind create cluster --name dev     # also adds kind-dev to ~/.kube/config and makes it the current context
kind get clusters
kind get kubeconfig --name dev
kind delete cluster --name dev
```

On Windows, kind uses the `linux` context, the default; with `win` active it has no Linux engine to run on.

In the dashboard, clusters are rows in **Containers**, with their nodes under them and their Kubernetes version and node count beside them. **New cluster** makes one. Selecting a cluster shows **Stop** or **Start**, **Use context**, **Add-ons…**, **Upgrade…**, **Duplicate…** and **Delete…**, and the tabs **Access** (its context, API server and **Copy kubeconfig**), **Load balancer**, **Storage**, **Definition** and **Logs**. Creating a cluster adds its context to `~/.kube/config` (or the first existing file in `$KUBECONFIG`) and makes it current; deleting it takes exactly those entries out again and goes back to the context that was current before. The first time Dockyard changes that file it keeps a copy next to it, `config.dockyard-backup`. Any kubectl reaches the cluster with `--context kind-<name>`.

- **Add-ons:** with Helm installed, a cluster can get these charts, at versions fixed per Dockyard release, when it is made or later with **Add-ons…** (`dockyard cluster edit <name> --addons …`):
  - [metrics-server](https://github.com/kubernetes-sigs/metrics-server) (on by default), so `kubectl top` and pod autoscaling work. kind's kubelets serve certificates without their IP address, so it runs with `--kubelet-insecure-tls`.
  - [Traefik](https://traefik.io) as an ingress controller, whose `LoadBalancer` service shows up under the cluster's load balancers with its `http://127.0.0.1:<port>` links.
  - [cert-manager](https://cert-manager.io), with a `ClusterIssuer` called `dockyard` when trusted HTTPS is on: a certificate authority under Dockyard's own, valid only for `*.<cluster>.dockyard.internal`, so an Ingress with `cert-manager.io/cluster-issuer: dockyard` gets a certificate your browser already trusts. Its key is in the cluster; Dockyard's root key never leaves this computer.
  - [VictoriaMetrics](https://victoriametrics.com) single-node, as metrics history for Headlamp's charts, light on memory.
  - [Headlamp](https://headlamp.dev), a web UI for the cluster at `dashboard.<cluster>.dockyard.internal`, with Traefik (over HTTPS with cert-manager). **Admin token** in the dashboard, or `dockyard cluster dashboard-token <name>`, gives a token to sign in with, valid for a day.

  All of them are ordinary Helm releases: `helm upgrade` and `helm uninstall` work on them.
- **Creating a cluster** asks first for what to put in it (workers, storage, the load balancer and its ports, the add-ons), and shows kind's cluster config that follows from that last, to change by hand if you want. Dockyard keeps each cluster's definition, so **Duplicate…** makes another like it and **Change and recreate…** makes it again from a changed definition (kind cannot change a cluster that exists, so everything in it goes). Add-ons and NFS storage change on a running cluster without that.
- **Kubernetes version:** chosen when you create a cluster, from the node images the pinned kind brings (the newest by default, `--kubernetes` on the command line). kind cannot upgrade a cluster in place, so **Upgrade…** (`dockyard cluster upgrade <name>`) saves what runs in it (its objects outside the system namespaces, its Helm releases and the files on its node-local volumes), makes it again on the next minor version from its definition, with its add-ons, and puts them back, listing what did not apply. Kubernetes goes one minor version at a time, and so does Upgrade. Files on shared and NFS storage live outside the nodes and stay where they are.
- **Load balancers:** a `type: LoadBalancer` service gets an IP through kind's [cloud provider](https://github.com/kubernetes-sigs/cloud-provider-kind), which Dockyard runs as one container for every cluster whose load balancer is on (per cluster, on by default). A cluster's **Load balancer** tab shows each service's load balancer IP and its ports as `http://127.0.0.1:<port>` links that work from this computer. **Fixed ports** are optional per cluster: a port such as 8080 goes to the service that has it on `127.0.0.1:8080`; a port another cluster or program holds is reported, and the service keeps the port Docker picked. Besides it, Dockyard puts only [external-dns](https://github.com/kubernetes-sigs/external-dns) in a cluster with a load balancer (see below): no Gateway API, and an ingress controller only when you tick Traefik.
- **Ingress by name:** with an ingress controller such as Traefik, any `<host>.<cluster>.dockyard.internal` reaches it on ports 80 and 443, so an Ingress for `shop.dev.dockyard.internal` works in the browser as is, HTTPS with the cluster's own certificate, passed through untouched. Other names under `dockyard.internal` work too: external-dns in the cluster publishes the hosts of its Ingresses (and `LoadBalancer` services with an `external-dns.alpha.kubernetes.io/hostname` annotation), so an Ingress for `shop.dockyard.internal` resolves on this computer and in every container. A name a container already has stays the container's, and a cluster's names go with it when it stops or is deleted.
- **A domain of your own:** `dockyard domain add dev.example.com`, or **Add domain…** under **Settings › Domains**, lets clusters publish to `dev.example.com` as they do to `dockyard.internal`: external-dns takes Ingress hosts under it, Dockyard answers for it on this computer and in every container, and a cluster with cert-manager gets a `ClusterIssuer` called `dockyard-dev.example.com`. Each domain gets a certificate authority of its own, valid for that domain alone, which your system asks once to trust along with the DNS rule. Dockyard first looks the domain up in public DNS, and if it exists there it says so and asks again, since Dockyard's answers then take the place of the real ones here. `dockyard domain rm` takes the authority, the trust and the rule away again, and so does uninstalling.
- **Images you built yourself** go into a running cluster without a registry: **Load into cluster…** on an image in Images, or `dockyard cluster load <name> <image>...`, copies it from the Linux engine into every node with `kind load docker-image`. Load it again after a rebuild. Kubernetes pulls an image tagged `latest` (or not tagged) from a registry every time, so give a loaded image a tag of its own, such as `myapp:1.0`, or set `imagePullPolicy: IfNotPresent`.
- **Storage that every node uses at once**, chosen per cluster when you create it: a **shared host folder** (a `shared` StorageClass over one folder on the engine, with a button that opens it), or **NFS** (an `nfs` StorageClass through the NFS CSI driver, served by a `dockyard-nfs` container that every cluster with NFS shares). Both are ReadWriteMany with reclaim policy Retain, and put each claim in `<namespace>/<claim>`, so pods on different nodes and in different clusters see the same files, and they survive deleting the claim. A cluster's **Storage** tab (`dockyard cluster storage <name>`) lists what was provisioned: each persistent volume with its claim, class, size, access modes and status, where its files are (the NFS export, the folder on the engine, or a node's own disk for kind's `standard` class), with a link to open them where this computer reaches them, and the claims still waiting for a volume.

## The dockyard command

`dockyard` (`dockyard-cli` inside the macOS app) does from a terminal what the tray and the dashboard do, and is what installs them. `dockyard --help` lists everything, and each command has `--help` too.

```sh
dockyard engine ls                      # the engines, whether they run, their version and containers
dockyard engine start linux             # also stop, and use (makes it the docker context)
dockyard config edit --engine linux     # daemon.json in your editor, checked, then applied; also show, validate, apply
dockyard cluster create dev --workers 2 --addons metrics-server,traefik,cert-manager --storage nfs
dockyard cluster edit dev --addons metrics-server,traefik,headlamp   # add-ons and NFS storage on a running cluster
dockyard cluster ls                     # also recreate, upgrade, rm, use, kubeconfig, definition, dashboard-token
dockyard cluster describe dev           # its nodes, storage, ports, add-ons and context
dockyard cluster load dev myapp:1.0     # an image you built, into the cluster without a registry
dockyard cluster storage dev            # its volumes and claims, and where their files are
dockyard image scan myapp:1.0 --fail-on high   # its known vulnerabilities; exits 3 for high or critical
dockyard settings set trusted-https on
dockyard update --check                 # the NAME column is what dockyard update <name> takes
dockyard version                        # Dockyard's version and each engine's
```

The command follows docker's shape: `dockyard <group> <verb>`, `ls` (or `list`) for a group's list, `rm` next to `delete` and `remove`, and `-f` for `--file`. `describe <name>` on a cluster, component, engine or setting shows everything there is to it. For scripts, every `ls`, `update --check`, `describe` and `version` takes `--format json`, and every `ls` takes `-q` for only the names, one per line: `dockyard update $(dockyard update --check -q)` updates what has an update.

Every command runs in the command itself, over the same library the tray and the dashboard use. `dockyard setup` installs and asks which optional components you want (`dockyard setup --silent --with kind --without tray` does not ask), `dockyard component ls|describe|add|remove <name>` changes them, and `dockyard settings ls|describe|get|set`, `dockyard domain ls|add|rm`, `dockyard uninstall` and `dockyard import` do what their names say. The exit code is `0` when done, `1` on failure with the reason on stderr (also when `dockyard update` could not check something), `2` for wrong arguments, such as a `--file` that is not there, with a message that names the command's own `--help`, and `3` when `dockyard image scan --fail-on` finds a vulnerability that severe.

## Container domains

Every running container answers at `http://<container name>.dockyard.internal`, and a Compose service also at `http://<project>-<service>.dockyard.internal`, without publishing a port and without clashing with anything else on your machine. Dockyard picks the port by looking at what the container listens on, the usual web ports first. If that is the wrong one, set it next to the name in the dashboard, or with a `dockyard.port` label.

Names are served by containers in the Dockyard group, pinned by digest: `dockyard-dns` ([CoreDNS](https://coredns.io)), `dockyard-proxy` ([Traefik](https://traefik.io)), and `dockyard-etcd`, where clusters publish their names. The engine's agent writes what they serve from the running containers. If their images cannot be pulled, offline or behind a registry that blocks them, the agent answers for the names itself.

**HTTPS:** turn it on under **Settings** in the dashboard (`dockyard settings set trusted-https on`), or add `--trust-https` to a silent setup. Dockyard makes a certificate authority of its own on this device, valid only for names under `dockyard.internal`, and your system asks for approval to trust it. Say no and everything keeps working over plain HTTP. Its key stays on this device, readable only by you; turning HTTPS off or uninstalling removes it from the trust store.

### How names and requests get there

Container domains are container native: the names, the proxy and what clusters publish are ordinary containers on the engine, configured by the agent. On Windows a request for a name goes like this: dockyard-host answers the name itself, from the agent's list of names, and only the request goes into the engine. macOS asks `dockyard-dns` in the engine with a resolver file in place of the rule, and on Linux the machine reaches the engine directly. A declared domain goes the same way as a zone of its own: on Windows its own NRPT rule sends its names to dockyard-host, which answers only what clusters published under it and says any other name there does not exist, never asking another server.

```mermaid
sequenceDiagram
  participant B as Browser
  participant W as Windows DNS
  participant H as dockyard-host (127.77.0.1)
  participant A as dockyard-agent
  participant P as dockyard-proxy
  participant C as Container or cluster ingress
  B->>W: web.dockyard.internal?
  W->>H: asks Dockyard, by the rule for dockyard.internal
  H->>A: the agent's names, fetched again for a name it does not know yet
  H-->>B: 127.77.0.1
  B->>H: http or https to web.dockyard.internal
  H->>P: relayed into the engine
  P->>C: by Host header, or TLS passed through by SNI to a cluster
  C-->>B: the response
```

Inside the engine, containers use `dockyard-dns` as their DNS server: Dockyard's names resolve to `198.19.250.1`, where ports 80 and 443 lead to `dockyard-proxy`, and every other name goes to your network's DNS as before.

A kind cluster uses Dockyard's containers the same way, for names it publishes, certificates and shared storage:

```mermaid
flowchart LR
  Ingress["Ingress in a cluster<br/>host: shop.dockyard.internal"] --> ExtDNS["external-dns<br/>in the cluster"]
  ExtDNS -- "records under /dockyard/cluster/" --> Etcd["dockyard-etcd"]
  Etcd --> Agent["dockyard-agent"]
  Agent -- "zone file" --> DNS["dockyard-dns"]
  Agent -- "Host and SNI routes to the cluster's ingress" --> Proxy["dockyard-proxy"]
  CM["cert-manager, ClusterIssuer dockyard"] -. "certificates your computer trusts" .-> Ingress
  PVC["PersistentVolumeClaim, storage class nfs"] --> CSI["NFS CSI driver<br/>in the cluster"]
  CSI -- "namespace/claim folder" --> NFS["dockyard-nfs"]
```

**Container domains** in the dashboard's Settings switches all of this off: `dockyard-proxy` and `dockyard-etcd` go, and `dockyard-dns` stays as the containers' DNS server without Dockyard's names.

## Your network

Containers reach your machine as `host.docker.internal`, including services that only listen on its loopback. The engine and its containers use the proxy your system is set to, also one on your machine's own loopback, read each time the engine starts. Name lookups go through your system's DNS at that moment, and traffic leaves through your machine's routes, so VPNs apply to containers as they do to your other apps.

## Known limits

- On Windows some features are the Linux engine's alone, and their settings say "(Linux engine only)": container domains and trusted HTTPS for them, kind clusters with everything under them (add-ons, load balancers, shared and NFS storage), and the build history, which comes from BuildKit. With the `win` context active they are off for Windows containers; switch to `linux` to use them.
- Cluster add-ons are the five above. Other Helm charts go in with `helm install` as usual.
- Firefox keeps its own trust store on macOS and Windows, so it warns about HTTPS on container domains unless its enterprise roots setting is on.
- Container domains need systemd-resolved on Linux; other setups have no place to route one name space, and setup says so. On macOS they resolve to `127.77.0.1`, an address on the loopback that setup's administrator step adds at every boot.
- A proxy auto-config (PAC) file is not followed: it can choose a different proxy per address, and the engine takes one fixed proxy. Set a fixed proxy in your system's settings if pulls fail behind one.
- On macOS, `/var/run/docker.sock` stays with another Docker app when one already has it, such as OrbStack or Docker Desktop. Tools that ignore docker contexts keep using that app until it gives up the path.
- On Linux without a desktop session there is no OS credential store, so `docker login` keeps Docker's default there.
- On a device whose Defender settings are managed by an organisation (Intune), local exclusions may not count. If Defender blocks Dockyard (event 1121) or `dockerd.exe` (event 1127), your administrator has to allow `C:\Program Files\Dockyard\` and `C:\Program Files\Docker\dockerd.exe`.

## Reporting an issue

Something not working is a [GitHub issue](https://github.com/byhofman/dockyard/issues/new?template=bug.yml). **Report an issue** at the bottom right of the dashboard, and `dockyard issue` in a terminal, open that form with Dockyard's version and your OS already filled in. What is planned is in the [issues](https://github.com/byhofman/dockyard/issues), by milestone.

## Build

The .NET SDK has to be 10.0.403 or newer: restore fails on older ones because the NativeAOT compiler they select has a known vulnerability (NU1903).

```pwsh
dotnet test --solution Dockyard.slnx
dotnet publish src/Dockyard.Cli/Dockyard.Cli.csproj -c Release -r win-x64 -o out/cli
dotnet publish src/Dockyard.Tray/Dockyard.Tray.csproj -c Release -r win-x64 -o out/tray
dotnet publish src/Dockyard.Dashboard/Dockyard.Dashboard.csproj -c Release -r win-x64 -o out/dashboard
```

The tray and the dashboard are native AOT builds and need the platform's C++ tools. The CLI's release build embeds what it installs on Windows: `-p:GuestBundle=<guest tarball>` and `-p:HostExe=<dockyard-host.exe>` reach `Dockyard.Setup` through its publish. Each component is released from a tag of its own, `cli/v<version>`, `tray/v<version>`, `dashboard/v<version>` or `engine/v<version>`, or all four at once from `v<version>`: the build workflow builds and tests only what that component needs (the CLI also runs `dockyard setup --silent` for real on Windows, macOS and Linux), publishes the release from a draft once all its assets are there, and records it in `components.json` on the release tagged `index`, where `dockyard` and the one-liners find each component's latest. The CLI's release is the one marked latest. See [docs/decisions.md](docs/decisions.md), "Components release on their own".

`tests/Dockyard.InstallTests` installs Dockyard for real and checks what it did (below), `tests/e2e` keeps the Linux import and firewall scripts, `tests/oneliners` checks that the scripts only fetch and check the `dockyard` command and run `dockyard setup`, `scripts/mac-e2e.sh` checks the VM on a Mac, and `scripts/measure.ps1` checks the dashboard's budgets. `dotnet run --project tools/Dockyard.Screens -- <folder> [<name prefix>]` draws every dashboard screen, or those whose name starts with the prefix, over fictive data, light and dark, at the default and the minimum window size, as PNGs in that folder: for looking at, not a test. The README's screenshots in `branding/` come from it. Tests are tagged by kind and component, and the ones that need a real engine or the docker command run only on opt-in: [tests/README.md](tests/README.md) lists them and the filters.

### Install tests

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

## License

MIT. The dashboard icons are [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (MIT, Microsoft); the Kubernetes logo is from [Simple Icons](https://simpleicons.org) (CC0), and Kubernetes is a trademark of The Linux Foundation.
