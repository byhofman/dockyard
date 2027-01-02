# Decisions

Non-obvious choices, newest first.

## 2027-01-02: Setup changes nothing in Microsoft Defender

The owner's rule: no workarounds for Defender in code. Setup used to add its own programs and winget's tools to the attack
surface reduction exclusions, and `dockerd.exe` to Controlled Folder Access. It no longer does; this replaces what the
entries below say about adding exclusions.

- **A blocked file is named with the command that allows it** (`DefenderHelp`): at the end of setup, when a program does not
  start, and when `dockerd` cannot unpack an image's layers. Running that command is the user's decision.
- **Uninstall still removes those exclusions**, since the user made them for Dockyard's files on Dockyard's advice.
- A tool from winget that Windows will not run still counts as not installed, as before.

## 2027-01-02: Versions that only work together move together, and an older one can be had back

#461, settled by the owner on 2027-01-01: the same minor version is asked of the command, the dashboard and the tray only,
and a tool version the user chooses is checked against its publisher's own checksum.

- **Rules are what a publisher states** (`VersionRules`): kubectl within one minor version of each cluster, a cluster's node
  image among those of the kind Dockyard is released with (of another kind nothing is known, so nothing is said), the three
  apps on one minor version, and the lowest engine an app release names. There is no rule for Compose, Buildx and the Docker
  CLI: the Docker client in current Compose takes API 1.40 (moby `client/v0.6.4`), which every engine since 19.03 speaks. A
  planned one at 1.44 would have been wrong.
- **Only a break that is new or worse holds an update back.** What was already out of line does not stop a step nearer.
- **The whole set is judged at once** (`UpdatePlan`), so parts that fit only at their new versions are offered and moved
  together. Naming one in `dockyard update` takes the others along; an update that still breaks a rule is refused.
- **The engine's lower bound** stands in `scripts/component-requires.json` and goes into `components.json` with each release
  of an app. An app whose engine is not out is not put in the index. Such a release used to look as if there was none.
- **A chosen version is the user's**: the rule it breaks is named first, and then it is done. What breaks is not remembered.
- **An app knows its own lower bound** too, from the same file inside the build, so going back to an older engine is warned of
  without a connection. Of other versions only the newest one's is known.
- **Going back is choosing the version before the last update.** Only that version is kept (`previous-versions.json`). Its
  file is downloaded again and checked against the publisher's checksum, so there is no second list of hashes to keep.
- **Homebrew installs only its newest**, so an older version of one tool is Dockyard's own download until that tool follows
  the newest again. The Docker CLI has no such way: Docker publishes no checksums.
- Making a cluster again on a Kubernetes version Dockyard has no node image of says that kind takes its own default. Refusing
  it would leave a cluster whose last remake failed with no way back.

## 2027-01-02: .NET's own times, buffers and JSON escaping in place of Dockyard's

#483. Docker's nine-digit times are read by `DateTimeOffset.TryParse`, which rounds to 100 ns where the old reader cut; a
buffer is filled with `ReadAtLeastAsync`, and a request's head is read in one place (`RequestHead`).

- **The Docker Engine client stays hand-written for now.** It is under a thousand lines, used in 37 files, and covers the
  calls Dockyard makes. `Docker.DotNet.Enhanced` 4.7 would do as well: TCP, sockets and named pipes, and JSON without
  reflection. Nothing in it is missed today, so moving is a change of its own and not part of this clean-up.
- **The public DNS lookup stays Dockyard's own** too, now checking that a reply answers its question and was not cut off.
  `DnsClient` could not be tried in an ahead-of-time build here, and one query for two record types does not ask for it.
- **The two DNS readers stay two.** The agent's forwards what it does not answer and the host's answers for its own zones
  only, in two projects that share no code of that kind.
- **SemVer stays**: prereleases order Dockyard's own releases and `System.Version` has none.

## 2027-01-01: An upgrade saves as it runs what a Helm release made outside the objects its manifest names

Adds to the 2026-11-30 upgrade entry. Every object with a release's annotation was left out, as if the manifest brought it
back, but a chart may render a `kind: List`, a document YamlDotNet refuses (a repeated key, which Helm accepts), or leave
an object behind with `helm.sh/resource-policy: keep`. Those were lost without a word. Now only what the manifest names
one by one is left out; the rest is saved from the cluster under the field manager `helm`, and a document that names no
single object is noted. Passing a List on as it is would put its CRDs in the wrong step, and `kubectl -n` refuses items of
another namespace. What a hook made is saved too, since Helm keeps no record of it, except in an add-on's namespace. The
files of a node-local volume a chart makes itself are copied like any other.

## 2027-01-01: A component can be held at a version wherever its source has more than one

#472. The chosen version is what the component's "latest" is while it is held, so the check, the update and setup need no
second path.

- **The source decides what can be chosen**, and `IEngineHost.NoVersionBecause` says why where nothing can: the button
  stays and answers, rather than being absent. Homebrew, the distribution's Docker packages and Dockyard's own tool
  downloads have one version each. A tool version checked only against its publisher's checksum is a question on #461.
- **A failed move to a chosen version fails the update.** Before, a package manager's refusal was logged and the update
  said it was done. Dockyard's own copy stands in only when it is the same version.
- **Setup still finishes** when a chosen tool version cannot be had: Dockyard's copy is put in place, its log says so, and
  the row keeps offering the chosen version.
- **The administrator step on Windows gets the versions as an argument** (`--versions`), like the source: it may run under
  another account, whose settings.json it read until now.
- **Requirements from `components.json` do not apply to a chosen release**: the index knows the newest one's only.

## 2027-01-01: A project whose compose file does not load here is still taken down, by its name

#486. Compose reads the whole file before any command, so `down` failed on a file with an empty variable although the
containers carry the project's name. When a command that needs no file (down, stop, start, restart)
fails and `config --quiet` fails on the same file too, it runs again with `-p <name>` alone. A command that fails with a
file that loads keeps its own error, and `up` never goes by name.

## 2027-01-01: A Mac engine that hangs while booting is restarted

#478. A kernel oops during boot left the VM running without an engine. Two gaps: the kernel panicked on an oops only once
init had set the sysctl, after loading modules; and `dockyard-host`'s health check skipped an engine that had never answered.

- **The kernel panics from its first instruction** (`oops=panic softlockup_panic=1 panic=10` on the command line) and the
  VM restarts. They are added as it boots, so an existing vm.json gets them too; one that sets them itself is left alone.
- **A boot without an answer is late after 90 seconds and given up after 3 minutes**, then restarted by the same recovery
  as a running engine that stops answering, with its limit on tries.
- **Not proven:** what caused the oops, and all of this on a real Mac; the tests cover the rules, not Virtualization.framework.

## 2026-12-16: On the Mac, a mount of the engine's socket gets dockerd's own socket in the VM

Owner 2026-12-16: fix in Dockyard that Testcontainers' Ryuk could not start, rather than `TESTCONTAINERS_RYUK_DISABLED`
in each app. Testcontainers bind-mounts the socket it talks to, `~/.dockyard/docker.sock`, into Ryuk. The VM sees the
Mac's `/Users` over virtiofs, which cannot stat a socket, so dockerd refused the mount (`invalid mount config for type
"bind": stat /Users/…/.dockyard/docker.sock: operation not supported`); and a socket of the Mac's would not reach dockerd
in any case. The same held for `docker run -v ~/.dockyard/docker.sock:/var/run/docker.sock`.

- **Where:** the agent in the VM, which every request from the Mac passes on its way to dockerd. A container's creation
  whose bind source is `…/.dockyard/docker.sock`, or a link to it such as `~/.docker/run/docker.sock`, gets
  `/var/run/docker.sock`, both in `Binds` and in `Mounts`. It is the reader that already turns Windows paths into the
  engine's (`CreateRequests`, with `WindowsPaths` and `MacSocket` as the two ways a source is changed), so it ships with
  the engine.
- **Not done:** mounting dockerd's socket over the path in the VM, which virtiofs refuses for the same reason; moving the
  Mac's socket out of the shared tree, which every tool's config would follow; a socket override for Testcontainers,
  which would be each user's setup rather than Dockyard's.
- **Windows and Linux** need nothing: from Windows Testcontainers mounts `/var/run/docker.sock`, which is dockerd's in the
  distro, and on Linux the socket is the machine's own.

## 2026-12-15: An engine release reaches every install by itself; the apps carry no engine

#475, owner 2026-12-15, on hearing an engine fix needed a dashboard release to arrive: "So we need to release Dashboard to
get a new engine version? That cant be right". Supersedes #404's carrier rule (2026-12-01, "After an update of the
dockyard command or the dashboard, the new copy puts its engine part in place"): the engine's part no longer ships inside
the CLI or the dashboard, so there is no guest step after an app update.

- **One carrier, the engine's release.** `engine/v…` carries the WSL image (a new Windows install imports it), the guest
  bundle `dockyard-guest-<version>-x86_64.tar.gz` (what an update lays over a WSL distro, and the Linux host's agent) and
  the Mac's VM files. `release.yml` builds the guest bundle in the engine's `image` job; the apps' builds no longer take
  `-p:GuestBundle` and Dockyard.app no longer holds `Resources/vm`.
- **A component of its own, `DockyardEngine`** ("Dockyard engine", in the Dockyard group), which `dockyard update` and the
  dashboard's Updates check like the apps: installed is the `VERSION` line of the engine's `dockyard-release` (the Mac's
  `~/.dockyard/root-release`, the distro's `/etc/dockyard-release`, `/usr/local/lib/dockyard/dockyard-release` beside the
  Linux agent, which setup-linux.sh writes), latest is the `engine` entry of `components.json` once its release has this
  system's asset. The asset is downloaded from that release and checked against its `SHA256SUMS`. Whichever app runs the
  update applies it; nothing is handed over.
- **Applied with the existing restart rules.** Mac: the VM files go to `~/.dockyard/vm`, then `PrepareForInstall`
  (`EngineRestartRule.ForImage`). Windows: `WslDistro.ApplyGuest`, which also records the release, then `WslEngine.Apply`
  (#402). Linux: setup-linux.sh's `agent` step. A running engine restarts only when a start-time file changed; a stopped
  one stays stopped with the new files in place. On the Mac, Docker in the VM comes with the engine, so the Linux engine
  row has no update of its own; on Windows Docker in the distro keeps its own pinned update.
- **No fallback engine in the apps.** A first install already downloads the docker CLI and the other tools, and Windows
  already downloaded the WSL image, so a bundled engine never made an install work offline; `--assets` does, for the
  engine's files too. Two carriers would need a newest-wins check wherever an app starts the engine, which is the kind
  of rule that let an old copy win here. Setup puts the installed engine's release in place when its files are missing,
  and on Windows brings an existing distro to the latest.
- **No shim for `--guest-step`** (v0, one user). The CLI and dashboard releases before this one still start the copy they
  update with it once: the new CLI refuses the argument and the old update says the engine keeps its part, and a new
  dashboard opens its window.

## 2026-12-15: A container the user stopped stays stopped when the engine starts again

Owner 2026-12-15: "avoid stopped containers to start after a machine restart (especially kind clusters)". After a restart
of the computer or the engine, only the containers that ran before come back; one the user stopped, and a stopped kind
cluster, stay stopped, whatever their restart policy.

- **Why dockerd brought them back:** at its start dockerd restarts every `always` container, stopped or not, and every
  `on-failure` one that last ended with a non-zero code. `docker stop` ends most containers with 137 or 143, and kind's
  nodes run with `on-failure:1`, so a stopped cluster started again with the engine. Only `unless-stopped` stayed down.
  Dockyard itself starts no cluster; the agent only keeps the load balancer and forwarder of a running one.
- **What Dockyard does** (`keep_stopped` in `dockyard-init`, so the Mac VM and WSL alike): before dockerd starts, every
  container whose `config.v2.json` says `"HasBeenManuallyStopped":true` gets `"HasBeenStartedBefore":false`. dockerd sets
  the first on a stop or kill by the user and never for its own stop at shutdown, and brings back no container it has
  never started; the next start sets both back, so the restart policy is left as the user made it.
- **Not done:** `dockerd --restart=false` with Dockyard starting what ran before, which would mean redoing dockerd's
  own order of links and networks; and setting policies to `no` on stop, which misses a stop from the `docker` command.

## 2026-12-08: A screen shows that something runs, never its log; every line goes to the activity log

#460, the owner's rule for the whole dashboard. While something runs, a screen shows only that it is busy: a spinner or a
progress bar, and the step at hand on the row or the page. What the work writes goes to the activity log panel, and
nowhere else.

- **Updates & components:** adding, updating and removing a component show their step on the component's row and a
  progress bar with the step at hand over the list; the log box above the list is gone. Once done the row shows what is
  installed, and a notice says how it ended: what was done, or what went wrong, with **Show in Activity**.
- **Setup:** the checklist stays, with the step at hand under the running step. Its "Show details" log and the lines
  folded under a failed step are gone; a failure says what went wrong and how to go on in the notice above the
  checklist, which leads to the activity log.
- **Not a log of work in progress:** a build's own output on Builds, a container's logs and the compose file's problems
  are what those screens are for, and stay.
- A step a dashboard hands over to another process writes to `handed-over.log`; a dashboard that stays open waits for it
  (#458) and puts what it wrote in the activity log.

## 2026-12-02: The agent waits for dockerd before it picks who answers for names, and hands its ports to the containers once dockerd answers

#435. dockyard-init (WSL) and the Mac VM's inittab start the agent next to dockerd. The agent tried `Services.Start` once,
at once; dockerd answered 14 seconds later, so it took its own DNS and domain proxy for good, and dockerd's restart policy
then brought `dockyard-dns` and `dockyard-proxy` back to loop on "address already in use".

- **Wait first:** `NameServices` asks dockerd (`_ping`) every 2 seconds for up to 60 seconds before it decides. Nothing
  answers names meanwhile, as before while images were pulled; the engine, the control port and the API answer at once.
- **Move to the containers, not remove them:** the containers are the design (#249) and the fallback exists for when
  their images cannot be had. So an agent on the fallback because dockerd did not answer keeps asking, and once dockerd
  answers it stops its fallback servers, waits until every one of them has closed its ports, and only then runs
  `Services.Start`. Removing the containers instead would keep the agent on the fallback for the rest of the session for
  no reason, and the next agent start would bring them back anyway.
- **Fallback for good** only when dockerd answers and the containers still do not start (their images cannot be had):
  `Services.Start` has removed them then, so nothing else wants the ports, and the agent does not retry a pull every few
  seconds. A dockerd that never answers keeps the fallback.
- dockyard-init is unchanged: the wait is in the agent, so WSL, the Mac VM and a Linux host get it alike.

## 2026-12-02: dockyard-host starts the Linux engine again when its distro stops without being asked

#432. On 2026-12-02 the distro stopped 70 seconds after a wake from Modern Standby and stayed down until the owner
started it. `EngineWatch` (#419) now tells three ends apart: a stop someone asked for (engine menu, tray, CLI, setup) and
the idle stop call `Stopped()` and are left alone; an engine that went silent while its distro runs only gets its pipes
back once it answers; an engine whose distro is gone while it was wanted is started again through dockyard-host's normal
start, so its containers come back per their restart policy. That counts a crash of the WSL VM and a `wsl --shutdown`
too: from Windows they look the same as the wake.

- **Limits:** the first start at once, then after 30 seconds, then after 2 minutes (`EngineWatch.Backoff`); after the
  third failure in a row it stays stopped until it is started. Each start is the normal one, with its 90-second wait.
- **Where it shows:** dockyard-host answers a `recovery` request off its gate, so the tray and the dashboard can ask while
  a start holds it (`EngineRecovery`: starting, restarted, gave-up, and a sentence). The tray shows it as its problem line
  while the engine is down; the dashboard's engine line says "Stopped by itself · starting it again" or "· did not start
  again", the stopped page leads with the sentence, and the activity log gets the restart (info) or the giving up
  (error) once. `host.log` has every step.
- **The cause** is not in Dockyard's settings: `.wslconfig` only sets mirrored networking, `wsl.conf` neither stops nor
  times out the distro, and the agent's memory freeing (sync, drop_caches, compact) ends no process. The engine's
  session ends when dockerd ends, and nothing kept dockerd's output, so dockyard-init now writes it to
  `/var/log/dockerd.log` (kept under 1 MB, like the agent's) to show why next time.

## 2026-12-02: Tests are tagged by kind and component, and the engine and docker command are opt-in

#431, applying byhofman-standards 4.4.1 `tests.md`. Every test class carries `Kind` (Unit, Ui, Integration,
Architecture, Engine, RealCli, Install) and its `Component`s; `tests/README.md` lists them with the filters. Tests that
reached a real engine whenever one answered (the engine-gated dashboard tests and `EngineIntegrationTests`, which pulled
images over the machine's own Linux engine) and the few that need the installed docker command now run only with
`DOCKYARD_ENGINE_TESTS=1` or `DOCKYARD_CLI_TESTS=1`, set by the build workflow's Linux job on its throwaway runner; a plain
`dotnet test` on a developer's machine touches neither. The context tests run over recording runners instead
(`BuildsViewModel.Docker`, the compose runner, `ComposeDetailViewModel.ComposeConfig`), the compose check's debounce and
the external editor's settle are injectable, and every dashboard test builds its shell through `TestShell`, which starts
no docker process. The pipe and socket tests of our own protocols (HostPipe, LocalPipe, the agent's proxy, forwarder and
control channel) stay `Integration` on real local pipes and sockets: the wire is what they test, and what #418 and #420
broke. The install tests run one at a time in the `Machine` collection instead of a switch that serialised the project.

## 2026-12-02: Day or night is one sun/moon button, and matching the OS is picked again in Settings

#425, after the design review (artifact Txw4pfpXYaz1VwJ6eqnTRi, version 3; the owner's comment replaces the issue's
three-choice menu). The title row is logo, search, Reconnecting, the sun/moon button, the cog. The icon shows the mode
the dashboard is in; a click sets the other one. Until the first click the dashboard follows the OS
(`RequestedThemeVariant` Default, and the icon follows the OS as it changes); **Settings › Appearance** offers "Match
Windows" (macOS, the system) again beside Day and Night. The choice is `Theme` in dashboard.json, applied at start
before the window is built. It is the dashboard's own, so it is not one of the facade's settings and the CLI does not
show it. The tray has no themed UI of its own (its menu is the OS's native menu), so nothing there follows it. The gear
is now a cog (the design's), as its own `IconCog`; `IconSettings` stays where it means settings of something else.

## 2026-12-02: The gear is the only way into Settings

#424, after the design review (artifact Txw4pfpXYaz1VwJ6eqnTRi, version 3). This replaces the sidebar entry of
"Settings keep the sidebar, as its last entry" (2026-11-30): Settings showed twice, so the sidebar's foot entry is gone
and the title row's gear opens them. The rest of that decision holds: the sidebar stays in view with nothing selected
while Settings are open, choosing a section leaves them, and the gear pressed again goes back to the section you came
from.

## 2026-12-02: The search box widens on focus, unless the OS asks for reduced motion

#422, #438. The title row's search box is 380 px wide and grows to 460 px over 150 ms (cubic ease-out) while it has focus,
shrinking back the same way when focus leaves (the owner's comment on the issue, which drops "and it is empty"). Both
widths are a `MaxWidth` in the row's star column, so a narrow window keeps the box narrower and it never reaches the logo,
the Reconnecting pill or the gear. Avalonia does not report reduced motion, so `ReducedMotion` asks the OS once per
window, off the UI thread: Windows' animation effects (`SPI_GETCLIENTAREAANIMATION`), macOS'
`accessibilityDisplayShouldReduceMotion`, GNOME's `enable-animations`. Until the answer is in, the box changes width
without animating.

## 2026-12-02: The engine menu sits in the status bar and asks the facade which engines are installed

#426, design approved by the owner (artifact Txw4pfpXYaz1VwJ6eqnTRi, version 3). The title row's Linux | Windows segment
is gone; the status bar's engine button, left of the version, is always shown, also with one engine.

- **Which engines:** `DockyardSetup.InstalledEngines()` (the host's engine table, a component engine only once installed),
  the rule the tray already used, now in one place for both. The old switch asked whether both docker contexts existed.
- **The Windows line** is shown on a Windows host without the Windows engine and nowhere else. "Add them in Settings" opens
  Settings → Updates & components, where the Windows engine is added; there is no separate Engines tab.
- **State per engine:** the engine the dashboard shows follows its session (connected or not); every line is asked of the
  facade (`Status`) when the menu opens and after a start, stop or switch. A start or stop holds "Starting…"/"Stopping…"
  and disables that line's button until it ends. Stop asks nothing first, as in the tray.
- **Switching** keeps the existing confirmation dialog. The lines are radio buttons whose check follows the engine shown
  (`ChoiceRow` does not toggle itself), so a cancelled or failed switch never moves the tick.

## 2026-12-02: Paths on this computer in a container's details link to this computer

#421, after #409/#410. Compose's project labels (`working_dir`, `config_files`, `environment_file`) name where compose ran, so they are looked for on this computer and never in the container: on Windows for any engine, on Linux and macOS when the engine runs here. A Windows drive path in a Linux container's labels or environment can only have come from the host, so with the Linux engine on this computer those are looked for here too. A path is a whole value or a whole entry of a comma or (Windows) semicolon list, with at most a `name=` in front, because paths hold spaces; plain segments only, as `HostFolder` takes them. A folder opens in the file manager; a file opens itself, not a copy, through `SystemApp`. Anything the system would run or install when opened (PATHEXT and other Windows kinds that run, an executable or a bundle on Linux and macOS) only opens the folder it is in.

Bind sources under `/<letter>/` map to `<LETTER>:\` like `/mnt/<letter>/`: the distro keeps WSL's default automount root (`/mnt`), setup links `/<letter>` to each drive (`WslDistro.DriveLinksScript`), and the agent sends `docker -v C:\x` there (`WindowsPaths.ToLinux`), which is how a compose project's binds come back.

## 2026-12-01: After an update of the dockyard command or the dashboard, the new copy puts its engine part in place

Superseded by 2026-12-15, "An engine release reaches every install by itself; the apps carry no engine".

#404. Both apps carry the engine part (the WSL guest bundle on Windows, the agent on Linux; on a Mac the dashboard's
bundle carries the VM image), but only setup's guest step put it in place, so a running engine kept the old agent and
init after the dashboard's Updates or `dockyard update` until setup ran again. The process that runs an update is the
old copy and carries the old part, so it starts each new copy it put in place with `--guest-step` (`GuestStep`), a worker
mode both apps take before anything else, as they do the elevated `--machine-*` steps; the worker runs the host's
`ApplyGuest` and prints what it did, which the update shows. Not `dockyard setup --silent`, as X7 suggested: setup would
also ask for administrator rights and redo everything else, and the dashboard has no silent setup of its own to run.
- **Windows:** the guest step as setup runs it (`UserSetup.ApplyGuest`), then `WslEngine.Apply`: so #402's rule holds —
  the agent alone restarts, the engine restarts when a start-time file changed, and an engine that does not run is
  left stopped with the new files in place. Nothing when the Linux engine was removed or its distro is gone.
- **Linux:** the system's dockerd reads none of Dockyard's files at start, so the only part is the agent. A different
  agent than the installed one goes in place through a new `setup-linux.sh agent` step (root, one approval), which
  restarts the agent's service only while docker runs. An install without an agent is left to setup.
- **Mac:** a CLI update without a dashboard bundle already refreshed the VM files and ran `PrepareForInstall`. A bundle
  update is swapped in after the app exits, so `SwapScript` runs the new bundle's dashboard with `--guest-step`, which
  runs `PrepareForInstall` (`EngineRestartRule.ForImage`) before the bundle is opened again.
- Updated in the order the update ran them, the dockyard command first; the hash check makes the dashboard's step a
  no-op when both carry the same bundle. A step that fails is said and the update stands: the apps were replaced.

## 2026-12-01: Whether the Linux engine runs, for a Docker update, is asked of the distro

#405. Setup replaces dockyard-host in its administrator step, and the engine keeps running without it, so in the user
step `WslEngine.IsRunning` (which asks dockyard-host) said "stopped" for a running engine; the Docker update then ran
`dockyard-update` against a running dockerd, which refuses (exit 3), and setup left the engine as it was. Replacing Docker
in the distro now asks the distro (`WslDistro.EngineRuns`: `wsl -l --running`, so a stopped distro is not booted to ask,
then `pidof dockerd` in it), stops the engine through dockyard-host and in the distro as the #402 restart does, and
starts it again afterwards. Status for the dashboard and the tray still asks dockyard-host: that is the engine they can
reach, and asking the distro would run wsl.exe at every poll.

## 2026-12-01: An update restarts the Linux engine when it brings a file the engine reads only at start

#402, owner 2026-12-01: "shouldnt we just check if the host is going to be updated and if so restart engine directly?".
The guest bundle (`image/Dockerfile`, `guest-export`) holds `dockyard-init`, `dockyard-update`, `dockyard-agent`,
`/etc/wsl.conf` and `/etc/docker/daemon.json`. Only two are read at start alone: `dockyard-init` (when the engine starts)
and `/etc/wsl.conf` (when the distro boots). `dockyard-update` is read each time setup runs it, with the engine stopped;
the agent is brought back by dockyard-init's loop; the bundle's `daemon.json` is replaced by the rendered one in the same
guest step, so it never takes effect.

- **Compared with what the engine started with, not with the files on disk.** dockyard-init writes `sha256sum` of the
  start-time files to `/run/dockyard-started` as it starts (after the guard for a second start). `ApplyGuest` hashes the
  incoming bundle's files and reads that record, but only when dockerd runs. A running engine without a record was started
  by an older dockyard-init, so every start-time file counts as changed. This also catches an engine that missed a restart
  before (setup stopped halfway, or an older setup unpacked a new dockyard-init and only killed the agent); comparing with
  the files on disk would not.
- **The rule** (`EngineRestartRule.For`): engine not running, nothing to restart; a start-time file changed, the engine
  restarts; only the rest of the bundle changed, the agent alone restarts (`kill -KILL`, as before), so dockerd and the
  containers keep running. Progress says why: "The Linux engine restarts to load Dockyard's new start script; containers
  come back per their restart policy" (or "… new WSL settings").
- **The restart** (`WslEngine.Apply`): dockyard-host's stop, then the stop in the distro as well, since setup replaces
  dockyard-host before the guest step and a fresh one does not know the engine yet; then `wsl --terminate dockyard`, so a
  new `wsl.conf` applies too; then the normal start through dockyard-host. It runs in setup, in setup's resume after a
  reboot, and when the Linux engine is added back to a distro that was kept.
- **Not in SetupPlan.** The orchestrator asked for the rule in `SetupPlan`. `SetupPlan` is the facade's, and the guest step
  runs in Core (`UserSetup`, from the host's install, resume and add-engine paths), which may not use the facade
  (2026-12-01, "Setup's layers depend one way"). The rule is a named Core rule instead, and the hosts carry out its answer.
- **Mac:** the VM boots one root image that holds everything, the agent too, so a new image is start-time as a whole.
  Setup already stopped the VM, refreshed the image and started it when the bundled `dockyard-release` differed from the
  installed one and the VM ran; it now goes through `EngineRestartRule.ForImage` and says why. There is no agent-only
  restart on the Mac.
- `PushClusterWants`' message no longer says an update leaves the old agent running: setup replaces it. An agent that
  does not know clusters means this Dockyard's setup has not run on the engine, as after an update of an app alone.

## 2026-12-01: dockyard-host tells the WSL agent a client is done sending with a frame, not a half-close

#399. `docker run` (with or without `-i`), `attach` and `exec` close their sending side once stdin is done, and
dockyard-host passed that on as a half-close of its TCP connection to the agent. Windows ends a half-closed TCP
connection that has received nothing for 120 seconds (FIN_WAIT_2, `TcpFinWait2Delay`, not set on this machine), so any
command quiet for two minutes lost everything it printed after that and still exited 0. Measured on Dockyard 0.12.0 with
mirrored networking: quiet for 30, 60, 90, 100 and 110 seconds came through, 120, 150 and 240 did not; `docker logs -f`
(no half-close) survived 150; the docker CLI against dockerd's socket inside the distro survived 150; a plain TCP
connection between Windows and the distro survived 231 seconds open, while the same connection half-closed by Windows
failed with `WSAETIMEDOUT` at exactly 120 seconds, also with TCP keep-alives every 20 seconds from the Linux side. Data
every 30 seconds kept it alive, but the engine's stream has nothing to fill a gap with.

- **What goes from Windows to the agent is framed** (`UpstreamFrames`: a 4-byte big-endian length, then the bytes; the empty
  frame is the end). The header is `<token> <service> framed`, which the agent answers with `+`; the connection then stays
  open both ways until the engine is done, and the agent passes the end on to dockerd as the half-close it always was.
  Only this hop is framed: the pipe from the docker CLI and the Unix socket to dockerd keep their half-close, which has no
  timer.
- **An agent from before frames** closes on the three-part header (an app update keeps a running engine's agent until the
  engine starts again). dockyard-host then uses the plain header for that engine until it starts again; the bug stays
  until then. Removed since (#482): dockyard-host always sends frames.
- **Rejected:** keep-alives (they did not help, measured); changing `TcpFinWait2Delay` (machine-wide, needs admin, and
  Dockyard does not change Windows' TCP settings for everyone).

## 2026-12-01: The agent's pipe tests over a Unix socket do not run on Windows

#307. `AgentPartsTests`' two docker-proxy tests hung for two minutes now and then on Windows (the socket's FIN_WAIT_2 timeout), never on Linux. Not the agent: on Windows a Unix socket that receives data and its end while a read is pending hands over the data and never the end. A loop of nothing but a Unix socket pair, send then shut down, lost the end 8 to 10 times in 5000 with 16 at once (151 in 5000 with a close instead of a shutdown), and 0 times when the read started afterwards; on Linux 0 in every variant. The proxy has to have that read pending, so the four tests that pipe through the engine's socket (the two proxy tests, the saver's engine-port test and the WSL engine's half-close test) skip on Windows with that reason and run on Linux and macOS, where the agent runs.

- **Rejected: a fake engine that does not wait for the end.** The proxy itself waits for the engine's end before it ends the client's side, so the hang moves rather than goes.

## 2026-12-01: The Mac helper's Swift files hold one top-level type each too

Audit finding code-93 (#287). The rule for C# files below holds for `macos/DockyardVM`: a Swift file declares one
top-level type (class, struct, enum, protocol, actor or typealias) and is called `Name.swift`; a file that only extends
`Name` is `Name.Part.swift`. Free functions and constants stay with the type whose file they sat in (`check` and the
socket constants in `Sockets.swift`, the test helpers in `SocketTests.swift`), and `main.swift` keeps only the helper's
top-level code. The one exception is `AgentContract.swift`: `SwiftContractTests` writes it from the C# contract, and it
keeps that generator's shape of several small enums. `SwiftOneTypePerFileTests` (Setup tests) reads the Swift sources
with comments and strings blanked out and fails on a second top-level type or a file name that matches none, so the
check runs with the rest of the suite on every OS rather than only where Swift is.

## 2026-12-01: The dashboard is built in layers, and a test fails on a reference back up

Audit findings code-36, -40, -43, -46, -53 (#299). The shared base classes and services lived in Features/Resources and Shell, the
Store built its rows from Resources' and Clusters' types while they used the Store, and the shared Controls bound to
Containers' log view model and Resources' settings. The dashboard's folders are now layers, lowest first; each uses only
the ones below it, and the folder is the namespace:

- **Common**: what every layer shares and that knows no engine: `Observable`, `Command`, `Dialog`, `Failures`, `Format`,
  `ActivityLog`, `ToolCheck`, `ISearchable`, `DashboardSettings`, `CliRunner`, the list sort and selection, the usage
  filter, the ANSI text and log rows.
- **Store**: the engine as the dashboard reads it: `EngineSession`, `ContainerStore` and its rows, and the grouping the
  rows are built with: Compose projects (`ComposeCatalog`) and kind clusters (`KindClusters`, `LoadBalancers`).
- **Controls**: the shared controls. `FollowingLogList` follows any `IFollowedLog`, which `LogsViewModel` implements.
- **Parts**: panes that several screens show: Files (the file browser), Logs (a log and its pane), Terminals.
- **Sections**: the section base classes (`ListSection`, `SectionViewModel`, `SelectableSection`) and the ports a
  section is given instead of the shell: `ILogPanel`, `IClusterSetup` (what Clusters needs of Dockyard's setup) and
  `IClusterImages` (loading images into a cluster, which Clusters implements for Images). `INotifier` (toasts, the dialog,
  the activity log) and `INavigator` (another section, a URL) are in Common.
- **Features**, then **Shell**, then the app itself (`App`, `Program`).

Audit finding code-36: every section was handed the whole `ShellViewModel` and reached other features and the setup
through it. `ShellViewModel` now builds the sections and keeps navigation and search; the toasts and the dialog are
`Notices` (the `INotifier`), starting and switching the engine is `EngineControl`. Each section's constructor names what
it uses: Images gets `IClusterImages`, Disk the Images and Volumes sections it filters, Builds and Containers the
`ToolCheck`, Clusters `IClusterSetup`. The Images view's Registries button and Clusters' links to Settings and Tools are
their own commands over `INavigator`, no longer the window's commands found through `$parent[Window]`.

Audit finding code-46: Clusters and Containers held each other's view models, and Containers' view bound to the
clusters through the window. A feature now uses no other feature: Containers lists clusters through `IClusterRows`
(its cluster commands and banners, start and stop, and `Detail`, which hands back the picked cluster's `IClusterDetail`),
`ClusterDetail` opens its nodes' logs through `ILogPanel`, and the template that draws a `ClusterDetail` is the window's.
The create (and duplicate, make-again) dialog is `ClusterCreateDialog` and the add-ons dialog `ClusterAddonsDialog`,
each holding its fields and rules and tested without the clusters screen; `ClustersViewModel` opens them and runs kind.

`LayeringTests` reads every type's signatures and method bodies and fails on a reference to a higher layer or from one
feature to another, and reads each view's `xmlns` namespaces the same way, since compiled bindings run in helpers
Avalonia generates. Both test projects share the IL reader (`tests/Shared/TypeUses.cs`).

## 2026-12-01: Changing add-ons and upgrading are ClusterLifecycle's, for the CLI and the dashboard alike

Audit finding code-45 (#302). `ClustersViewModel` ran the add-on edit (read what the cluster has, keep it in the
definition, edit or make it again, save, push the wants), the upgrade (save what runs, make it again, put it back) and the
put-back after making a lost cluster again, each a copy of what the CLI did in `Clusters`. These are now
`ClusterLifecycle.Current`, `Change` (with `NeedsRemake` for the host folder), `Upgrade`, `PutBack` and `Lost`; the view
model opens the dialogs, keeps the busy state and shows the result, and the CLI parses and prints. The agent's
load-balancer report is `LoadBalancerStatus`. A test fails when the view model calls kind's steps itself again.

Resolved differences: `dockyard cluster edit` now starts from what the cluster has, as the dashboard did, so a chart
removed by hand is installed again when asked for instead of being taken as there; and its upgrade prints the stages the
dashboard showed ("Saving what runs in…", "Putting back what ran in…"). The CLI still refuses a change to or from the
host folder in `edit` (it points at `recreate --file`), where the dashboard makes the cluster again after asking.

## 2026-12-01: The cluster commands run under three named rules, and the add-on boxes come from Kind's list

Audit findings code-48 and code-47 (#302). Each of the cluster commands spelled its own chain of conditions, and some
differed. They are now three rules in `ClustersViewModel`, pinned per command and condition by `ClusterCommandRuleTests`:

- **`CanRunKind`** (not busy, the Linux engine, kind installed): create, make a lost cluster again, delete, duplicate,
  recreate, upgrade, and on a running cluster the add-ons and use context. A kind run, a kubeconfig write and a definition
  write happen one at a time.
- **`IsIdle`** (not busy, the Linux engine), without kind: start/stop (Docker's own) and the load balancer (a definition
  and the agent's wants), and forgetting a lost definition.
- **`CanReadRunning`** (the Linux engine, a running cluster picked), also during a run: open Headlamp (with Headlamp),
  copy its token (kubectl in the node, no kind), copy the kubeconfig (with kind).

Resolved differences: the row's delete now needs kind (it opened a dialog that then failed with "kind is not
installed"); the row's start/stop, forgetting a lost definition and the load balancer wait while a run goes on (the load
balancer's save could be overwritten by a recreate in progress); the load balancer and Headlamp's token no longer need
kind, which neither uses. A start or stop from Containers' toolbar goes through the same rule and says it waits, because
its `Run` used to clear the busy state of a kind run still going. Row commands (`Command<T>`) now take a rule too.

The create and add-ons dialogs build their boxes with `AddonChoices` from `ClusterAddons.All` and its `Choice` text, so a
new add-on appears in both. What one needs is ticked with it and unticked dependents go with it (the dialogs only did the
first, so Headlamp could be kept while Traefik was unticked); a definition or cluster that has Headlamp alone opens with
Traefik ticked; Create and Apply also stay off while `ClusterAddons.Problem` has something to say. The storage choices
are `AddonChoices.StorageField`/`StorageOf` for both.

## 2026-12-01: An add-on says what it needs, and what follows its install is one list with one failure rule

Audit findings code-47 and code-73 (#302). The rule that Headlamp needs Traefik (its Ingress has the class `traefik`)
lived only in the dashboard's two dialogs, so `dockyard cluster create --addons headlamp` made a Headlamp nobody could
reach. Each `ClusterAddon` now carries its choice text (`Purpose`, `Aside`, `Choice(cluster)`) and `Requires`;
`ClusterAddons.Problem`/`Require` is the rule. The CLI refuses such a list as a usage error before it runs anything
(create and edit alike, `edit` now reads its options before it looks at the engine); `KindActions.Create`,
`KindActions.EditAddons`, `ClusterLifecycle.Create` and `ClusterLifecycle.Remake` refuse it before anything is saved,
pushed or deleted, so recreating or upgrading an older definition with Headlamp alone stops with the sentence instead
of losing the cluster. Chosen over adding Traefik silently: the list a person typed is what the definition says.

What follows the charts (VictoriaMetrics' alias, cert-manager's `dockyard` issuer, the declared domains' issuers,
Headlamp's address) is `KindActions.FollowUps`, run by `RunFollowUps` for Create and EditAddons alike. The two disagreed:
in Create a failing issuer or Headlamp address was said and the rest went on; in an edit it threw after the charts were
already in, so the definition was not saved and the edit was reported failed. Chosen: Create's rule for both. The chart
runs once Helm is done; only its address or issuer is missing, and the line says which. A bug (anything but
`InvalidOperationException`) still ends the run. The order is now the edit's: the issuers before Headlamp's Ingress, so
its certificate is asked for once the issuer is there.

## 2026-12-01: A program that cannot be started is said in words

Follow-up of #286. A process that could not start kept .NET's text in every app, e.g. "An error occurred trying to
start process 'docker' with working directory '/w/src'. No such file or directory". `KnownFailures.Plain` now says
"docker could not be started: it is not installed or not on PATH.", or "... <path> does not exist." for a full path;
`ErrorLog.Explain` still writes .NET's text to the app's log. The file's name is only in .NET's message, so it is read
from there, and only for error 2 (ERROR_FILE_NOT_FOUND, ENOENT); any other `Win32Exception` keeps its own words. Tests
start a missing program for real on each OS, so a change in .NET's wording fails them.

## 2026-12-01: Every source file holds one top-level type, named after it

Audit findings code-08, -17, -27 (#287, Setup part). A file declares one top-level type and is called `Name.cs`; a part of
a `partial` type may be `Name.Part.cs` (`DockyardSetup.Settings.cs`, `View.axaml.cs`). Nested types stay inside their
type's file. There is no exception for small types: a record, an enum, a delegate, an interface and a `file`-local type
each get a file of their own, or become nested in the one type that uses them. Test projects follow the same rule, so a
fake shared by several test classes is a file of its own. Files that declare no type (top-level statements) are left
alone. `OneTypePerFileTests` parses each file with Roslyn and fails on a second type or a file name that matches none;
it covers every folder under `src` and `tests`, found on disk, and fails on a C# file anywhere else, so a new project
is under the rule from its first file. A view's code-behind is `View.axaml.cs`, a part of the view's partial class.
(#287 closed with the dashboard, the tray and `src/Shared`, findings 31, 42, 60.)

## 2026-12-01: The tray's controller keeps what it starts in the background, and says when it has settled

Follow-up of #296 (#377 gave the tray its log). A refresh starts the container list without awaiting it, and its
failure is written to `tray-errors.log`; a test that ended meanwhile deleted the log while that write held it, about 1
run in 50 on Windows. `TrayController` now keeps every task it starts on its own (refreshes, the container list, menu
actions) and `Settled()` completes once they and what they started have finished. The tests await it before the log
goes. The tray app does not wait for it at quit: a call stuck on an engine would hold the quit, and the log stays.

## 2026-12-01: LocalPipe always has an instance waiting, as HostPipe does

Follow-up of #296 and #355. `LocalPipe.Serve` (the dashboard's `show`/`quit` pipe) made one instance, read its line,
disposed it, then made the next. In that gap Windows has no pipe of that name, so `TrySend` reported failure and its
caller fell back to starting the dashboard again; on Linux .NET's pipe is a unix socket that closes with its last
instance, so a client that had connected meanwhile sat in the closing socket's backlog: its connect and write succeeded
and its line was lost. Now the next instance is made before a connected one is read or a failed one let go (at most two:
the one read and the one waiting), one thread still handles the lines in order, and the test that resent a line until it
arrived sends it once; a stress test sends 240 lines from six clients at once and needs every one.

## 2026-12-01: Shell blocks, cluster create and add-on edits take named options

Audit findings code-10, -67, -78, -85 (#291). A literal `true`, `false` or `null` decided whether a shell profile got
Dockyard's block or lost it, whether a cluster got a load balancer, and whether NFS was added to, removed from or left
on a running cluster. Each is now said by name:

- **Shell profiles:** `ShellProfiles` has `Add` and `Remove`, set by name (required init properties, so a fake cannot
  swap them by position), over `ShellSetup.Add`/`ShellSetup.Remove`.
- **Cluster create:** `KindActions.Create` takes the `ClusterDefinition` itself; the load balancer (which publishes the
  cluster's Ingress names), storage, add-ons, kind config and node image all come from it, so the CLI and the dashboard
  can no longer pass a definition that disagrees with the other arguments. The CLI builds a `ClusterRequest` by name from
  its options.
- **NFS on a running cluster:** `NfsChange` (`Leave`, `Add`, `Remove`), decided once by `NfsStorage.Change(from, to)`
  for the dashboard and the CLI alike.
- **The agent's service containers:** `ServiceWant` (`Run`, `Remove`, `Leave`); dockyard-nfs's rule is `NfsWant`.

## 2026-12-01: The CLI's failures are plain words too; the exception goes to cli-errors.log

Follow-up of #286. A command that failed printed the exception's own message, so a bug reached the terminal as "Object
reference not set to an instance of an object." and left no trace. The CLI's catch-all now goes through the same
`ErrorLog.Explain` as the dashboard, the tray and setup: `cli-errors.log` next to theirs gets the whole exception under
the command's words (`dockyard cluster create`, never its arguments, which can hold a path or a value that does not
belong in a log), and the terminal gets `KnownFailures.Plain`. Exit codes stay: 2 for wrong arguments, which keep their
own words and write no log, 1 for everything else. `PlainErrorRuleTests` now covers the CLI.

## 2026-12-01: Errors are plain words; the exception goes to the app's log

Audit findings code-06, -38, -57 (#286). The dashboard, the tray and setup showed an exception's own text, so a bug
reached the screen as "Object reference not set to an instance of an object." and left no trace. Every failure they
show now goes through `ErrorLog.Explain` (the dashboard's `Failures.Explain`): the whole exception is written to the
app's log (`dashboard-errors.log`, `tray-errors.log`, `setup-errors.log` in `%LOCALAPPDATA%\Dockyard\logs`), and what is
shown is `KnownFailures.Plain`: the message of a failure Dockyard expects (the engine's, the agent's, Dockyard's own
`InvalidOperationException` and `ArgumentException`, files, processes), the transport's in words ("Nothing answered: the
connection was refused.", "It did not answer in time."), and for anything else "Something went wrong inside Dockyard.
The details are in <log>." The tray's menu line is shortened as before; its tooltip has the whole text.

- **Left as their own words:** wrong arguments (`ArgumentException` from Dockyard's parsers), an endpoint
  `DockerEndpoint` cannot use, and a compose file's YAML problem with its line. `PlainErrorRuleTests` fails on any other
  `e.Message`/`ex.Message` in the dashboard and the tray. daemon.json's JSON check says the line and position instead of
  System.Text.Json's text.
- **The guest agent no longer sets `UseSystemResourceKeys`** (owner, 2026-12-01: folded into #286), which the
  2026-11-30 entry below kept: its log lines are what dockyard-agent.log shows. No project sets it, and a test fails if
  one does.
- **The CLI's catch-all was not changed here;** the entry above gives it the same rule.

## 2026-12-01: A loop that retries writes the first failure of a stretch and the recovery to its log

Audit findings code-15, -30, -34, -58, -64, -90, -97 (#296). The background loops kept retrying and said nothing, so a
lasting failure (an agent too old for a request, a locked keychain, a JSON shape that no longer reads) looked like a
feature that does nothing. They now go through `FailureStretch` (Dockyard.Engine): the first failure of a stretch, a
different one within it, and the recovery are each one line; a failure that `KnownFailures` does not expect (not the
engine's, the agent's, the transport's, the file system's, or Dockyard's own `InvalidOperationException` and
`ArgumentException`) is written with its trace. They retry as before; failures that used to end a loop (a timeout's
`OperationCanceledException`, a bug) are written and retried too.

- **Where it goes:** dockyard-host's idle check and port follower to `host.log`; the agent's two watch loops to its
  output, which dockyard-init in WSL now appends to `/var/log/dockyard-agent.log` (1 MB, then `.1`) with the exit code
  of every crash, instead of `/dev/null`; the Mac helper's undecodable control lines to its log, once per message type;
  `LocalPipe.Serve`'s pipe failures and each line its handler failed on, with the handler's exception, to the caller's
  log (the dashboard's `dashboard-errors.log`).
- **The tray has a log of its own:** `tray-errors.log` next to `dashboard-errors.log` (`ErrorLog`, shared with the
  dashboard). Its stderr reached nothing on Windows. A refresh that fails, containers that cannot be listed and the
  background duties' warnings and errors go there. Containers that cannot be listed are emptied from the menu rather than
  kept, so Start and Stop never act on a state that is gone.
- **The HTTPS certificate and domains loop** stays silent while the engine is not there (it waits for it) and reports any
  other failure through the duties' progress as a warning, once per stretch.

## 2026-12-01: Setup stops a Linux tray by its whole path, as it does the dashboard

Follow-up of #295 and #358. `StopTray` matched `/dockyard-tray$`: any process whose command line ended in that name,
such as a copy elsewhere, and not the installed tray when it was started with arguments. `LinuxLayout.TrayProcesses`
matches `/usr/lib/dockyard-tray/dockyard-tray` or the tarball's `~/.local/lib/dockyard-tray/dockyard-tray`, then a space
or the end, through `ProcessPatterns.Executable`; `EmbeddedTrays` (the trays the apps carried before) uses it too
instead of .NET's `Regex.Escape`, which pgrep's POSIX expressions do not read the same way. A test fails when a file
under src passes `StopMatching` a pattern written by hand. `EmbeddedTrays` is gone since (#482).

## 2026-12-01: MacLayout holds only paths; the Mac's other jobs have a class each

Audit finding code-20 (#289). `MacLayout` held paths, release pins, launchd plists, administrator scripts, bundle
discovery, plugin moves and release-file parsing. Now: `MacLayout` paths, names and labels only (a test fails on any
field that is not a constant, a property that is not a path, or a method other than `PluginDirIn`); `MacReleases` the
arm64 pins, the release asset names and the VM release file's Docker version, next to `MacDockyardSource`; `MacBundles`
where the app bundles are and what runs from them; `MacLaunchd` the plists and launchctl commands; `MacScripts` the
administrator scripts (resolvers, PATH wrappers, the CLI link, the uninstall steps) and the bundle swap; `MacPlugins`
setting another app's linked plugin aside and putting it back. The plugin moves are not in `MacComponents` as the
audit suggested: that class is macOS-only, and the moves are tested on every system. `ContextToRestore` went to
`MacSetup`, which uses it.

## 2026-12-01: The VM's agent is wiring over parts that each do one job

Audit finding code-63 (#307). `Agent` proxied docker, forwarded ports, ran the Mac's control channel, watched containers,
reported memory, trimmed the disk, set the clock, powered off and was every caller's process runner. It now only listens
on the vsock ports and starts its parts: `DockerProxy` (also used by the Windows endpoint), `Forwarder`,
`ControlChannel` (given what the clock, saver and stop messages do), `PortWatcher`, `MemoryReport`, `DiskTrim`,
`GuestSystem` (clock and power-off) and `Processes` (the process runner for NetworkRules, the API server and the saver).
Behaviour is unchanged: the code moved as it was, catches and log lines included; `AgentPartsTests` test each part.

## 2026-12-01: The dashboard tests share one headless app, started before the first test

A full run failed now and then in Avalonia's headless set-up with "a different thread owns it". Avalonia's UI thread is
whichever thread first asks `Dispatcher.UIThread`, and the default per-test isolation set that back to nobody between
tests. Dashboard code posts to the UI thread from background threads (`ActivityLog.Note`, `Dialog.Report`, `CliRunner`,
the log readers), so a test's background work or a test running beside it that asked in that gap became the UI thread,
and the next test's set-up failed. The tests now run with `AvaloniaTestIsolationLevel.PerAssembly`, as the app itself
runs: one UI thread for the whole run, claimed by an assembly fixture (`TestApp.Started`) before any test starts.
`HeadlessUiTests` asks for the UI thread from another thread while tests start and fails if it ever gets another one.

## 2026-12-01: Async dashboard tests run their whole body on the headless UI thread through HeadlessUi

Found while running S14's compose tests for real. `HeadlessUnitTestSession` has no `Dispatch` for a `Func<Task>`; such a
body binds to `Dispatch<Task>(Func<Task>)`, which returns the body's task unawaited, so every `Ui(async () => …)` test
ended at its first await and its later asserts never counted. `HeadlessUi.Run` awaits the body inside the dispatch;
every async test goes through it, and a test fails when a test file hands an async body to the session itself. Making
them count showed one test that never checked anything: S11's compose-file check, which set the file it already had (so
nothing loaded) and expected `docker compose config` to fail on a missing context, which it does not (config reads only
the files); it now loads the file and checks the context in the arguments.

## 2026-12-01: A setup run's decisions are a SetupPlan, and Apply only carries it out

Audit finding code-09 (#289). `DockyardSetup.Apply` decided and acted in one 100-line method, with the dashboard choice
and the new install's leave-outs as unnamed compound conditions. `SetupPlan.For` now decides, before anything changes,
from the catalog, the request's flags, headless, what the host has and what settings.json removed: the problems, the
dashboard, what stays removed and what the request adds or removes. Each rule has a name: `DashboardAsked`,
`LeftOutOfNewInstall`, `Changed`, `RemovedSetting`, `NeedsAdding`/`NeedsRemoving` (asked of the host when the run gets
there, as before), `Steps` and `Unfinished`. `SetupSteps` numbers the steps and reads the host's phase markers. Apply
saves the choices, runs the install, the adds and removes and the shell, then checks the outcome. `SetupApplyTests`
pinned the old Apply from outside before the split and still pass; `SetupPlanTests` test the rules on their own.

## 2026-12-01: Updates is split by job, and pinned downloads use the client of the host that owns them

Audit finding code-11 (#289) and the rest of #290. `Updates` held titles, Windows' version probes, release pins, a shared
settable `HttpClient`, the component index, downloads and version parsing. It is gone:
- `ComponentTitles.Of` (the names people read), `WindowsVersions` (what is installed on Windows, and its latest),
  `DockerReleases` (the x86_64 Docker pins for Windows and Linux), `ComponentIndex` (components.json, the component and
  asset names, requirements, tags), `Downloads` (an HTTP fetch with retry and atomic replace, given the caller's client)
  and `SemVer.Find`/`SemVer.FindPlain` (version parsing).
- `PinnedDownloads` is an instance holding an `HttpClient`, as `ComponentReleases` is; `Pinned` keeps only the table of
  pinned versions and hashes. Each host makes one client (`Downloads.NewClient()`) for both: `WindowsHost` and the
  elevated worker pass them down to the machine steps, `LinuxComponents` and `MacComponents` hold them for their host.
  Nothing in Dockyard.Setup has a static `HttpClient`; a test checks the whole assembly, and that neither class's
  constructor has a default. `PinnedTests` no longer run alone.

## 2026-12-01: Charts, disk categories, folder listings and imports keep to their own data

Audit findings code-41, -52, -54 and -70 (#317, #318, #319).

- **Sparklines** take how many samples a full chart holds from `ContainerItem.HistoryLength` (their `Slots`), and with
  more samples than slots they fill the width instead of drawing left of it. The "Last 60 seconds" line reads the same
  constant, as docker sends one sample a second.
- **Disk categories** carry a `DiskKind`; the label is shown, never matched. Prune and Clean everything go by kind, Clean
  everything over every kind in the enum's order (stopped containers first), and an unknown kind throws instead of
  reclaiming 0 B in silence.
- **A whole-tree read** (a stopped container, a volume, an image) belongs to its source (`ArchiveTree`), not to the
  click that started it: a click on another folder while it runs stops the first listing waiting, and the new one gets
  the same read. Before, the cancelled click also cancelled the read, and the new listing swallowed that as its own
  cancellation and showed nothing. A listing now ignores only its own cancellation; a timeout shows as an error.
- **Import from Docker Desktop** removes the source's empty image from the source and the target's from the target. An
  image already gone is fine; one that stays is named in the import's log with its engine. Checked against two fake
  engines only: this machine has no Docker Desktop.

## 2026-12-01: Containers and Images sort by a column; Containers are kind, Compose, the rest by default

Owner request (#339). Each list has a header row of column names; a click sorts by that column, the next click reverses
it, and the arrow beside the name says which way (up is ascending). The choice is kept per list in dashboard.json
(`Sorts`); a saved column that no longer exists falls back to the list's own order.

- **Containers:** Type (the default: kind clusters, then Compose projects, then containers of their own, each by name),
  Name, Image and State (running first). A column orders the top level (a cluster or project by its name, its first
  image, whether any of it runs) and the rows inside each group alike; Dockyard's own row stays last whatever the order.
  The names, images and the running state shown are what the columns sort by; usage is left out, as it changes every few
  seconds and rows would keep moving.
- **Images:** Name (the default, A to Z), Usage, Created and Size. Usage, Created and Size start from the most, newest and
  largest, as people mostly want them; untagged images stay after the tagged ones when sorted by name, either way.
- **Volumes, Networks, Builds (#411):** Volumes by Name (the default; anonymous volumes stay last either way) and Size
  (largest first). Networks by Name (the default; Docker's own networks stay last either way) and Type, the driver.
  Builds by Started (the default, newest first), Name and Took (longest first, running builds before the finished ones).
- Rows a column does not tell apart keep the list's own order after it (`RowOrder`), so equal rows never swap between
  reloads. Sorting rebuilds the rows through the same code as a reload, so picks stay picked by key and a search still
  reveals its row (unfolding its project) under any order. Before this, Compose projects, clusters and single containers
  were one alphabetical list.

## 2026-12-01: Containers picks and works with the lists' own code, and compose runs one way

Audit findings code-49 and code-50 (#303). `Selection<TRow>` is the Explorer-style pick of 2026-11-23 once: picking,
the header box (every row that can be picked: in Containers not Dockyard's own rows, which the other lists' copy counted
too), and picks kept by key while the rows are made again. `SelectableSection` and `ContainersViewModel` both hold one.
`ListSection` is the base of every list screen, Containers included: its busy bar, `Run` and `Each` (one action on
several rows, going on past failures that come together in one toast). A container's own start, stop or restart now
goes through `Each` too, so it shows in the busy bar and Activity like a bulk one, and waits while other work runs.
`ComposeProjects` holds every compose action, from a project's row and from its detail, and the remembered compose
files: compose runs on the session's context, its command and output go to Activity (or to the dialog for Remove
containers, which the shell logs), and a failure is a `ComposeFailedException` with compose's last line. Remove
containers used to log nothing in Activity and named the exit code with the dialog's whole progress. Tests fail when
another dashboard file builds compose arguments, or Containers keeps picks or busy state of its own.

## 2026-12-01: docker, kind and kubectl get one context: the one the dashboard shows, or default

Audit findings code-51 and code-74 (#304). `DockerContext.ForCli` is the rule: the context named, or `default` while
none is. The dashboard asks `EngineSession.CliContext` (its resolved context through that rule); Kind applies it in
`KindActions`, `ClusterLifecycle`, `ClusterShell` and `KindCli.Environment`. The copies disagreed: seven sent `default`
when the session had no context yet, while the container and image terminals, the image scan and kind's
`DOCKER_CONTEXT` passed the empty string, which docker reads as "the current context" at the moment it starts. Chosen:
`default` everywhere. It is what `DockerContext.Resolve` itself falls back to, and an explicit name means kind and the
docker execs that follow it reach the same engine even when the current context changes between them; an empty value
let them differ. In practice the session has a context before any of these run, so nothing visible changes.
`ClusterShell` is the only way to a cluster's kubectl: the control plane's name (`<cluster>-control-plane`), the admin
config and `apply` through an argument are spelled there alone, and the add-ons, storage, backup and the CLI take a
`ClusterShell`. Tests fail when another file reads `EngineSession.ContextName` for a command, falls back to `default`
by hand, or names the control plane or admin.conf.

## 2026-12-01: Setup's layers depend one way: Core, then Hosts, then the facade

Audit finding code-12 (#288). `Dockyard.Core` named hosts (`MacLayout`, `WindowsHost`, `WslDistro`, `Winget`) and the
facade (`SetupArguments`, `PublicDomainCheck`), while every host used Core. Now `Dockyard.Core` uses neither,
`Dockyard.Hosts` uses Core only, and the facade (`Dockyard.Setup`) uses both:
- **Down to Core**, as the vocabulary and building blocks the hosts share: `EngineId`/`EngineIds`, `EngineInfo`,
  `ComponentInfo`, `Release`, `InstallPhases`, `ICommandRunner`/`ProcessRunner`, `OsInfo`, `WslDistro`, the package
  managers, `ToolComponents` and `ToolLedger`, `PublicDomainCheck`. Each system's engine table (context and endpoint per
  engine) is `EngineTables`, so `EngineIds.ForContext` needs no host; the Windows contexts' names are in `Paths`.
- **Up to Hosts**, what works on a host: `Https`, `DomainDeclaration` (declaring and removing a domain; the name rules
  stay in `DeclaredDomains`), `ElevatedWorker` (the elevated copy's dispatch; `Elevation` keeps starting it and its log)
  and `WindowsDockyardSource`.
- `--source` and `--assets` are read by `SourceAndAssets` in Core, for setup's arguments and the elevated worker's.
- `Paths.DockyardCliExe` is the Windows path only; the facade asks the host (`IEngineHost.CliExe`).
- The dashboard and its tests import `Dockyard.Core` project-wide, as they do `Dockyard.Kind`.
- `LayeringTests` reads every type's signatures and IL in Dockyard.Setup and fails on a reference to a higher layer, and
  on a file whose namespace is not its folder's.

## 2026-12-01: Each host has its own ComponentReleases; nothing about update checks is process-wide

Audit finding code-19 (#290). Updates held settable statics (`InstalledComponent`, `IncludePrereleases`, `LocalAssets`)
that every facade constructor and the elevated worker overwrote, and whose defaults said nothing was installed, so an
update whose `requires` was not met was offered. The index, requirement and download logic is now `ComponentReleases`,
an instance made with what is installed, whether prereleases count and the `--assets` folder, none of them optional:
- **Owned by the host**, because the hosts are what download: Windows from `Updates.Installed`, the Linux and Mac
  components from their own `Installed`. The facade no longer touches it; the elevated worker makes its own from
  `--assets`, as before.
- **`--assets` is given when the setup is made**: `DockyardSetup.ForThisMachine(assets)`/`ForCommandLine(assets)`,
  `HostFactory.Create(assets)`, and the CLI's and the dashboard's factories take it, instead of a static the app set
  first. `Elevation.Run` passes it on explicitly; the steps that download nothing pass none.
- **Prereleases** are read from settings.json at each check, as the hosts read the download source.
- (Superseded the same day by "Updates is split by job".) `Updates` keeps what is stateless: titles, Windows' version probes, the index parser, `RequirementsMet`, `ReleaseTag`.
  `Updates.Http` stays the one shared `HttpClient` for pinned tool downloads (no setup writes it; only `PinnedTests`
  swap it, alone in their collection); `ComponentReleases` takes its own client, so its tests run in parallel.
- A test reflects over `Updates`, `ComponentReleases` and `DockyardSetup` for any settable static, and checks that
  `ComponentReleases`' inputs have no default.

## 2026-12-01: Setup stops a Linux dashboard by its whole path, in either install folder

Follow-up of #295 (the Mac rule of #353) and #294. `LinuxLayout.DashboardProcesses` matches the command line of
`/usr/lib/dockyard-dashboard/dockyard-dashboard` or the tarball's `~/.local/lib/dockyard-dashboard/dockyard-dashboard`,
then a space or the end, as `MacLayout.ProcessPattern` does; both share `ProcessPatterns`, which escapes for pgrep's
POSIX regular expressions. `/dockyard-dashboard$` missed a dashboard started with `--section <name>`, which is how the
CLI, the tray and setup start it, so an update or removal left it running. Both folders count because a package and a
tarball can change places in one setup run. On macOS docker's CLI plugins go to `DockerContext.ConfigDir`'s
`cli-plugins` (`$DOCKER_CONFIG/cli-plugins`, by default `~/.docker/cli-plugins`), the folder docker looks in; a test
fails when another file than DockerContext.cs builds `.docker/config.json` or `.docker/cli-plugins`.

## 2026-12-01: Clearing Activity keeps only the steps of work that still runs

#349. Clear empties the Activity log and sets the status bar to **Ready**; finished work and errors leave both. Work that
still runs (an `ActivityLog.Working` scope: a dialog's action, an engine start) keeps its step line in the log and in the
status bar until it ends. Only the step line stays, not the lines noted under it before the clear: log lines are not tied
to the work that wrote them, and what such work notes after the clear is logged as usual.

## 2026-12-01: The dashboard's container list ignores a container once docker removed it

#347. Docker marks a container `dead` while it removes it, so a refresh that read the container in that window returned
it as dead after its `destroy` event had already removed the row, and no later event removed it again: the row stayed
for the session and opening it found nothing. `ContainerStore` remembers the ids it removed (docker never reuses a
container id) and drops later reads of them, single or in a full list; the memory goes with an engine switch or loss.
A container docker itself reports dead (a removal that failed) still shows as dead. The tray reads the whole list on each
refresh and keeps no rows between reads, so it has no such state.

## 2026-12-01: Whether the dashboard is there is one rule, ComponentRules.PresentByFiles

Audit finding code-05 (#285). The dashboard is there when its files are, and is never written to or read from
settings.json's `RemovedComponents`: a stale entry there would otherwise make the rows, the Remove guard and setup
disagree. `ComponentRules.PresentByFiles` names such components; the facade's `PresentByFiles` is the one place that
asks the host (`HasDashboard`), and `IsPresent`, the update check's rows, `Change`, `Apply`'s new-install leave-outs and
`ComponentRules.Removed` all go through them. What a setup request does with the dashboard (`--with`/`--without`
dashboard, `DashboardChoice`) stays its own decision: that is the request, not whether it is there.

## 2026-12-01: A setting is one entry with what reading and changing it does; Reload copies the serializer's list

Audit findings code-04 and code-13 (#284). `SettingDefinitions.Entries` lists each setting once as a `Setting`: its
`SettingDefinition` (the words front ends show, unchanged), a `Get` and a `Set`, and for an engine's daemon.json the
`EngineId` it belongs to. `GetSetting`, `SetSetting`, `CheckSetting` and `Overridden` look the key up there and call
the entry, so there is no switch and no default arm: a key that is no entry on this machine (`engine-file:mac`, a typo)
throws `ArgumentException` and never reaches an engine's file. A setting that is only a value in settings.json is one
`Toggle(...)` or `Minutes(...)` line; one with side effects calls the facade's `Set…` method for it. Adding a setting is
now its key, its entry and its `Settings` property. `SettingDefinition` stays a plain record, so the dashboard and the
CLI compare and show it as before. `Settings.Reload` copies every property through `SettingsJson`'s own property list,
the list `Save` compares, so a new property can no longer be left out of it; a test changes every property in another
copy and fails when a reload and save would write any back. settings.json's format is pinned by a test.

## 2026-12-01: The tray, the dashboard and dockyard-host talk in typed messages; sections are opened by id

Audit findings code-32 and code-59 (#305). dockyard-host's requests are `HostRequest` (Shared/HostPipe.cs) on both sides,
with `HostPipe.Error`/`Failure` for the `error ` answer; dockyard-host itself answers a line it does not know. What the
tray, the CLI and a second dashboard ask the running dashboard is a `DashboardCommand` (`Show(SectionId?)`, `Quit`), and
a section is a `SectionId`: each sidebar section carries its id, and `ShowSection` matches on it, so renaming a title
changes nothing the tray or a command asks for. The wire lines are unchanged (`show tools`, `quit`, `domains on`, ...)
and pinned by tests. `--section` now refuses a name that is no section, listing the ones there are; before it opened the
dashboard wherever it was. A line from an older or newer sender naming an unknown section still just shows the window.
The CLI now takes Shared's types from Dockyard.Setup, as the tray does, instead of compiling its own copies.

## 2026-12-01: dockyard-host's pipe always has instances waiting, and an ask waits for one as long as it may

From the flaky HostPipe tests (NEEDS-OWNER X1-2). `HostPipe.Serve` made the next instance only after handing a
connected one off, so when the answer was quick the pipe name vanished for a moment and `Ask` took that for no
dockyard-host. Now four accept loops each keep an instance waiting, making the next before letting one go, and `Ask`
waits for a free instance until the request's own timeout instead of a fixed 2 seconds, after which a burst of asks under
load timed out queued behind the one instance.

## 2026-12-01: A Linux host's package manager is the first os-release id that names one

#293 (audit finding code-21). `OsRelease.Family` is the one mapping: `ID`, then each `ID_LIKE` in order, and the first
that names a family wins: `ubuntu`/`debian` apt, `fedora`/`rhel`/`centos` dnf, `arch` pacman, `suse`/`sles`/`opensuse*`
zypper. setup-linux.sh does the same as a case statement, because it runs as root before Dockyard's own code can be asked;
a test runs both over os-release files copied from fifteen distributions' own images and fails when they disagree. Before,
the C# copies tried apt and dnf over every id before pacman and zypper, so an `ID=arch ID_LIKE=debian` system was apt to
setup and pacman to the script. `HasPackages`/`PackageManager` stay apt and dnf only: Dockyard's own packages and the
kubectl and helm repositories exist for those two, so pacman and zypper hosts get Docker from their distribution and
Dockyard from the tarball, as before. Amazon Linux 2 and CentOS 7 (yum only, both past end of life) still read as dnf.

## 2026-12-01: One label rule decides which of Dockyard's own containers are shown

Audit findings code-44, -62 and -69 (#301). `ContainerLabels` in Dockyard.Engine holds `dockyard.helper`,
`dockyard.service` and kind's node label, with the rule: a **helper** (a volume or image holder, a scan) is hidden
everywhere, from the dashboard, the tray's list and an import, and gets no domain; a **service** (dockyard-dns, -proxy,
-etcd, kind's cloud provider, dockyard-nfs) is shown under Dockyard's own row, is not managed by the user, gets no domain
and does not count as use of the engine. The dashboard's `IsSystem` treated helpers as system containers too, which
could never matter because the store had already dropped them; that branch is gone. Helpers getting no domain is new:
before, a scan that was running got one for its few seconds. The empty image's name and the alpine pin are
`HelperImages`. `OneDefinitionTests` fails when any source file other than the one that defines it spells one of these
labels, images, sockets, pipes or addresses again.

## 2026-12-01: The agent's API, endpoints and ports are defined once in Dockyard.Engine, and the Mac's copy is generated

Audit findings code-61, -68, -75 and -88 (#306). The request and reply types, the op names (`AgentOps`), where the agent
and engine listen (`EngineEndpoints`), the vsock ports (`VsockPorts`), the guest's addresses (`GuestAddresses`), the zone
(`DomainNames`) and dockyard-etcd's endpoint and prefix (`ExternalDnsStore`) live in Dockyard.Engine, which the agent, the
apps, Kind, setup and dockyard-host on Windows all reference. `WslPaths` no longer names the pipes.

The Mac's dockyard-host is Swift and cannot reference C#, so `macos/DockyardVM/Sources/DockyardVMCore/AgentContract.swift`
is generated from those definitions by `SwiftContractTests` (tests/Dockyard.Agent.Tests), which fails while the file
differs and also fails when another Swift source spells one of its values itself. Generated by a test rather than by the
Swift build, because the Mac build has no .NET and the tests run on every OS. The control message's JSON keys and a UDP
frame and forward header of the agent's are in the contract too, and the Swift tests check its own encoders against them.
So are the lines on the Mac's `run/vm.sock` (`VmControl`: `status`, `start`, `stop` from setup's `MacVm`, and the
helper's replies), since 2026-12-01.

**What the Mac refuses for host.docker.internal** is now the agent's list plus its own DNS relay (15353): before, the Swift
copy lacked 2384, where dockyard-proxy sends what it cannot route. A container on the Mac could reach that port on the
Mac's loopback, where nothing of Dockyard's listens today, but the list is meant to be the same everywhere.

## 2026-12-01: Components and engines are enums inside Dockyard; their names stay at the edges

Audit findings code-28 and code-39 (#292).
- **Components** are `Component` members everywhere in `Dockyard.Setup`: the catalogs, `IEngineHost`, the rules, the
  install request and the elevated step. The Linux host's own Docker packages got a member of their own,
  `SystemDocker`, so Windows' `Engine` (Dockyard's Windows engine) and the system's Docker are no longer one id with two
  meanings. A name is still what is stored or sent: settings.json's removed components, updates.json, the rows the apps
  show (`ComponentRow.Id`), the arguments of the elevated step and of a handed-over step, and the tool ledger. Those
  names did not change: `ComponentIds.Name` gives every member its enum name, and `SystemDocker` "Engine", what earlier
  Linux installs stored. A name is read back only against the host's catalog (`ComponentIds.Find`/`Parse`), so another
  system's component or a misspelt one is not found rather than misread; a stored name no catalog holds is left alone.
- **Engines** are `EngineId.Linux` and `EngineId.Windows`, named "linux" and "win" on the command line, in setting keys
  (`engine-file:linux`) and in the user's daemon.json files. The facade still takes the CLI's and the tray's names and
  refuses an unknown one; the dashboard passes the enum.
- **The Linux engine, one definition.** The dashboard had two: `IsLinuxActive` and the cluster and volume checks
  compared the docker context with "linux", while `EngineSession.EngineId` also took `dockyard` and `default` off
  Windows. Now it is the one Dockyard engine the current context reaches, by `EngineIds.ForContext`: the context in the
  host's engine table (Windows `linux`/`win`, macOS `dockyard`, Linux `default`), or off Windows also `default`, which
  setup points at Dockyard's engine (the system's dockerd; the linked socket on macOS). Every caller asks
  `EngineSession.Engine`: the engine switch, Start engine, the clusters' WSL folder and the volumes' WSL folder. On
  Windows nothing changes. Off Windows the switch is never shown, and `linux`, `win` and Linux's `dockyard` contexts,
  which Dockyard never makes there, no longer count as its engine. Where images and containers live is
  `ComponentRow.HoldsContainers`, from the engine table's components, instead of the dashboard naming "Engine" and
  "LinuxEngine".

## 2026-12-01: install.sh is the only shell one-liner; install-mac.sh is gone

The owner, 2026-12-01: "dont want duplicate scripts". This supersedes the bullet below that kept `install-mac.sh` as a
byte-for-byte copy of `install.sh` for the macOS address. `install.sh` already picks the command by `uname`, so the
README and byhofman.dev (`src/content/apps.ts` in byhofman/website) give `install.sh` for macOS and Linux alike, and
`tests/oneliners` runs it as both. Anyone who saved the old `install-mac.sh` address gets a 404 from
raw.githubusercontent.com and takes the address from the README.

## 2026-12-01: Clusters and the CLI run docker, kind and helm through one runner in Dockyard.Kind

Audit findings code-77 and code-87 (#310). `SharedStorage.Docker` was the docker runner of every add-on and the CLI,
beside four more ways of starting a process (ClusterShell, KindCli, ClusterAddons' helm, KindActions' helm). Now
`CliProcess` is the only place Kind and the CLI start a command and read its output, error and exit code, and
`DockerCommand` runs docker through it; a test keeps any other `ProcessStartInfo` with redirected output out of both
projects. `SharedStorage` keeps only the shared storage class; the admin kubeconfig path and the manifest apply moved to
`ClusterShell`, which is how a cluster is reached. The runner stays in Dockyard.Kind rather than Dockyard.Engine because
the docker CLI is found there (`DockerCli`, `CliLocator`), which the dashboard also takes; `dockyard image scan` uses
`DockerCommand`, which has nothing to do with storage. The CLI's interactive processes (a shell, an editor, the
dashboard, the browser) inherit the terminal and are not run through it.

## 2026-12-01: daemon.json opens in your editor as a copy, and Apply still applies it

#330. **Open in editor** in an engine's daemon.json dialog writes the dialog's text to a copy in a folder only this user can
read (`Dockyard/editing/<engine>/daemon.json` under the app data folder) and opens it with the app the system uses for
.json files; where none is set, Windows asks which app and macOS takes the default text editor. Every save there replaces
the dialog's text, which is checked as typing is, and **Apply** applies it through the same setting as an edit in the
dialog. Closing the dialog removes the copy.

The real file is never opened. The Linux engine's file in WSL or the Mac's VM is rendered from the user's part in
Dockyard's settings before every start, so an edit inside the distro would be lost; that part's own file is not opened
either, because a save there would skip the check, the engine restart and the way back to the previous file when the
engine does not start with it. The Windows engine's file and a Linux host's `/etc/docker/daemon.json` belong to the
administrator or root, so the editor could not save them; Apply asks for approval as it does for an edit in the dialog.
A save does not apply by itself: applying restarts the engine, which stops containers, and an editor saves often. The
copy follows the editor one way: an edit in the dialog after opening reaches the editor on the next **Open in editor**,
and a save in the editor replaces it.

## 2026-12-01: One shell one-liner, one image build, and the README screenshot under branding

Audit findings code-94, code-95 and code-02 (#320, #322).
- **The one-liners read the `cli` entry's own `tag`**, as `install.ps1` (`.cli.tag`) and `component-assets.sh`
  (`.[$c].tag`) do. `install.sh` took the first `"cli/v…"` string anywhere in `components.json`, which was the
  prerelease's when the entry held only one. It has no jq to rely on, so a small awk reader walks the JSON for the
  `cli` → `tag` path. `tests/oneliners` holds an index with only a prerelease, one with the prerelease first, and
  another entry carrying a `cli/` tag.
- *Superseded 2026-12-01 (install-mac.sh is gone, see above):* **`install.sh` is the shell one-liner for Linux and macOS**; it picks the command by `uname`. `install-mac.sh` stays
  as a byte-for-byte copy because the README and the website give that address for macOS; `tests/oneliners` fails when
  the two differ.
- **`image/build.sh` is the only image build.** `build.ps1` repeated its build arguments and target table and lacked
  the guest target. On Windows `build.sh` runs in Git for Windows' sh with `DOCKER_CONTEXT` naming the engine.
- **The README screenshot lives in `branding/`**, beside the icons: `docs/` holds only what the docs standard lists
  (decisions, research, specs, audits), and a test keeps it so.

## 2026-12-01: An invalid daemon.json stops setup on Windows too, and is left as it is

Audit finding code-14 (#315). Setup used to replace a Windows-engine `daemon.json` it could not read with one holding
only `hosts` and `group`, losing everything else in it. It now stops where it configures the Windows engine, before it
changes anything there, with "`C:\ProgramData\docker\config\daemon.json` is not valid JSON; it was left as it is", the rule a Linux host's file
already had: both read the file through `EngineConfig.Parse`. dockerd does not start on such a file either, so setup
carrying on would only have moved the failure. The fix is the dashboard's daemon.json editor or the file itself.

## 2026-11-30: The tray's Update Dockyard item opens the updates rather than running them

Audit finding usability-26. The 2026-11-24 entry's **Update Dockyard to <version>** item opened the old one window and
updated everything. The tray has no window now, and an update can replace the tray's own files while it runs, so the
item does not update in the tray's process: with the dashboard it opens **Settings › Updates & components**, where
**Update all** is one click and each update names its version; without it, a terminal runs `dockyard update`. The
version in the item is the CLI's, known after the tray's own check; from the shared update state alone it reads
**Update Dockyard…**.

## 2026-11-30: Settings keep the sidebar, as its last entry

Superseded in part by 2026-12-02, "The gear is the only way into Settings": the sidebar entry is gone.

Audit findings styling-39, usability-13/21. This replaces #241's Settings that covered the whole window and closed back to
where you were. **Settings** is an entry of its own at the foot of the sidebar, apart from the sections and not one of
them; it shows selected while open, and choosing a section leaves it, so there is no close button. The gear in the title
row stays as a shortcut that opens Settings and, pressed again, goes back to the section you came from. The search box
goes while Settings are open, since it does not search them. Tools is the **Updates & components** tab, and the
dockyard.internal settings and your own domains share one **Domains** tab.

## 2026-11-30: .NET's own error texts stay in the dashboard and the tray

Superseded in part since 2026-12-01: no project sets `UseSystemResourceKeys` any more, the guest agent included; `PlainErrorRuleTests` checks it.

Audit finding usability-06. The dashboard and the tray were published with `UseSystemResourceKeys`, so a timeout reached
the screen as `net_http_connect_timedout`. The 2026-11-07 entry already turned it off for the app and the wizard for this
reason; it is now off for their successors too, and the size the texts cost is accepted. The engine's own failure (it
is not running, did not answer in time, or the account may not use it) is said in words by
`EngineUnavailableException` whatever the transport threw. The guest agent keeps the setting: nothing it says reaches
the user directly.

## 2026-11-30: Remove unused means the same everywhere, and its confirm names what goes

Audit findings usability-02/16. "Prune" is gone from the dashboard. **Remove unused…** on Images' card in Disk takes
every image no container uses, tagged ones too, while Images' own button is **Remove untagged…** and keeps tagged
images; Containers' card is **Remove stopped…** and Disk's all-in **Remove all unused…**. Every one of these confirms
says how many go and their first names, and for volumes that their data cannot be recovered.

## 2026-11-30: A container that exited 130, 137 or 143 was stopped, not failed

Audit findings usability-35, styling-33. Containers marks a stopped container that ended with an error apart from one
that was stopped: a red dot and "Failed (code N)" instead of an empty ring and "Stopped". `docker stop` ends a container
with SIGTERM (exit code 143), or SIGKILL (137) when it does not stop within its grace period, and Ctrl+C in `docker run`
with SIGINT (130), so those codes count as stops someone asked for, like 0. An out-of-memory kill also exits 137 and is
shown as stopped; its status in the detail and the row's tooltip still says the code.

## 2026-11-30: The dashboard's targets are at least 24 px, not the house's 44

Audit findings styling-15/19/21/29. The 44 px house floor is written for touch, and the dashboard is a desktop app used
with a mouse and keyboard, so it is not applied there. Every control meets WCAG 2.2's 24 px minimum instead (2.5.8, AA):
links, badges, small toggles, the setup's pick box, a row's chevron and a log tab's close button. Buttons stay 32 px and
icon buttons 28 px, as they were.

## 2026-11-30: An open file is for looking at; Edit makes it changeable

Audit finding usability-36. A file opened in Files is shown read-only, also where the files can be written (a container,
a volume after **Allow changes**). **Edit** next to its name makes it changeable and brings **Save** and **Cancel**;
saving or cancelling makes it read-only again, and so does opening another file. 2026-11-17's read-only volume and
**Allow changes** stay as they are: they decide whether files can be written at all, Edit only whether this one is being.

## 2026-11-30: The list screens keep their list readable; the detail gives way

Audit findings styling-02/03, usability-01/04/17. The five list screens (Containers, Images, Volumes, Networks, Builds)
share one layout (`PanelLayout`): the detail opens at 420 px (320 at least) and the list keeps 600 px, enough for its
names, metadata and header. A saved detail width is fitted to that when the window shrinks, and when the screen is
narrower than both (928 px) the detail lies over the list, as Containers already did. The header's actions move under
the title when they do not fit beside it, rather than being cut off. The log panel sits right of the sidebar and leaves
the page 240 px, so the sections stay reachable however small the window.

## 2026-11-30: The Mac's downloads carry a Developer ID, and an installed bundle is never changed

#243. Ad-hoc signed builds lose macOS's privacy permissions with every update, because an ad-hoc signature is a new
identity each build; one signed with a Team ID keeps them (seen with Vaultbar). Owner 2026-11-29 chose "option 1": a
signed bundle is never modified after install.

- **Release tags sign and notarize**: `packaging/macos/signing.sh` imports the Developer ID from the repository's secrets
  into a throwaway keychain and signs every Mach-O inside out with the hardened runtime (no `--deep`). `build-app.sh`
  does so for both bundles, `Dockyard.app` and `Dockyard Tray.app`, notarizes and staples each before it is zipped, and
  signs, notarizes and staples the dmg; `sign-commands.sh` notarizes the CLI and the bare dockyard-host in one zip (a
  bare binary cannot be stapled). Runs by hand and through install-tests.yml get no secrets and sign ad hoc, as before.
  With only `APPLE_SIGNING_IDENTITY` set, the scripts sign from the local keychain and skip notarization, to try it on a
  Mac.
- **Entitlements**: dockyard-host keeps `com.apple.security.virtualization` only; the CLI, a single-file .NET app that
  JIT-compiles, gets `allow-jit` and `allow-unsigned-executable-memory`; the tray and the dashboard are Native AOT and
  get none. Every binary has a fixed identifier (`com.byhofman.dockyard.*`), as a bare binary otherwise takes its file
  name, which differs between the release asset and the installed copy.
- **Setup needs no change for this**: since each app is a bundle of its own, setup only puts a whole bundle in place
  (ditto, then a rename) or deletes it, and never writes into or re-signs an installed one. Taking the quarantine
  attribute off a copy does not touch its signature. An earlier draft kept a removed dashboard inside a combined bundle
  behind a marker file; the split made that unnecessary.

## 2026-11-30: A declared domain gets a root CA of its own, constrained to it, approved once

#214 (DOK-43). A domain of the user's own, such as `dev.example.com`, that kind clusters publish to through external-dns
and Dockyard answers for, declared with `dockyard domain add` or under **Settings › Domains**.

- **A root per domain, not Dockyard's root widened.** The local CA's constraint names `dockyard.internal` and is what
  the 2026-11-06 entries rest on. Each declared domain gets a root of its own (`Dockyard CA for <domain>`), constrained
  as a critical extension to that domain alone, with IP addresses excluded and server authentication only, as the local
  CA is. Removing a domain removes its root and nothing else; turning trusted HTTPS off leaves them, as they are kept in
  `domain-ca/` beside the local CA's folder, not in it. A cluster's cert-manager gets an intermediate for the whole
  domain (`ClusterIssuer dockyard-<domain>`), not for `<cluster>.<domain>`: the names there are the user's to publish
  from any cluster.
- **Approved once, with the same rules as the local CA.** On Windows one UAC step adds the NRPT rule (to dockyard-host's
  resolver, with the comment `Dockyard declared domain`) and the root to the machine's store; the elevated side checks
  the name and that the certificate is that domain's constrained root, as it does for the local CA, and a failed step
  leaves the domain undeclared. On Linux one `pkexec` step adds the systemd-resolved routing domain and the system's
  anchor, then the user's NSS database. On macOS the resolver file needs the administrator's password and the trust
  setting the user's approval in the login keychain, as the 2026-11-24 entry has it: two prompts, the resolver first,
  so declining it leaves nothing trusted. The keys are kept as the local CA's are (DPAPI, the login keychain, a 0600
  file).
- **Checked against public DNS before any approval.** An SOA or NS record at exactly that name, asked of this
  computer's DNS servers and then 1.1.1.1 and 8.8.8.8, means the domain exists publicly, and declaring it would hide
  the real one on this computer and in every container. The command line refuses without `--even-if-public`; the
  dashboard's dialog turns into **Add anyway**. A domain nobody could check is declared with a warning. A
  subdomain of a domain that exists, the usual case, is not warned about. Names under `.local`, `localhost`, `.arpa`,
  `.onion` and `dockyard.internal`, and one overlapping a declared domain, are refused.
- **The agent answers it authoritatively**, as a zone of its own in dockyard-dns for each view, holding only what
  clusters published under it: a name nobody published is NXDOMAIN, not the public answer. On Windows dockyard-host
  answers it (#216): `host-names` lists it as a zone with its records, from the same per-zone code that writes its zone
  file, and as under `dockyard.internal` nothing is ever forwarded. Its NRPT rule is added and removed on its own, by
  that comment, so setup's rewrite of the `Dockyard` rules never touches it, and a rule of the user's own for the same
  domain is left in place. The agent keeps the list in a file, and the tray hands it over again when the agent comes
  back. Running clusters with external-dns get the new `--domain-filter` at once, and an issuer when they have
  cert-manager; a stopped cluster gets them when it is made again.
- **Uninstall finds them by name**, not by the settings: on Windows the roots by their subject and the NRPT rules by
  their comment, on Linux the anchors and drop-ins by their file names. On macOS a silent uninstall leaves the trust
  settings as 2026-11-13 found it must.

## 2026-11-30: A cluster is read with the kubectl in its control plane, and a volume's folder is worked out from its spec

#208 (the storage part, formerly #217). The cluster's Storage tab and `dockyard cluster storage` list each persistent
volume with its claim, class, size, access modes and status, and the claims still waiting for one.

- **Read through `docker exec` into `<cluster>-control-plane`**, with kind's own `kubectl` and `/etc/kubernetes/admin.conf`,
  as the shared storage class, NFS and Headlamp's token already were: the host needs no kubectl and no context for the
  cluster, and a context taken out of the kubeconfig does not break it. `ClusterKubectl` runs one `get … -o json` per
  read, and the pods, logs and Helm parts of #208 are meant to read the same way. A cluster that is stopped is not read;
  the tab says to start it.
- **Where the files are comes from the volume itself**, not from the cluster's definition, so volumes made by hand or by
  another provisioner show too: the NFS driver's `server`, `share` and `subdir` (or an in-tree `nfs` volume), a host path
  under the nodes' shared mount, or kind's node-local path with the node from its affinity. On `dockyard-nfs` the export's
  root is its volume, so a claim's folder on the engine is `/var/lib/docker/volumes/dockyard-nfs/_data/<subdir>`.
- **A folder is offered on this computer only where it really opens**, as for volumes (2026-11-17): on Windows with
  Dockyard's WSL engine through `\\wsl.localhost\dockyard`, for both NFS and the shared folder; on a Linux host only the
  shared folder (the NFS volume is under Docker's root-only folder); on macOS none. Only a path of plain names below
  those folders gets a link, so a volume made by hand with `..` in its path gets none.

## 2026-11-30: Images are scanned by Grype in a throwaway container, with its database in a volume

#218 (DOK-65). **Scan** in Images and `dockyard image scan <image>` list an image's known vulnerabilities: the count per severity, and per package its installed and fixed version and the CVE or advisory with a link.

- **Grype, not Trivy.** Both are open source, read images from the engine and write JSON. Grype does only this job, and its JSON says per match whether a fix exists and in which versions; `--fail-on` was the only extra the command needed. Trivy's own release channels were taken over in March 2026 (stolen publisher credentials pushed malicious 0.69.4 to 0.69.6 and `latest` to Docker Hub, GHCR and ECR), which a digest pin guards against, but it weighed in the choice between two otherwise equal tools.
- **A container, not a Tools component** (2026-11-25: services are containers). `anchore/grype:v0.121.3` pinned by digest (2026-11-09, past the 14 days of the pin rule), run with `--rm` and `dockyard.helper` on the Linux engine's socket, the same everywhere and nothing installed on the host. It reads the image through the engine (`docker:<image>`), which is why it gets the socket, as kind's cloud provider does: it is as trusted as the pin.
- **The database is the cost:** Grype's database unpacks to about 3.4 GB in the volume `dockyard-grype-db`, and the first download took 3.5 to 13 minutes on the owner's laptop (the second while it was busy with builds). Both the dashboard and the command say so before a first scan. After that the update check takes about 8 s and a scan of `alpine:3.20` about 9 s. Removing the volume in Volumes gives the space back; the next scan downloads it again.
- **The database is updated in a step of its own** (`grype db update`), then the scan runs with auto-update off. Seen on the owner's laptop: a scan that had to download the database first exited 0 with no output at all, and the same scan right after gave the report.
- **Grype pulls an image that is not on the engine** (it reads `docker:<name>` through the engine, which pulls), so `dockyard image scan nginx:1.29` works without a pull first. A failure shows Grype's own `ERROR` line.
- **One row per package and id:** Grype lists a match once per way it matched (by distro and by CPE, say). A CVE links to NVD, a GHSA to GitHub's advisories, anything else to Grype's https data source when it has one.
- **A scan is kept per image id** (2026-11-30): the dashboard saves Grype's report under `<app data>/Dockyard/scans/<id>.json` and shows it again on the image's Scan tab with when it was made. The id is the content's hash, so the report stays true for that image until the database learns more; *Scan again* replaces it, and a rebuilt image starts without one.
- **Linux engine only:** the Windows engine cannot run Grype's Linux image, and Grype does not read Windows packages anyway, so Scan is off there and the command uses the Linux engine as `dockyard cluster` does.
- **`--fail-on <severity>` exits 3**, so CI tells findings apart from a scan that failed (1) and wrong arguments (2). `--severity` only shortens the list; the counts stay complete.

## 2026-11-30: The shells that get kubectl's setup and dockctx are chosen, WSL distros among them

#222. The blocks went into a fixed set of profiles per system. Now one setting, `shells`, lists the shells by id (`pwsh`,
`powershell`, `bash`, `zsh`, `fish`, `wsl:<distro>`), and both blocks follow it; the two toggles still say whether each
block is wanted at all.

- **What is offered** is what is installed or has a profile; **until the user chooses**, the system's own shells and those
  with a profile, so an install that never chose keeps what it had. WSL distros come from the registry (`Lxss`), without
  Dockyard's own and Docker Desktop's, so listing them starts nothing, and they are never chosen by default.
- **A WSL distro** is reached through `\\wsl$\<distro>` after asking it, with `wsl.exe -d <distro> -e sh`, for its home and
  its user's login shell; the block goes into that shell's profile, and comes out of all three (bash, zsh, fish) in case
  the login shell changed. It gets only kubectl's block: `dockctx` runs the dockyard command, which is Windows'.
- **Taking a shell off the list** takes both blocks out of it at once. Otherwise every pass writes into the chosen shells
  and takes them out of the other shells on this computer, but never starts a WSL distro that is not chosen; the pass at
  logon leaves WSL alone altogether.

## 2026-11-30: An upgrade saves what runs in the cluster and puts it back, one minor version at a time

DOK-71, #224; supersedes the data loss in the 2026-11-26 upgrade entry. The cluster is still made again, since kind has no upgrade in place, but first its own state is saved to `<app data>/Dockyard/upgrades/<cluster>`, all of it through `docker exec` on the nodes (`ClusterShell`), so nothing on this computer needs kubectl or a route to the cluster:

- **What is saved:** every object of every kind that can be listed and created, outside `kube-system`, `kube-public`, `kube-node-lease` and kind's `local-path-storage`, without what the API server sets (uid, resourceVersion, status, managedFields, a Service's clusterIP, a PV's claimRef uid, a Job's generated selector). Left out: what a controller owns (it makes it again), events, leases, endpoint slices, nodes, kind's and Kubernetes' own RBAC and priority classes, finished Jobs (listed: they would run again), and what Dockyard's add-ons bring, their Helm releases and the objects they make outside Helm, since the definition brings those back. A claim is kept even when a StatefulSet owns it: its volume holds the data.
- **Helm releases** are read from Helm's own Secrets (chart, version, values and the rendered manifest) and go back as those Secrets plus their manifest, not by installing the chart again: Helm keeps no repository, a chart could be gone or offline, and values a template drew at random (a generated password) would change and no longer match the data on the volume. `helm list` and `helm upgrade` then work as before. Objects Helm owns are left out of the plain objects, apart from those its manifest does not name (2027-01-01).
- **Node-local volumes** (kind's `standard` class and other hostPath or local PVs) are folders inside node containers and go with them. The containers on their nodes are stopped first (kubelet, then crictl), so a database's files are copied as it left them, and each folder is copied out with tar, owners and modes included. Files on the shared host folder and on dockyard-nfs live on the engine, outside the nodes, and are not copied: the PV objects pointing at them are made again and find them as they were.
- **Putting back** goes in steps: volume files first, before any claim exists; then CRDs, waiting until they are established; namespaces, PVs and other cluster-wide objects; claims, bound to their old PVs by name; Helm releases; the other objects; and admission webhooks and policies last, so they judge nothing before their own pods run. Objects are made with `kubectl create`, so what the new cluster already has, from kind or the add-ons, stays as it is. The exception is what was applied server side: a Helm release's manifest (Helm 4 applies server side as `helm`) and objects a GitOps controller applied go back with `kubectl apply --server-side` under that same field manager, because under `kubectl-create` the next `helm upgrade` or sync fails on conflicting fields (seen with Helm 4.3). What fails is tried again every 15 seconds while that helps, and what still does not apply is listed.
- **The saved state stays until everything went back.** An upgrade that failed half way, or put back only part, goes on from it when it is run again (`dockyard cluster upgrade`, Upgrade… or making a lost cluster again), rather than saving the new, empty cluster over it. Putting back again is safe because it only creates.
- **One minor version at a time,** as Kubernetes supports: Upgrade… and `dockyard cluster upgrade` offer a newer patch of the same minor or the newest patch of the next minor, and refuse a version further ahead with a message to upgrade step by step. Making the cluster again could jump further, but then workloads would meet several API removals at once. If kind brings no image of the next minor, Dockyard says so rather than skipping it.

## 2026-11-30: An idle engine gives its memory back, and can stop until the next docker command

#213 (DOK-42). WSL's VM (vmmemWSL) and the Mac's VM keep whatever Linux once used for its page cache. Dockyard never
changes the user's `.wslconfig`, so `autoMemoryReclaim` is not an option; the engine does it itself.

- **The agent decides when the engine is idle,** because it is the one place that sees both the containers and every
  docker connection from Windows and the Mac. Idle is: no running or paused container without the `dockyard.service`
  label, and no docker command connected. Dockyard's own service containers run all the time; a kind cluster's nodes are
  ordinary containers, so a running cluster is use. A docker connection counts while it is open, since a pull or a build
  has no container, unless its User-Agent starts with `Dockyard`: the tray lists containers every 5 seconds and the
  dashboard keeps an events stream open, and counting them would mean never idle. `DockerClient` and the Mac's ping now
  send that User-Agent.
- **Freeing is `sync`, `drop_caches=3`, then `compact_memory`,** once per idle stretch, after **Free memory when idle**
  (default 5 minutes; off, 5, 15, 30 or 60). WSL's kernel reports free pages to Windows itself; compacting leaves whole
  pages to report. On the Mac, Virtualization.framework has only the traditional balloon, no free page reporting, so the
  existing balloon policy is what gives memory back; it already follows MemAvailable, and freeing the cache lets it
  inflate without the guest reclaiming under pressure. Not on a Linux host: there is no VM to shrink, and the caches are
  the machine's.
- **The host decides when to stop,** because only the host can be there while the engine is not. **Stop the engine when
  idle** is off by default (30 minutes to 4 hours). dockyard-host on Windows asks the agent every 30 seconds through the
  agent API (`idle`, which also carries the free-memory setting), and the Mac's dockyard-host gets the idle time with the
  memory report every 5 seconds and sends the setting back on the control channel. Both read the two settings from
  Dockyard's `settings.json` each time, so a change applies without a restart and without setup running.
- **Started again by the next docker command.** On Windows the engine's named pipes stay while it is stopped for being
  idle; on the Mac the helper keeps `docker.sock` and only the VM (and its gvproxy) goes. A connection then has its first
  request read: a docker command starts the engine and the request goes on to it once the agent answers; Dockyard's own
  apps get a `503` that says the engine stopped after being idle, so the tray and an open dashboard do not keep it
  running. Stop in the tray or the dashboard is still a real stop, which also takes the pipes or the helper away, and
  Start after an idle stop goes through the same path (`start` on the Mac's control socket).
- **On Windows the stop is the engine's and the distro's,** as Stop in the tray: WSL then ends its VM after its own
  `vmIdleTimeout` when no other distro runs. `wsl --shutdown` was rejected, since it would stop the user's distros too.
- **Rejected:** counting bytes through the proxy as use (an idle events stream is silent, but
  the tray's polling is not); a timer in the tray or the dashboard (neither has to run, 2026-11-25).

## 2026-11-30: The tray is its own download on every OS

Superseded in part by 2026-12-15, "An engine release reaches every install by itself; the apps carry no engine". The separate tray still holds.

#144, owner 2026-11-27 ("a seperate tray would make it easier to understand because each os has the same approach"). On
macOS the tray was `Dockyard.app`'s executable and came with the dashboard's release (a CLI-only install got a tray-only
bundle), and on Linux both the `dockyard` and the `dockyard-dashboard` package carried a copy, the autostart picking the
dashboard's. So the tray was locked to the version of the app it came in, Linux needed a rule for which copy runs, and
removing the app whose tray ran left that tray running from deleted files. Supersedes the macOS and Linux parts of
"Releases" in the 2026-11-26 entry on components.

- **One copy per machine, from the tray's own release (`tray/v…`):** `Dockyard.Tray.zip` on Windows as before,
  `Dockyard-Tray-<version>-macos.zip` (`Dockyard Tray.app`, bundle id `com.byhofman.dockyard.tray`, executable
  `dockyard-tray` with its Avalonia and Skia dylibs) on macOS, and the `dockyard-tray` deb and rpm (`/usr/lib/dockyard-tray`,
  or `~/.local/lib/dockyard-tray` from `dockyard-tray-<version>-linux-x64.tar.gz` without apt or dnf) on Linux. Neither
  the CLI's nor the dashboard's package carries a tray any more, so no rule picks one, and a tray fix ships as a tray
  release alone. A CLI release still builds the tray (and the dashboard), for the install tests, as on Windows.
- **Adding and removing the tray works the same on all three OSes:** add downloads and places the tray's own artifact,
  sets its start at login (Run key, login item, autostart entry) and starts it; remove stops it, takes the start at login
  away and deletes it. Its installed version is its own file's, and its update comes from its own entry in
  `components.json`.
- **`Dockyard.app` is now the dashboard's alone:** its executable is `Dockyard Dashboard`, next to `dockyard-host` and the
  VM files. Removing the dashboard removes the whole bundle, after putting the engine's parts in `~/.dockyard` as for a
  CLI-only install, and restarts a running engine on that helper; adding it does the reverse. Nothing re-signs a bundle
  on the user's Mac any more (`SealBundle` is gone), which suits a Developer-ID-signed bundle (#244).
- **An install from before is not migrated, but nothing keeps running from deleted files:** setup stops a tray still
  running from an app's own folder (Linux: `/usr/lib/dockyard`, `/usr/lib/dockyard-dashboard` and their `~/.local/lib`
  twins; macOS: `Dockyard.app/Contents/MacOS/Dockyard`) before the new packages replace it, a tarball's folder loses
  the files its new tarball no longer has, and a `Dockyard.app` that still holds a tray is replaced whole. The tray of
  such an install shows as not installed until setup runs again or it is added.

## 2026-11-30: Windows resolves container domains in dockyard-host, from the agent's names, without the tray

#216 (DOK-58). Windows' NRPT rule already sent `.dockyard.internal` to dockyard-host on 127.77.0.1:53, but dockyard-host
only passed each query over TCP to 127.0.0.1:2353 in WSL, where `dockyard-dns` (or the agent, when its image could not
be had) answered. So every lookup from Windows needed WSL's loopback sharing, a DNS server in the engine's Linux and a
port of its own there, and a name went unanswered whenever any of them was not up.

- **dockyard-host answers itself,** on UDP and TCP 53 at 127.77.0.1, authoritatively: an address, no address of that
  kind (an empty answer, so a client asking AAAA and A keeps the A), or no such name. A name outside Dockyard's zones is
  refused, never forwarded, so the server can never be used to resolve anything else.
- **The names come from the agent's API** (`host-names`), through this user's agent pipe and the token, as the
  dashboard's calls go: the zones the agent answers for and every name with the address that works from the host,
  computed by the same code that writes `dockyard-dns`'s zone file, so the two cannot drift. A known name is answered
  from a copy at most 5 s old; an unknown one fetches again first (at most every 250 ms), so a container that just
  started resolves on the first try. Without the agent a lookup gets SERVFAIL at once instead of a timeout.
- **Negative answers carry the zone's SOA with a 5 s minimum.** Without one Windows keeps "no such name" as long as it
  likes, and a name asked before its container was up would stay dead.
- **The agent in WSL has no host view any more:** `dockyard-dns` and the fallback no longer listen on 2353 there. The
  Mac (relay to port 53 in the VM) and a Linux host (systemd-resolved to 2353) keep theirs.
- **Ports 80 and 443 were already dockyard-host's,** not the tray's (the 2026-11-06 table predates dockyard-host), but
  only after a `domains on` from the tray or the dashboard: an install with neither (`dockyard setup --without tray`,
  no dashboard) never got names or the relay. Domains are now on in dockyard-host unless setup said off (`domains.off`
  next to its log, written when the Linux engine is removed), so NRPT, DNS and 80/443 work from the first logon without
  either. The relay passes bytes as they are, so HTTPS still ends in the agent's proxy with its wildcard certificate,
  and the CA's key stays where it was; nothing on Windows needed it.
- **More than one zone:** the reply lists zones and the lookup is per zone, and setup's NRPT rules are one per zone,
  with the comment `Dockyard`, so declared domains (#214) only add a zone. A zone goes into the PowerShell command only
  as a plain lowercase DNS name.
- **Rejected:** a DNS server in the Windows service of its own copy of the container list (it would have to follow the
  engine's events and clusters' external-dns records, which the agent already does), and pointing NRPT at the engine's
  address (with NAT networking it changes at every WSL start, and with mirrored networking there is none).

## 2026-11-29: The Mac's VM gets its network from gvproxy, not Apple's NAT

#204. While a VM uses `VZNATNetworkDeviceAttachment`, macOS runs its DNS proxy in mDNSResponder on `*:53` for the vmnet
network, and Cloudflare WARP (and other local DNS proxies) refuses to connect: "Another process is bound to port 53".
Seen on a real Mac: stopping the engine freed port 53, and with gvproxy WARP connected while containers resolved, pulled
and reached the internet.

- **gvproxy** (containers/gvisor-tap-vsock, the user-space stack Podman and Lima use) runs as a child of dockyard-host for
  each boot, attached through `VZFileHandleNetworkDeviceAttachment` on a unixgram socket. Guest connections become this
  user's own sockets, so they follow the Mac's routes and VPNs, and its DNS goes through Go's resolver, which on macOS is
  the system's: scoped `/etc/resolver` entries and DNS proxies apply. Bridged networking needs an entitlement Apple
  grants on request, and vmnet's host mode needs root.
- **Pinned like every other download** and put in `~/.dockyard/bin` by setup, not in the bundle, so both ways
  dockyard-host is installed find it. Without it dockyard-host falls back to Apple's NAT and says so, rather than
  booting a VM without a network. When gvproxy exits the VM stops with a failure, so launchd starts both again.
- **gvproxy's configuration has no forwards and no DNS zones:** published ports already go over vsock, and names are the
  agent's. It maps 192.168.127.254 to the Mac's 127.0.0.1 and cannot be told not to, so the agent drops that address in
  the raw table: `host.docker.internal`, which refuses Docker's and Dockyard's ports, stays the one way to the Mac.
- **Container domains on the Mac move to 127.77.0.1**, as on Windows and a Linux host, because the Mac can no longer
  reach the VM's own address. A LaunchDaemon (`com.byhofman.dockyard.loopback`) adds the alias to `lo0` at every boot,
  and dockyard-host relays its ports 80 and 443 over vsock to the proxy's relay entry points, trying again until the
  alias is there. This also ends the Local Network prompt, and the DNAT of the Mac's port 80 on `eth0` is gone.

## 2026-11-27: Components release on their own, found through `components.json`

Superseded in part by 2026-12-15, "An engine release reaches every install by itself; the apps carry no engine": no app carries the guest bundle.

From docs/design/components-and-releases.md (accepted 2026-11-25: "one binary is wrong"), deleted with the move to issues.

- **Four components**, each its own version and tag: the CLI (`cli/v…`), the tray (`tray/v…`), the dashboard (`dashboard/v…`) and the engine image (`engine/v…`); `v<version>` releases all four in the order engine, tray, dashboard, CLI. A release carries only its component's assets and its own `SHA256SUMS`. Dockyard's own service containers are pinned by digest in `Dockyard.Setup`, not released.
- **Each app carries its own payloads** (`-p:GuestBundle`, `-p:HostExe`) and installs into its own folder, so the CLI and the dashboard share no file and either can set up the engine alone.
- **`components.json` on the fixed `index` release** names each component's newest tag, read from github.com, never the API: `releases/latest` names one release only, and the API's 60 anonymous calls an hour are shared by an office. Every component release updates its own entry under one concurrency group. `requires` names the lowest CLI a component works with; its update is offered only once that is met. The one-liners read the `cli` entry and accept only `cli/*` tags.
- **Newest by semver, prereleases apart** (#132): a component's entry is its highest stable release by semver, so a fix released on an older line never replaces it, and the CLI's release is marked latest only when it is that one. A prerelease newer than it goes in the entry's `prerelease`, which only installs with **Include prereleases** on read; versions of Dockyard that know nothing of it, and the one-liners, never see one. Versions of Dockyard's own parts keep their prerelease (`SemVer`), other tools' versions only major.minor.patch, since a package's `-1~ubuntu` is no prerelease.
- **One workflow**, `release.yml`, run by a release tag or by hand, never on pull requests or `main`; its `plan` job builds and tests only what the tagged component needs.

## 2026-11-25: The installer hosts nothing; services are containers, OS integration is dockyard-host

From docs/design/dockyard-services.md, deleted with the move to issues. Owner: "the toolbox is just the installer, it should not host any port."

- **The dockyard command, tray and dashboard** install, configure and show state, including the one-time admin steps (DNS routing rules, trusting the CA); they never listen on a port, relay traffic or keep an engine alive.
- **dockyard-host**, an OS-native background service per OS (a per-user logon service on Windows, a LaunchAgent on macOS, a systemd user unit on Linux), does only what must run while the engine does: loopback relays, the engine's pipes and socket, keeping it running. No UI, a fixed list of OS operations, the least rights it needs.
- **Services are containers** in the Dockyard group, pinned by digest: `dockyard-dns` (CoreDNS with etcd for external-dns), `dockyard-proxy` (Traefik, a router per container name and a passthrough per cluster on 443), kind's cloud provider, NFS. When their images cannot be had, the agent serves names itself.
- **`.internal`, not `.test`**; the root CA allows one level below it, and each cluster gets an intermediate constrained to `<cluster>.dockyard.internal` for cert-manager's `dockyard` ClusterIssuer.
- Known gap, by choice for now: any container can write to `dockyard-etcd` and so publish a name under `dockyard.internal`; a name a container already has always wins.

## 2026-11-27: Component tags carry a v; releases publish through pipeline-templates

Owner 2026-11-27 ("the convention is version with a v* prefix"; the CLI keeps the latest badge). The release skill now writes the notes into the annotated tag and never creates the Release itself; vaultbar v0.6.0 failed when it did.

- **Tags:** `cli/v<version>`, `tray/v<version>`, `dashboard/v<version>`, `engine/v<version>`, and `v<version>` for all four. Releases before 0.10 keep their old `cli/0.9.0` tags; `components.json` names each entry's tag, so the updater and the one-liners follow either, but `DOCKYARD_VERSION` now only reaches `v` tags, and an install from before 0.10 that fetches its installed release's assets (`ReleaseTag` without an index tag) finds them again only once that component is on 0.10. No compatibility shim: v0.
- **A single component** publishes through `upsert-release` (now the repository's own copy in `.github/actions`): a draft until its assets are on it, the tag's message as notes, then public. A `v` tag still goes through `scripts/release-component.sh`, which needs per-component asset lists and the index update in between.
- **Latest:** GitHub has one latest release per repository. The CLI's keeps it (`latest: 'false'` for the others), since the gitops download probe follows `releases/latest`; a version with a `-` suffix is a prerelease and never latest.
- **Reruns:** a component release that is already published keeps its notes and flags and only gets its assets replaced, checked and indexed; it used to be skipped, which would have left a Release made first by hand without assets.

## 2026-11-27: Install tests run on demand, as a C# project

DOK-83, owner 2026-11-27 ("40 minutes is way to long for a release!"; "change it to a c# test project … and just exlcude/include a testing category"). The release waited for three end-to-end scripts (about 1,300 lines of PowerShell and shell) and the VM test, none of which tell a release whether it builds. Now a release builds, unit-tests and publishes, and nothing more.

- **Where they live:** `tests/Dockyard.InstallTests` drives the real binaries through `Process`, through `[InstallFact(InstallOs.Windows)]` (or `InstallTheory`), one attribute that adds `Category=Install`, skips unless `DOCKYARD_INSTALL_TESTS=1` and skips on a system the test did not declare (`GateTests` checks that decision). Every build job runs `dotnet test --solution Dockyard.slnx --filter-not-trait "Category=Install"` (the Microsoft.Testing.Platform filter, which `--solution` takes), and each test also skips unless `DOCKYARD_INSTALL_TESTS=1` and the OS is right, so a plain `dotnet test` installs nothing, also on a machine where the filter is forgotten; a fixture that would install does nothing either.
- **How they run:** `install-tests.yml` is started by hand with a box per OS (and one for the VM test) and an optional CLI release to test; without one it builds the ref by calling `release.yml` (now also `workflow_call`), so the builds are the release's own. Locally they need `DOCKYARD` (the command) and `DOCKYARD_ASSETS` (the other assets, passed as `--assets`), or `DOCKYARD_VERSION` for a release.
- **What was ported, grouped per OS:** install and a rerun that keeps the choices, adding and removing components and the dashboard, the engine keeping a volume, `host.docker.internal`, container domains and trusted HTTPS, kind create and delete, and uninstall leaving only the data. Dropped as slow or low-value: repeated full reruns (one is enough), the two Windows proxy scenarios and the Linux proxy one, the memory print, approval from another administrator, the Windows credential-store and engine-settings-file checks, the in-container Linux runs on Fedora, Arch and Debian, and the one-liner runs of the same scripts in `verify-oneliners.yml`.
- **Kept as scripts:** `tests/oneliners` (they test the install scripts themselves), `image/test-vm.sh` (it runs inside a QEMU VM), and `tests/e2e/import-linux.sh` and `firewall-linux.sh`, which build engines and firewalls of their own and run as steps after the Linux job.
- **Caveats:** a CI runner is a throwaway machine, so the Windows firewall is switched off for the `host.docker.internal` test only when `GITHUB_ACTIONS` is set. Booting the macOS VM needs a Mac that can (`DOCKYARD_INSTALL_BOOT=1`), and the steps that change system files on a Mac need `DOCKYARD_INSTALL_ADMIN=1`.

## 2026-11-26: The CLI is the core; the Toolbox is gone, and the tray and the dashboard are components

Superseded in part by 2026-11-27, "Neither the CLI nor the dashboard is the core", and for the packages by 2026-11-30, "The tray is its own download on every OS". The Toolbox is still gone.

DOK-59, DOK-60 and DOK-41, owner 2026-11-26 (the CLI is the core; the tray is a tiny process of its own and CLI + tray is a whole install; the dashboard gets Tools and Settings; `dockyard setup` asks; logic lives in one library; no compatibility). The Toolbox (`src/Dockyard`) was installer, manager window and tray in one program, so an engine-only install still carried a window, every rule lived next to a view model, and the `dockyard` command handed its work to whatever Toolbox ran. What moved where:

- **Logic:** everything that installs, adds, removes and updates, the settings and the background duties are in `Dockyard.Setup` behind the facade `DockyardSetup`. The CLI, the tray and the dashboard only parse input, call it and show its progress, so a rule exists once. The Toolbox's own pieces went with it: its window and view models, `Core/Cli.cs` (the command handed to a running Toolbox over a pipe), `TrayLink` and the tray's pipe commands (`TrayCommand`), and `SetupOptions` (its `--silent`/`--dashboard` parser; `dockyard setup` has its own options).
- **Front ends:** `dockyard` is the required component and, installed, the elevated worker on Windows (`--machine-*`); `dockyard-tray` is an icon and a menu with no window; the dashboard is the only window, with Setup, Tools (the components, the package manager, Import) and Settings, and its top row is its title bar (DOK-72).
- **Releases:** components are `cli`, `tray`, `dashboard` and `engine`, and the CLI's release is the one marked latest. On Linux one package (`dockyard`) holds the command and the tray, and on macOS one bundle holds the tray (as its executable, with the Avalonia and Skia libraries, which the engine-only bundle has too), the dashboard and the command, linked from `/usr/local/bin/dockyard`; those come with the CLI's release, since the command is what installs and updates them there. On Windows each is its own file, so the tray has its own release (`Dockyard.Tray.zip`, the exe with the Skia libraries it loads, tracked in `tray.files` next to the dashboard's `dashboard.files` so that removing one app never takes a library the other still lists) and setup takes it from the tray's entry in `components.json`. The CLI's Windows build embeds `dockyard-host.exe` and the guest bundle. A component's `requires` names the CLI.
- **One-liners:** they read `components.json`, download only the command for their OS and its `SHA256SUMS`, check it and run `dockyard setup <args>`, or `dockyard setup` without arguments, which asks in the terminal. `DOCKYARD_VERSION` names a CLI version. They hold no install logic; Windows still downloads to the Downloads folder.
- **Removing the dashboard** removes only its own file: the dylibs on macOS and the `.so` files on Linux belong to the tray now, which links the same ones.
- **Tests:** what the Toolbox's test project checked of the library moved to `Dockyard.Setup.Tests` (and the display check to `Dockyard.Tray.Tests`); its window tests went with the window. The end-to-end scripts are `setup-*` and drive `dockyard setup --silent`, `dockyard uninstall` and `dockyard import`.

## 2026-11-26: A cluster's Kubernetes version is one of kind's pinned images, and an upgrade makes it again

DOK-61. kind has no upgrade in place, and `kubeadm upgrade` inside the nodes leaves their containerd and the rest of the image old and breaks across kind releases. So a cluster is made on one of the node images its kind was released with, pinned by digest in `KindImages` next to `KIND` in `image/versions.env` (a test fails when they part), and the version is kept in its definition. Upgrade… in the dashboard and `dockyard cluster upgrade` delete the cluster and make it again on a newer image from its definition, with its add-ons; the workloads and the node-local volumes go, files on shared and NFS storage stay, and the dialog says so. Since 2026-11-30 the workloads are kept (DOK-71).
## 2026-11-26: No compatibility with earlier Dockyard versions

Owner 2026-11-26: Dockyard is prerelease v0 with one user, so nothing copes with an install, file, name, setting or release from an earlier version; an earlier install is reinstalled. Gone: the old Toolbox and dashboard names (`Dockyard.exe`, `Dockyard Dashboard`, `Dockyard.Dashboard`) and the processes, files and Defender exclusions under them; `DockerTray` (its folder, settings and Run key); the `tcp://127.0.0.1:2375` context, client proxy and Testcontainers line; the Docker CE engine in the user's own distro and the `Distro` setting; `.dockyard.test` (Windows NRPT rule, macOS resolver); `dockyard.cmd` and the app folder on the PATH; the `dockyard-agent` unit; `~/.dockyard/bin` in `/etc/paths.d`; the registry mirror, insecure registry and address pool settings from before `daemon.json` could be edited; replacing a CA from before the IP and usage limits; agents from before the container domains switch; `--engine-only`; a dashboard without a manifest; and, for releases, the fall back to the Toolbox's release when `components.json` does not name a component, the dashboard's assets on the Toolbox's release for 0.8.x, and `v*` tags in the one-liners. Behaviour with other software (DNS servers in `daemon.json`, another Docker app's socket, a winget copy the user installed, Docker Desktop import) stays.

## 2026-11-26: The dashboard stays up on an error nothing caught, and writes it down

DOK-52 ("frequent crashes on Windows", the dashboard only). Every button ran through an `async void` with nothing around it, and the dashboard had no handler for unhandled errors, so one escaping exception ended the process and left no trace. Commands now catch what they throw; an error on the UI thread that nothing caught is written to `%LOCALAPPDATA%\Dockyard\logs\dashboard-errors.log` (`~/.local/share` on Linux, `~/Library/Application Support` on macOS) and shown as an error toast, and the dashboard keeps running. That is safe here because the dashboard only reads from and asks the engine: there is no half-written state that ending the process would protect. Errors on other threads cannot be stopped from ending it, but they are written down first. The pipe thread that receives "show" and "quit" caught only `IOException`; on Windows a pipe name another process still holds throws `UnauthorizedAccessException`, which ended the dashboard, so it now waits and tries again on any failure. Without a crash report from the owner's machine this fixes the classes of crash the code had, not one confirmed crash: the log is there for the next one.

## 2026-11-26: Helm charts are pulled once into a lasting cache and installed from the file

DOK-54. Each add-on ran `helm upgrade --install --repo` against a temporary repository cache, so every create or edit downloaded each repository's whole `index.yaml` again (several megabytes for some), one chart after another, and helm prints nothing until it is done. Charts are pinned by version, so a downloaded chart never changes: `helm pull` puts it in `<app data>/Dockyard/charts/<chart>-<version>.tgz`, pulled into a folder of its own and moved in whole so a CLI and a dashboard fetching at once never see half a file, and the install reads the file. A create downloads every missing chart at once while `kind create` makes the nodes; a failed download there is retried by the install, which then says why. Each install's line says which of how many it is.

## 2026-11-26: A cluster's logs read each node's TTY setting

DOK-51. kind starts its nodes with a TTY, so Docker sends their logs as one raw stream rather than multiplexed by stream. The cluster's Logs tab and its side-by-side button assumed multiplexed, so nothing parsed and the error was swallowed. Each node is inspected first, as a single container's logs and Compose already did, and a log reader that fails now says so in the pane instead of staying empty.

## 2026-11-24: On macOS the trust setting goes where a person can approve it

DOK-20, owner 2026-11-24 ("you can make it fit right?"). As the 2026-11-13 entry found, changing a trust setting waits for an approval dialog, even as root and without a screen. So `UntrustCa` now knows whether it runs silent. From the window and the wizard, the administrator's setting (`security remove-trusted-cert -d`) and the user's (`remove-trusted-cert`) go before the certificate, each only when `dump-trust-settings` lists the CA, so nothing asks where there is nothing to remove, and each within two minutes. If one stays because nobody approved, nothing else is removed and the error says it can be tried again. A silent uninstall or `--trust-https` replacement leaves the setting, as before, and its log says so: it names a certificate and key that are gone. The silent macOS end-to-end run covers that path; the asking path is covered by unit tests, since it needs a person.

## 2026-11-24: Setup hands its --assets folder to the installed app

Superseded by 2026-11-26, "The CLI is the core; the Toolbox is gone": the tray's pipe went with it. `--assets` is given to setup itself.

Since the one window, setup on an install of the same or a newer version hands over to the installed app's window. That app was not started with `--assets`, so **Add** downloaded the dashboard from the GitHub release, which a tag's end-to-end run does not have yet (it publishes after the tests), and the v0.8.0 build failed there. The Settings command on the tray's pipe now carries setup's folder (`settings <full path>`), and the tray uses it for installs and updates from then on. The pipe is for this user alone and the folder was given to setup explicitly, so nothing new is trusted.

## 2026-11-24: Shared storage for kind is a folder on the engine, chosen per cluster when it is made

Superseded in part: load balancers are a choice per cluster, for which dockyard-agent runs the provider while a running cluster wants one, and NFS is the second storage choice.

DOK-35, owner 2026-11-24 ("storage enablement should be per kind cluster"). The plan was an NFS server container with the NFS CSI driver; it needed NFS in the engine's kernel, unverified on the Mac VM.

- **A folder every node mounts instead:** a cluster made with **Shared storage** has `/var/lib/dockyard/shared` on the engine mounted at `/var/dockyard-shared` in every node (kind `extraMounts`). Nodes are containers on one engine, so that is one filesystem for all of them, on Windows, Linux and the Mac alike, with no NFS at all.
- **A second local-path provisioner offers it:** `dockyard-shared-provisioner` in `local-path-storage`, with kind's own provisioner and helper images (read from kind's deployment, so nothing is pulled and they follow kind's version) and `sharedFileSystemPath`, as the storage class `shared` (`ReadWriteMany`, `Immediate`). It is applied with the control plane's own kubectl, so it does not need kubectl on the host.
- **A claim's folder is `<namespace>/<name>/files`** (the provisioner wants a folder below namespace/name), so clusters made with shared storage see the same files for the same claim. **Retain**, so deleting a claim in one cluster does not delete files another cluster may use.
- **Only when a cluster is made:** kind cannot add a mount to a running node. The cluster's details say whether it has it; on Windows, **Open the shared folder** opens it through `\\wsl.localhost`.
- **Load balancers only:** the cloud provider runs with `--enable-default-ingress=false --gateway-channel=disabled`, so it installs no Gateway API definitions or ingress controller in the clusters (owner 2026-11-24). A label carries the image and these flags, so a controller set up otherwise is replaced. Each load balancer's IP on the kind network shows in Clusters next to its service, as kubectl shows it under EXTERNAL-IP.
- **Load balancers stay one switch for all clusters:** cloud-provider-kind has no setting to leave a cluster out (checked in its `--help` and its controller, which serves every cluster `kind` lists, without leader election), and two of them would fight over the same services.
- Checked on the owner's laptop: `SharedStorageEngineTests` makes a two-node cluster through Dockyard's create, and pods on both nodes write to one claim whose files are in the engine's folder.

## 2026-11-24: Search finds everything, and the dashboard keeps running when closed

Owner feedback (2026-11-24). Search filtered only the section on screen; it now also lists what matches in every section in a dropdown under the box (a few of each, grouped by kind in the sidebar's order), and opening one shows its section with that row picked, unfolding its Compose project. Each section offers its rows through `ISearchable.Find` and `Reveal`, with the same words its own filter matches.

Since clusters became rows in Containers (#103) they have no section of their own, so the Clusters list's `Find` is never
asked; Containers offers a kind cluster as a result of its own (#413), under Clusters before its containers, and opening
it picks the cluster's row. Opening a container in a folded cluster unfolds the cluster, as for a Compose project.

Closing the dashboard's window hides it; it stays connected, so opening it from the tray is instant. Quit in the tray's menu ends it too.

## 2026-11-24: Setup only installs or updates; the installed app's window manages, and the tray finds updates itself

Superseded in part by 2026-11-26, "The CLI is the core; the Toolbox is gone" (setup has no window), and 2026-11-30, "The tray's Update Dockyard item opens the updates rather than running them". The six-hour check and the retry after 30 minutes still hold.

Owner feedback (2026-11-24): three UIs felt like too many, the tray should notice and install updates itself, and show what it updates to. Setup and the tray were already one exe and one window, in two modes, but both showed the full manage view, so running the downloaded exe again gave a second window managing the same install.

- **Setup on an install as new as itself hands over:** it opens the installed app's window (through the tray's pipe, or by starting the tray) and exits. Only on an older install does it open, with just **Update to <version>**. A branch build is 0.0.0, which installs over any release, so it hands over only to an install of itself. `--setup` still opens it. If the installed window does not come up within 20 s, setup opens as before.
- **After installing or updating, setup closes and the installed window opens,** unless Windows has to restart. Two processes no longer manage one install.
- **The tray checks every six hours by itself,** not only when its window opens, without the busy state that would block its menu; after a failed check it tries again in 30 minutes. An update shows as a blue dot on the tray icon and an **Update Dockyard to <version>** item at the top of the menu, which opens the window and updates everything that has an update.
- **Buttons name the version:** **Update to 0.7.1**, and **What's new** links Dockyard's and the dashboard's release notes. The other components are pinned per release, so their version comes with Dockyard's.
- **Window titles differ:** "Dockyard Setup" and "Dockyard" (the dashboard, since 2026-11-30; the process and file stay "Dockyard Dashboard").

## 2026-11-23: kind's LoadBalancer services get an address through cloud-provider-kind in a container

Superseded in part: dockyard-agent runs the provider, not the dashboard, and each cluster has its own choice. The pinned container still holds.

DOK-34, owner 2026-11-23. kind has no load balancer of its own, so a `type: LoadBalancer` service stayed pending.

- **The official cloud-provider-kind, as one container per engine** (`dockyard-cloud-provider-kind`), pinned by digest (v0.12.0, 2026-10-02, past the 14 days of the pin rule), on the `kind` network with the engine's socket, `--restart unless-stopped`, labelled `dockyard.helper` so the container list leaves it out. The dashboard starts it while the engine has kind clusters and the **Load balancers** switch in Clusters is on (the default), and removes it when the last cluster goes or the switch goes off. A label carries the pinned image, so a Dockyard release with a newer pin replaces it. Clusters made with the kind CLI while the dashboard is closed get it the next time the dashboard is open.
- **`--enable-lb-port-mapping` on every platform:** each service gets an Envoy container whose ports are published on the host, so the address is `127.0.0.1:<port>` on Windows (through 2026-11-23's loopback rule on mirrored WSL, the tray's relay with NAT), on the Mac and on Linux alike, and the dashboard shows the same thing everywhere. On a Linux host the service's own IP on the kind network works too.
- **Published like any `docker run -p`:** cloud-provider-kind publishes on all addresses, as Docker Desktop users also get. On Windows the Hyper-V firewall keeps that to this computer; on the Mac and on Linux it is reachable from the network like any published port.
- **Where they show:** the Envoy containers carry `io.x-k8s.cloud-provider-kind.cluster` and `…loadbalancer.name` (`<cluster>/<namespace>/<service>`). They are kept out of the container list and listed under their cluster in Clusters, with each port as a link. Deleting a cluster from the dashboard removes its proxies, which the cloud provider leaves once the cluster is gone.
- **Checked on the owner's laptop** (Windows, mirrored WSL, kind v1.37): an nginx deployment exposed as LoadBalancer got `172.18.0.4` and answered from Windows on `127.0.0.1:<port>`; everything was removed afterwards.

## 2026-11-23: A running container's folder is listed through its shell, everything else is read once

The owner found browsing files slow. Listing a folder through the archive API returns its whole subtree: opening `/` in a container streamed its full filesystem (over 1 GB for an SQL Server image) on every click, and the same for every folder below.

- **A running Linux container:** one `docker exec` per folder runs a fixed script with `sh`, one `stat -c` over the folder's entries, a loop of shell tests for folders and `readlink` for links. The folder goes in as an argument (`sh -c <script> sh <folder>`), never into the script. About 0.45 s per folder on the owner's laptop (the docker CLI starting included), however large the tree below it.
- **Otherwise** (stopped containers, images without `sh` or `stat`, volumes through their holder, Windows containers): the archive of the whole tree is read once into memory, as images already were (2026-11-17), and every folder after that comes from there. A change made from the dashboard or **Refresh** reads it again. A failed shell listing switches the view to this for the rest of its life, until Refresh.
- **The browser's look:** breadcrumbs with an up button, refresh, upload and download as icon buttons; a filter for the folder; column headers; folder and file icons; relative dates with the exact time as a tooltip; links show their target under their name; the open file gets its own header with size, Save, download and close, below a splitter. Disabled icon buttons are dimmed instead of a grey box.

## 2026-11-23: Every list picks many rows, and every question is one modal dialog

Owner feedback round (2026-11-23): no multi-select or bulk actions; deleting from a row opened the detail to confirm; the always-visible name fields for creating were unexpected; switching engines asked nothing and showed nothing.

- **Selection:** every list (containers, images, volumes, networks, clusters) picks rows the way Explorer and Finder do: click for one, Ctrl/Cmd+click to add one, Shift+click for a range, Ctrl+A for all, plus a checkbox per row and one in the header for all. One picked row shows its detail; more than one shows a selection bar with what can be done to all of them (containers: start, stop, restart, remove; elsewhere remove or delete). A picked compose project stands for its containers. Picks survive the reloads every engine event causes, by key.
- **One dialog for every question and every create:** over the whole window, Enter confirms and Escape cancels. Confirming runs the action inside the dialog with its progress; a failure stays there to read or retry; **Hide** lets a long one go on with its result as a toast. Bulk actions go on past failures and name them together. The row's own delete button, Delete on the list and the detail's button all ask the same dialog, so nothing opens the detail to confirm. Pull, create network and create cluster are dialogs too; the inline fields are gone.
- **Images on the Windows engine:** removing worked through the API all along (checked on the owner's laptop), but a Windows image of several GB takes a long time to remove, and the old confirm bar only showed a muted line. The dialog now says so up front, shows progress, and offers **Force** for an image that is tagged elsewhere or used by stopped containers.
- **Switching engines** asks first and says whether the other engine stops (the tray's own setting, read from its file). Then it shows progress until the dashboard is connected to the new engine. The tray reports a failure back on the dashboard's pipe (`switch-failed <engine> <reason>`), and after 5 minutes the dialog gives up and points at Engines and settings.
- **kind clusters** can be created with 0 to 3 worker nodes, through a kind config.
- **Rows have readable names** for UI Automation and screen readers (they read as the record's `ToString` before).
## 2026-11-23: The tray and wizard are published ReadyToRun

Superseded: the wizard went on 2026-11-26, and the tray is published with native AOT.

The owner found the wizard and the tray window slow to open. Measured on the owner's Windows laptop, from process start to window: the dashboard (native AOT) 0.3 s, the wizard 2.2 to 4.7 s. Trimming takes the precompiled code out of the runtime's own assemblies, so the single-file app JIT-compiled CoreLib and Avalonia on every launch.

- **`PublishReadyToRun`:** 0.75 to 1.1 s to the window (1.8 s the first time, while Defender scans the new file). The Windows exe grows from 42 to 69 MB, next to the 125 MB engine image the wizard downloads anyway. Private memory with the window open is unchanged (46 → 43 MB).
- **Rejected, native AOT as for the dashboard:** Avalonia's Skia, HarfBuzz and ANGLE libraries then sit next to the exe, and the one-liners download the wizard as one file.
- **Rejected, `EnableCompressionInSingleFile`:** it brings the exe to 34 MB at the same speed, but decompressed assemblies cannot be mapped from the file: +21 MB private memory, past the tray's 60 MB budget.
## 2026-11-23: With mirrored WSL, Windows' loopback is let past Docker's loopback guard

The owner's kind cluster answered nothing on `https://127.0.0.1:<port>` from Windows (`kubectl get nodes` timed out), and neither did any other published port, while a plain listener in the distro did. With mirrored networking, a connection to `127.0.0.1` from Windows reaches the engine's Linux on the interface `loopback0`, not on `lo`. Docker 28 and later drop traffic for ports published on `127.0.0.1` that does not come in on `lo` (a raw-table rule per port), which is every kind API server. Ports published on all addresses are DNATed to the container instead of going to docker-proxy, with `127.0.0.1` as the source, which the bridge drops.

- **dockyard-agent inserts two rules at its start, on mirrored WSL only:** `raw PREROUTING -i loopback0 -d 127.0.0.0/8 -j ACCEPT` and `nat PREROUTING -i loopback0 -d 127.0.0.0/8 -j RETURN`. Such a connection then reaches docker-proxy on `127.0.0.1:<port>`, as one from inside the distro does. Docker appends its per-port raw rules, so the inserted rule stays ahead of them, also for containers started later.
- **Only `loopback0`:** that interface carries Windows' own loopback and nothing from the LAN, so Docker's guard keeps working on the real interfaces.
- **NAT networking is unchanged:** there the tray relays ports itself (DOK-8).
- **Checked on the owner's laptop** (WSL 2.7.14, Docker 29.9.2) by adding the two rules by hand: `127.0.0.1` ports, all-address ports and the kind cluster all answered from Windows, and `kubectl get nodes` listed the node.

## 2026-11-21: No dotted or dashed dividers

The owner's rule for every byhofman app (2026-11-20): "Dotted divider remove that applies to all apps!" Rows and sections are separated by spacing and grouping; where a line is needed it is a solid hairline in the surface tone. A sweep of the dashboard, the wizard, the tray window and the install scripts found no dotted or dashed line of any kind, so nothing changed on screen.

## 2026-11-19: The logo's colours carry the accent and the selection, and the wizard follows the system theme

DOK-27, the November restyle round (owner: "polish, the same as Vaultbar got"). This supersedes 2026-11-15's "the logo's blue as the accent, nothing more". The accent stays the deep end of the logo container's gradient (`#1B74C9`). The logo now also shows in four more places. The light stop (`#5DB7FF`) is the dark theme's links and brand icons. The crane's colour, `#8CCAF7` on the dark icon and `#1B5E9E` on the light one, is the selected sidebar item's text and icon. A running compose project's icon is the brand blue. The tray's running icon is `#2E86DA`, a blue on the container's gradient, in place of Docker's `#2496ED`. Selection is a brand-tinted wash with weight, never an outline. The wizard's active engine card loses its accent border for the same wash.

The wizard and the tray window were dark-only (`RequestedThemeVariant="Dark"`). They now follow the system theme like the dashboard, with the same tokens, so the two apps look like one product in either theme. All colours are tokens in the two `App.axaml` files. `BrandingTests` checks four things: the logo ties, AA for every text and surface pair in both themes, 3:1 for icons, and that no view has a colour literal. `TrayIconTests` checks that the tray colours stand out at 3:1 on a light and a dark menu bar. The wizard and the tray window went on 2026-11-26.

## 2026-11-17: An image's files come from a container of it that never runs, read once into a tree

DOK-36 (numbered DOK-30 at first). Opening Files on an image creates a container of it that is never started: its entrypoint names a path that does not exist, its root is read-only (not on the Windows engine, which refuses that), it has no network, and it carries `dockyard.helper` so the lists hide it. Closing the files, picking another image or quitting removes it. The archive API reads it like any container's.

- **Read once:** an image never changes, so the first listing reads the archive of `/` once, keeps only the tar headers as a tree (`FileTree`), and every folder after that comes from memory, with each folder's size the sum of what is under it. Reading a file or saving it to the computer asks the archive API for that one path.
- **Cost:** the first listing streams the image's whole uncompressed filesystem through the engine's socket, with a progress line. Measured on an M1 with OrbStack: `postgres:17-alpine` (416 MB, 3,896 paths) in 2.2 s. Memory is one small record per path. Creating the container is metadata and an empty writable layer, gone with it.
- **Rejected:** reading layers through `images/{name}/get` (the whole compressed image, plus applying whiteouts across layers ourselves: the same bytes and more code), and per-folder reads as for containers (opening `/` alone already reads everything, and again on every return to it).

## 2026-11-17: A volume opens read-only, and its folder is opened only where this computer can really reach it

DOK-31, DOK-32. The volume's holder (an empty image, never started, `dockyard.helper`) now mounts it `:ro` with no network, so looking can never change it. DOK-17's editing stays: **Allow changes** opens it again with a writable mount. Import also reads Docker Desktop's volumes through read-only holders now. The empty image the holders use gets a tag of its own each time (`dockyard-empty:<random>`), so removing it after one holder can never take it from under another being made at the same moment (it did, between two test runs on CI). A reload of the list (any container starting or stopping rebuilds its rows) no longer closes open files, for volumes or images; only picking another one does.

Where a volume's data is, per platform, and what the button does:

- **Windows, Dockyard's Linux engine (WSL):** in the `dockyard` distro's own disk at `/var/lib/docker/volumes/<name>/_data`. Windows reaches it as `\\wsl.localhost\dockyard\var\lib\docker\volumes\<name>\_data`; the distro's default user is root (`image/wsl/etc/wsl.conf`), so Explorer can read and write it. **Open in Explorer** opens that. Checked for real in the Windows end-to-end run: the path the button names exists and holds what the engine wrote.
- **Windows, the Windows engine:** `C:\ProgramData\docker\volumes\<name>\_data` on the host's own disk, open to Administrators and SYSTEM only. Explorer would offer "Continue", which adds the user to the folder's access rules for good, so Dockyard first checks the folder can be read as the user and otherwise says it is the engine's own folder and offers Export a copy. Not run on a real machine.
- **Linux, the local engine:** the folder is on the host, normally under `/var/lib/docker`, which belongs to root and cannot be listed by others, also not by members of the `docker` group. **Open folder** is offered, checks readability first and otherwise says the folder belongs to root and offers Export a copy. With rootless Docker the folder is under the user's home (`~/.local/share/docker/volumes`) and opens. Opening a file manager as root (pkexec, `admin://`) was rejected: a root file manager on Docker's data is a larger risk than a copy, and only some desktops have it.
- **macOS:** the data is on the ext4 disk of Dockyard's Linux VM. Nothing of the VM is shared to the Mac (2026-11-06: no privileged file server), so there is no host path, and the panel says so in plain words. **Export a copy…** is the way to Finder.
- **Another machine** (a TCP endpoint, a context that is not Dockyard's WSL engine) or **a driver other than `local`:** no folder; Export a copy.

**Export a copy** asks for a folder, makes a new one in it named after the volume (`name (2)` when taken), writes the volume's files there from a read-only holder and opens it in Finder, Explorer or the file manager. Only plain files and folders are written, never over an existing file, and only inside the new folder; links, devices and any path with `..` are left out and counted.

**No traversal:** the path handed to the OS is only built from a mountpoint of exactly the engine's shape, `<absolute root>/volumes/<name>/_data`, with a name that passes Docker's own rule (`[a-zA-Z0-9][a-zA-Z0-9_.-]*`) and no `.`, `..`, empty or `:` segment anywhere. Anything else gives no button. The folder is opened as a folder (Windows shell, `open`, `xdg-open` with the path as one argument), never through a command line.

## 2026-11-17: A terminal into an image is a throwaway container, and a watcher removes it when the window closes

DOK-33. **Terminal** on an image first looks for `/bin/bash`, then `/bin/sh`, through `HEAD` on the archive API of a never-started container of the image, so an image without a shell gets a message in the dashboard and no window. Windows images use `cmd.exe`, which every Windows base image has. Then it creates a container with that shell as entrypoint, a TTY, stdin, `AutoRemove` and a `dockyard.image-terminal` label (shown in the container list, not hidden: it is the user's), and opens the same terminal app as a container's Terminal button, attached with `docker start -ai`.

`AutoRemove` covers typing `exit`. It does not cover closing the window: the engine keeps a TTY container running when its client goes away, and sends no event for it (checked on Docker 29.8: `create, attach, start`, nothing after the client is killed). So the terminal runs a small wrapper with a watcher that outlives the window:

- **macOS and Linux:** `sh -c` starts a subshell that ignores SIGHUP and polls the terminal's process with `kill -0`, then execs `docker start -ai`. Closing the window hangs up docker; the watcher removes the container with `docker rm -f`.
- **Windows:** PowerShell starts a hidden PowerShell of its own (its own console, so closing the window does not take it), which waits for the process that started it and then removes the container. The scripts go as `-EncodedCommand`, because Windows Terminal splits its own arguments at `;`.

Tested by killing the terminal's process while the shell runs and waiting for the container to be gone: on macOS against a real engine locally, on CI's Docker on Linux, and on Dockyard's WSL engine in the Windows end-to-end run (there the PowerShell window is killed). Rejected: a dashboard-side sweep (it cannot tell an open terminal from an abandoned one) and a read-only root for this container (it is the user's shell, thrown away afterwards; the read-only rule is for the helpers).

## 2026-11-17: The dashboard's prototype is its real views drawn headless over fictive data

The dashboard is Avalonia and has no `yarn design` mode (2026-11-06). New screens are prototyped in `tools/Dockyard.Screens`: the real views and view models over fake file sources and fictive images and volumes, drawn by Avalonia's headless platform with Skia. `dotnet run --project tools/Dockyard.Screens -- <folder>` saves every screen as PNGs to look at, in light and dark, at the window's default and its minimum size. Changed 2026-12-02 (owner, #431): they were tests (`PrototypeScreens`, saved with `DOCKYARD_SCREENSHOTS`) and drew 136 whole windows in every run; screens are not tests, so they left the test project for this tool, which shares its fictive data with the tests (`tests/Dockyard.Dashboard.Tests/Fixtures/Fictive.cs`). The dashboard tests still render with Skia instead of headless drawing.

## 2026-11-15: Downloads are watched from the cluster, and the app stays silent

DOK-29. The download page and the release downloads are probed by Alloy's blackbox exporter in gitops, with a `DockyardDownloadDown` alert in Grafana (gitops decision 41, gitops#185): the website's Dockyard page, the `releases/latest` redirect the one-liners resolve, the three assets with fixed names by HEAD, `SHA256SUMS` listing all twelve assets of `scripts/check-release-assets.sh`, and the three installers. Dockyard itself sends nothing; no telemetry was added. DOK-29 stays open until that PR is merged and the probes report, which waits on the owner (merging gitops deploys).

## 2026-11-15: The brand hint is the logo's blue as the accent, nothing more (superseded 2026-11-19)

DOK-25, "Dockyard's logo colour as a small hint in the interface". The logo already sits in the wizard's and the dashboard's header, so the hint is colour: the accent (primary buttons, the selected sidebar item, focus rings, links, Avalonia's system accent) moves from a generic `#1D63ED` to `#1B74C9`, the deep end of the gradient on the logo's container. Dark links take the light end, `#5DB7FF`; the selection fill is a dark tint of the same hue. Status colours, surfaces and text stay as they were, so the interface still reads as a quiet tool, not a branded one. White on `#1B74C9` is 4.8:1. A test ties both apps' accent to `branding/app-icon/icon.svg`, so a new logo colour cannot leave the interface behind. The design pass (DOK-27) is separate and not part of this.
## 2026-11-15: The dashboard writes the host's kubeconfig itself, and kind only its own file

DOK-28. Creating a cluster in the dashboard puts its context, cluster and user (all `kind-<name>`) into the host's kubeconfig and makes the context current; deleting it takes exactly those out. `kind create` already merged into `~/.kube/config`, but with a plain overwrite: a crash or a full disk mid-write leaves a truncated file, and nothing is kept of what was there.

- **kind gets `--kubeconfig` pointing at a throwaway file** on create and delete, so it never writes the user's file. `HostKubeconfig` merges the entries kind wrote there, and on delete removes `kind-<name>` from every file in the list, as `kind delete` does. Use context does the same merge from `kind get kubeconfig`, so it also puts a cluster back whose entries went missing.
- **Which file:** kubectl's and kind's rule. `$KUBECONFIG` is a list; new entries go into the first file that exists, or the last when none does. Without it, `~/.kube/config`. A file that is a link stays a link and the file it points at changes.
- **Never corrupt it.** The file is changed under `<file>.lock`, the lock client-go and kind take, waiting up to 5 seconds and then saying so; it is never broken. The new text is parsed back before it goes anywhere, written to a temporary file in the same folder with the old file's mode (0600 for a new one), flushed to disk and renamed over the old one. On Windows `ReplaceFile` does the swap, which carries the old file's ACL over. A file that is not valid YAML, holds several documents, or has `clusters`, `users` or `contexts` that are not lists is left byte for byte, with an error naming the file.
- **Backup:** before Dockyard's first change to a file, a copy goes to `<file>.dockyard-backup` with the same mode or ACL. It is never overwritten, so it stays the file as it was before Dockyard.
- **current-context:** the new cluster's context becomes current, as `kind create` did. The context that was current before is kept in that context's `extensions` (`name: dockyard`, `previous-context`), the place minikube keeps its own data and which kubectl keeps. Deleting the cluster while its context is current goes back to that one if it still exists in any file of the list, and otherwise leaves none current, as kind does, rather than pointing at a context that is gone. A state file elsewhere was rejected: it would drift from the kubeconfig the moment anything else edited it.
- **Comments in the file are lost**, as with every `kubectl config` command and with kind. Everything else is kept: unknown fields, extensions, exec plugins, quoting (a namespace `"007"` stays a string).
- **YamlDotNet** reads and writes the file (its representation model only, which is trim and AOT safe; the dashboard publishes with `-warnaserror`). It adds about 1.1 MB to the 22.5 MB dashboard on macOS. A hand-written YAML reader was rejected: the file is the user's and the job is to never damage it.
- **Reachable from the host:** the server in the entries is `https://127.0.0.1:<port>`, the port kind published for the API server. On macOS the VM's port forwarder already carries ports published on `127.0.0.1` to the Mac's loopback, and on Windows the tray carries them to Windows' loopback (DOK-8). No address is rewritten.
- **Tests:** unit tests on all three CI systems on temporary files (merge, remove back to the identical file, previous context, KUBECONFIG lists, mode, Windows ACL, links, broken files, locks, backup). A real cluster made through the same code on CI's Docker on Linux and on Dockyard's WSL engine in the Windows end-to-end run, against a temporary kubeconfig, calls the API server from the host with the entry's client certificate verified against the entry's CA, then deletes it and checks the file is what it was. macOS runners cannot boot the VM, so there it is the unit tests only.

## 2026-11-13: DOK-20 stays open: macOS asks a person before any trust setting goes

Superseded by 2026-11-24, "On macOS the trust setting goes where a person can approve it".

Tried in the refactor pass: the user's setting with `security remove-trusted-cert`, the system's by exporting the admin trust settings as root, deleting our SHA-1 entry with PlistBuddy and importing them back. The macOS end-to-end run hung at uninstall and was cancelled after 12 minutes, as `remove-trusted-cert` did before: macOS waits for an authorization dialog for trust-setting changes, also as root and without a screen. So the change was taken back. What is left is removing it only where a person can answer the dialog (the tray window and the wizard window), which needs uninstall to know whether it runs silent; the entry left after a silent uninstall names a certificate and key that are already gone.

## 2026-11-13: Security audit (feedback round 1): every download pinned, the Linux engine behind this user's pipe

The owner asked for a full audit. What changed and why:

- **Every third-party binary is pinned with its SHA-256,** in `image/versions.env` and `image/versions.sha256`, which the image build reads too: Docker's static builds (they publish no checksums), Compose, Buildx, the credential helpers and kind. Before, all but kind followed upstream's newest release after 14 days without any check, and the image build piped `wget` into `tar`. A Dockyard release moves the versions; the pins are the newest stable releases at least 14 days old, for Defender's prevalence rule. Updates on a Linux host still come from Docker's signed repository; the pin only says when one is offered.
- **The Linux engine on Windows is no longer an open TCP port.** `tcp://127.0.0.1:2375` reached root on the engine, and through it the user's files on C:, for every user of the PC and for any web page by DNS rebinding. dockerd now listens on its unix socket only; dockyard-agent serves it to Windows, with mirrored networking on loopback and with NAT on WSL's address for its gateway alone, and only after the connection names a 256-bit token. The tray (since 2026-11-25 dockyard-host, with or without a tray) makes the token once in `%LOCALAPPDATA%\Dockyard\engine.token`, writes it to the distro (`/etc/dockyard/windows.token`, root only) before each engine start, and serves `\\.\pipe\dockyard_linux` and `dockyard_linux_agent` for the current user alone. The pipes are message mode, as dockerd's own: docker's half-close on a pipe is an empty message, which the relay passes on, so exec and attach keep their output. The agent API (2379) moved behind the same token. The engine on Windows now always needs the tray, which it did with NAT networking already. A program that took the pipe name first makes the engine not start, rather than being used.
- **WSL interop is off in the engine's distro.** Nothing there starts Windows programs, and with it on a privileged container could run any .exe as the user, DPAPI included.
- **host.docker.internal refuses Docker's and Dockyard's own ports on every platform** (2353, 2354, 2375 to 2383, and 15353 on the Mac), not only 2375 and 2378 on WSL.
- **Files next to the installer are no longer taken by themselves.** The installer usually sits in Downloads, where any web page can leave a `dockyard-linux-9.9.9-x86_64.tar.gz`, which was imported as the engine or installed as root. `--assets <folder>` asks for it; the end-to-end tests and `install.ps1 -Build` pass it. The tray's own update still installs the dashboard from the folder it downloaded and checked it into.
- **The HTTPS CA excludes every IP address and is for web servers only** (serverAuth EKU; `-p ssl` on macOS). A name constraint only limits the name forms it lists, so it could still vouch for any IP address, code or mail. A CA from before is replaced, which asks for trust once more.
- **macOS: `/etc/paths.d` names `/usr/local/dockyard/bin`,** root's, with one script per command that runs this user's copy for this user alone. It named `~/.dockyard/bin`, which every account's shells, root's too, then ran from a folder this user can change. The socket daemon's plist goes into the administrator script itself instead of through a file of the user's.
- **Windows: Defender ASR exclusions only for Program Files.** The installer excluded itself wherever it ran, also after uninstall; uninstall now takes that and the one-liner's path back.
- **Elevated steps take nothing from a place the user can change:** the engine zip and the dashboard download go to Program Files, the zip's entries must stay in `C:\Program Files\Docker`, the worker's log must be the very file the caller made, and paths in PowerShell and shell scripts are quoted whatever they hold.
- **Smaller limits:** the agent reads lines of at most 64 KiB; the Mac keeps at most 256 UDP senders per published port and lets quiet ones go after 3 minutes; the VM's port 80 and 443 answer the Mac alone; compose files from container labels are only used when they exist on this machine and are not network paths.
- **CI:** actions pinned to commits, read-only token except for publishing the release, `goreleaser/nfpm` pinned by digest, Dependabot to keep the pins current.

Not changed, on purpose: `alpine` and the .NET SDK image are official images by tag, so they get their security fixes; signing waits on the owner (NEEDS-OWNER).

## 2026-11-12: With WSL's NAT networking, Dockyard carries 127.0.0.1:2375 itself

Superseded by 2026-11-13, "Security audit (feedback round 1)": no TCP port is opened; the engine is reached through a pipe and a token.

kind on the Windows runner failed at "Writing configuration": it reads a file through `docker exec`, and the output arrived empty. Every `docker exec`, `docker attach` and `docker run` without `-d` printed nothing from Windows, while the same exec inside WSL, also over TCP on its own `127.0.0.1:2375`, worked. The listener on Windows' `127.0.0.1:2375` was `wslrelay`, WSL's localhost relay for NAT networking. The docker CLI half-closes the connection once stdin is done, and the engine only writes the output after that; the relay loses what comes after the half-close. Pulls and other plain requests were never affected, which is why nothing caught it.

- **dockerd no longer listens on WSL's loopback with NAT networking,** so `wslrelay` does not take the port. dockyard-agent serves the engine on WSL's own address, port 2375, and accepts only the default gateway, which is Windows. A container reaching that address is refused, like `host.docker.internal:2375` already was.
- **The tray, or the wizard while it runs the engine, listens on `127.0.0.1:2375` and relays to it,** passing half-closes on. The endpoint, contexts and `.testcontainers.properties` stay as they are.
- **Mirrored networking is unchanged:** loopback is shared for real there, and the WSL interface `loopback0` is how both the agent and dockyard-init tell. `DOCKYARD_TCP` still asks for the old listener explicitly.
- **The engine now needs a Dockyard process on Windows with NAT networking,** which it already did in practice: the tray's `wsl.exe` keeps the distro alive. A tray that starts while an engine runs finds it and relays again, rather than starting a second dockyard-init that would take the running engine's socket away.
- **Tests:** the agent's listener and the Windows relay each pass an exchange where the engine answers only after the client half-closed, and the Windows end-to-end run now checks `docker exec`, an attached `docker run` and stdin through `docker exec -i`, and starts the engine through the tray as a user does.

## 2026-11-12: kind is pinned with its checksums, installed by default, and the dashboard reads clusters from the engine

Superseded in part: `dockyard cluster` exists, kubectl and Helm are components, and since 2026-11-13 every download is pinned.

`DOK-22`, the owner's "basic kind support" (feedback round 1).

- **Pinned, unlike Compose and Buildx.** Those follow upstream's newest release after 14 days and are downloaded without a checksum; kind publishes its checksums next to the binary, so only a hash reviewed into `Kind.cs` catches a replaced file. A Dockyard release moves kind, which costs one line per platform. v0.33.0, Kubernetes 1.37 by default. The checksums were checked against our own download of each binary. That Compose, Buildx and the credential helpers are not checksummed is left as it was here and named for the audit.
- **Installed by default, as every optional component is.** A new install gets everything (2026-11-06); kind is a 10 MB file that runs nothing until a cluster is created. Existing installs get it on their next setup run or update, and `--without kind` or **Remove** keeps it out.
- **Where:** next to `docker` on Windows and macOS, in folders Dockyard owns. On Linux `/usr/local/bin`, through the setup script as root, with a marker in `/etc/dockyard`: a kind there without the marker is the user's and is never replaced or removed. GitHub's Ubuntu runner has such a kind, which the end-to-end test removes first.
- **The CLI is kind.** Dockyard has no command of its own to wrap, and a wrapper would only rename kind's verbs. kind follows the docker context; on Windows that has to be `linux`.
- **The dashboard reads clusters from the engine's containers** by kind's labels (`io.x-k8s.kind.cluster`, `.role`), so it updates live from events and needs kind only to create, delete and get a kubeconfig. It runs kind with `DOCKER_CONTEXT` set to the context it shows and the docker CLI's folder first on `PATH`, since an app started from the menu bar has no shell `PATH`.
- **Use context runs `kind export kubeconfig`,** which changes `~/.kube/config` the way `kind create` already does (replaced 2026-11-15: Dockyard writes the kubeconfig itself, see DOK-28). Nothing else of the user's Kubernetes setup is touched. kubectl is not installed: the owner asked for kind, and any kubectl works with the context.
- **Verified in CI only, never on the owner's machine:** the VM image test creates a cluster on the VM kernel the Mac uses (x86_64 build of the same Alpine kernel), and the Linux and Windows end-to-end runs create one, reach its API server on `127.0.0.1` and delete it. The Mac end-to-end runs cannot boot the VM, so on macOS only install and removal are checked there.

## 2026-11-07: A published port on macOS also listens on IPv6

`DOK-21`. Only the Mac lacked it: Windows already relays `[::1]` to the published port (`LoopbackForwarder`), and on a Linux host Docker itself binds both families. The helper on the Mac listened on 127.0.0.1 or 0.0.0.0 alone, so `http://[::1]:8080` and clients that try IPv6 first without falling back got a refusal. It now also listens on `::1` for a loopback publish and on `::` for a wildcard one, IPv6-only so the two sit side by side, for TCP and UDP. If something else already holds the IPv6 side it keeps it, the helper says so once, and IPv4 forwards as before. The fix was small, so nothing is documented as a limit.

## 2026-11-07: Uninstall on a Linux host takes the agent's rules and addresses away, matched by what is Dockyard's

`DOK-19`. Uninstall stopped the agent but left `DOCKYARD-INPUT`, the nat redirects and DNAT rules, the firewall openings on container interfaces, and 198.19.250.1 and .254 on `lo` until a reboot. The setup script now removes them after stopping the agent and before restarting Docker. It finds them in `iptables -S` by what only Dockyard uses (its 198.19.250.0/24 range, 127.77.0.1, its chain, and the three ports of the firewall opening) rather than asking the installed agent, because the binary on disk can be older than the uninstaller and a restarted older agent may have stacked copies. A test runs the script against the agent's own rule list with stand-ins for `iptables` and `ip`, so a rule added later without a matching pattern fails there, and the Linux end-to-end run checks a real machine after uninstall.

## 2026-11-07: The window is given its settings, so tests never share the user's file

`DOK-18`. Every `MainViewModel` loaded and saved the real `settings.json`, so the wizard and component tests, which xUnit runs in parallel, read and wrote one file at the same time. On Windows a write while another test reads it fails with a sharing violation, `Run` turned that into the status line, and the row never updated, which is why only Windows failed. The tests also changed the settings of whoever ran them. `Settings` now remembers the file it was loaded from and saves there, and the view model takes one; the app passes none and gets the user's file as before, and each test gets its own in a temporary folder. Nothing in the app changes how or where it saves.

## 2026-11-07: Releases are read from github.com, not the API

Superseded in part: the tools are pinned in the repository since 2026-11-13, and Dockyard's own parts come from `components.json` since 2026-11-27. Not using the API still holds.

Anonymous API calls are limited to 60 an hour per address, shared by everyone behind one office network or VPN, and an install or update failed on it. Nothing in Dockyard calls the API now.

- **Dockyard's own releases:** the `releases/latest` redirect gives the tag, and `SHA256SUMS` gives both the asset names and their hashes.
- **Compose, Buildx and the credential helpers:** `releases.atom` gives the tags and dates the 14-day wait needs, which the redirect cannot. It shows the last 10 releases and has no prerelease flag, so a tag with a suffix counts as a prerelease. Asset names are fixed templates with the tag in them, because Buildx's `checksums.txt` lists only some of its assets.
- **A 403 or 429 from any of these** is "could not check right now" on the update row and a plain sentence in an install. github.com has limits of its own, so this can still happen, only far less often.

`UseSystemResourceKeys` is off for the app and wizard: it removed .NET's message texts to save size, so every framework error reached the user as a key such as `net_http_message_not_success_statuscode_reason`.

## 2026-11-06: The CA's key stays off what containers can read, with the name constraint still as the limit

A privileged container on the engine's Linux can read `/Users` on a Mac and `/mnt/c` on Windows, so a restricted file there is readable. The owner has not decided otherwise, so the name constraint stays what limits the damage, and the key moved where no manual step is needed:

| Host | Where | What a container sees |
|---|---|---|
| macOS | Login keychain, written over stdin to `security`. Nothing outside `/Users` is writable without root | The keychain file, encrypted with the login password |
| Windows | `ca.key.dpapi`, DPAPI for the current user | Ciphertext, of no use without the user's logon |
| Linux host | Still a file, mode 0600 | A privileged container is root on the machine; no store holds against that |

- **It does not help against code running as this user:** that can ask the keychain or DPAPI just as Dockyard does.
- **A store that cannot answer is not "no key".** A locked keychain must not make a new CA and ask for trust again, so reading throws, and turning HTTPS on then reports it with plain HTTP still working. The tray only reads the key when a certificate is due.
- **No fallback to a file:** that would quietly undo this.
- **No migration:** no release ever wrote the old file.

## 2026-11-06: Findings from the DOK stack review

- **Firewalls:** a redirected packet arrives addressed to the bridge, so ufw's default deny dropped `host.docker.internal` and domains. The agent accepts those three ports on container interfaces only, ahead of ufw. They refuse whatever was not redirected to them.
- **A proxy only on Windows' loopback with NAT networking** was written into the engine's config, and no pull worked. That was a regression on such a PC, so it is now probed from WSL before every engine start. If out of reach the engine goes direct and the wizard says so.
- **The NRPT rule follows the Linux engine component.** Removing that row now asks for administrator approval, before anything changes.
- **Approval from another administrator's account:** the elevated step gets the certificate itself, since it cannot read this user's owner-only folder. It only adds a root carrying exactly the name constraint, since the value comes from a less trusted process.
- **Logins stay in the OS store on uninstall, and the wizard names them.** They are not erased: other Docker apps read the same entries, and a password cannot be got back.

## 2026-11-06: Any component can be removed, except what the rest stands on

Superseded in part by 2026-11-27, "Neither the CLI nor the dashboard is the core": either app can go as long as one stays. docs/reference.md has the current table.

The owner asked for every component to be a row with Add and Remove, in the wizard and with `--with` and `--without`.

| Required | Why |
|---|---|
| Dockyard | It runs everything; Uninstall is how it goes |
| Docker CLI (Windows, macOS) | Both engines, Compose and Buildx are used through it. It used to be one row with the Windows engine, so it now has its own row and can be installed from the same zip without the engine |
| The engine on macOS | It is the only one there |
| Docker on Linux | Dockyard manages it but does not own it: the packages stay the user's, also after uninstalling Dockyard |

- **The last engine cannot go**, on Windows, where there are two. Dockyard does nothing without one, and Uninstall exists.
- **Removing an engine keeps its images.** The WSL distro and `ProgramData\\docker` stay, the context goes, and the docker command moves to the engine that is left. Deleting them takes `--remove-data`, for the Linux engine. Silently destroying images because a row was clicked is not worth one button less.
- **What was removed stays removed** across reruns and updates, in `RemovedComponents`, as the dashboard already did by its files.
- **A refused silent request exits 2 before anything changes.**
- **Compose and Buildx being gone is not a broken install:** the dashboard's Compose actions then report the failure, and the row says it uses them.

## 2026-11-06: The dashboard's version is shown and updated on its own, and the release stays one

Superseded by 2026-11-27, "Components release on their own, found through `components.json`".

The dashboard has its own row with versions and **Update**, and one can be newer than the app. It is still built from the same tag: separate release trains would mean a second tag series and asset set for something the same commit always builds. On Linux its package depends on the exact version of the app's, so updating it updates both, and the row says so.

The installed version comes from the file on Windows, and from `--version` on macOS and Linux. A dashboard from before this has no `--version` and would open its window, so it is never asked: it came with the app's version.

## 2026-11-06: The process is called Dockyard Dashboard, and only the published file changed name

Superseded in part: on Windows and Linux the file and process are `dockyard-dashboard`; the older names are no longer looked for since 2026-11-26.

What Task Manager's Details tab, Activity Monitor and `ps` show comes from the file name, and Task Manager's Processes tab from the file description, so both changed. The assembly stays `Dockyard.Dashboard`, since `avares://` addresses go by assembly name and a space would have to survive all of them. The release asset also stays `Dockyard.Dashboard.zip`: scripts and trays already out there ask for it by name.

- **Linux truncates:** `/proc/<pid>/comm`, `ps`, `top` show `Dockyard Dashbo`, 15 characters. The kernel does that, and no name of this length avoids it.
- **The old name is still found and stopped:** wizard, update, uninstall and Remove look for both, and installing removes the old file and whatever the old manifest listed.
- **A v0.2.1 tray updating itself** runs the old installer code, which unpacks the new name next to the old file. The tray finds either, and the next wizard run removes the old file, because the tray cannot write to Program Files by itself.
- **Defender exclusions go by path,** so an app update now also adds the new path.
## 2026-11-06: The local CA's key stays on the host, and only for dockyard.test

Superseded in part by the entries of 2026-11-25: the domain is `dockyard.internal`, and the path length is 1 because each cluster gets an intermediate.

`DOK-16`. A CA in the trust store is a risk to everything the browser trusts, so it is built to be worth little if taken:

- **Name constrained, as a critical extension,** to `dockyard.test`, with path length 0. macOS, Windows, Chrome and Firefox all enforce this; a stolen key cannot sign `www.bank.com`.
- **Its key is never given to the engine's Linux.** The agent gets a 90 day wildcard leaf, kept in memory only and handed over by the tray after each engine start, so an agent without a tray serves HTTP only.
- **Off by default.** It is a button with the explanation next to it, and declining leaves plain HTTP working. Silent setups only do it with `--trust-https`, and then only with what needs no prompt.
- **Which store:** Windows uses the machine's, through the wizard's UAC prompt, because the current user's store raises its own dialog. macOS uses the login keychain from a window, and the system keychain from a silent setup with sudo. Linux uses the system's plus the user's NSS database where one exists; a snap or flatpak browser keeps its own and will warn.
- **Removal:** turning it off and uninstalling both remove the trust and delete the key. Windows removes by subject name, so nothing stays even if the key folder is already gone.
- **Where the key is:** see the entry on keeping it off the shares.

## 2026-11-06: Domains resolve per place, and no port 80 is taken on the host

Superseded in part by 2026-11-25, "Container names move to dockyard.internal, without an alias": read `dockyard.internal` for `dockyard.test`.

`*.dockyard.test` (`.test` is reserved, so it can never be a real name) is answered by the agent, which also proxies HTTP by `Host` header to the container. The name resolves to something different from each place, because no single address works from all of them:

| Asked from | Answer | Why |
|---|---|---|
| A container | 198.19.250.1 | Ports 80 and 443 there redirect to the proxy |
| The Mac | 127.77.0.1, through `/etc/resolver` and a DNS relay on 127.0.0.1:15353, then a relay in dockyard-host | Was the VM's own address until 2026-11-29, when the VM left Apple's NAT for gvproxy (see that entry) |
| Windows | 127.77.0.1, through an NRPT rule, then a relay in the tray to WSL's loopback (in dockyard-host since 2026-11-25, and the name answered there since 2026-11-30) | Only loopback is shared with WSL. All of 127/8 is loopback on Windows, so this cannot clash with `127.0.0.1:80` |
| A Linux host | 127.77.0.1, through a systemd-resolved routing domain to port 2353 | iptables redirects 80 and 443 on that address: binding them would make every later `-p 80:80` fail, since Linux refuses a wildcard bind next to a specific one |

- **Names are flat, `project-service.dockyard.test`, not `service.project.dockyard.test`.** A wildcard certificate covers one label, so deeper names would need a certificate per project and the CA key online.
- **Port choice:** one chosen in the dashboard, then the `dockyard.port` label (`dev.orbstack.http-port` also counts), then what actually listens in the container, then what it exposes. Choices are kept by container name, because Compose replaces containers when their configuration changes.
- **Redirected listeners are open on all interfaces and refuse anything not redirected from port 80 or 443,** which is what keeps them off the LAN on a Linux host and mirrored WSL.
- **macOS 15 and later asked for Local Network access for a browser** reaching the VM's address. Since 2026-11-29 a LaunchDaemon holds the loopback alias instead.

## 2026-11-06: Tray actions are a native menu, not a popover window

`DOK-2` says popover. A window in the tray process would load the UI stack it otherwise never touches until the settings window opens, and this app competes on memory. The native menu gives the same actions: start, stop, restart, open the first published port. It lists at most 20 containers, refreshes on the tray's existing 10 second tick while the engine runs, and is only rebuilt when the list changed. A menu replaced while open would close on the user.

## 2026-11-06: Files in containers and volumes go through the archive API, in the dashboard

`DOK-5` and `DOK-17` share one file browser built on `GET`/`PUT .../archive`. This needs no shell or `ls` in the image, works on stopped containers, and needs nothing new in the VM, so it costs no memory while unused.

- **Listing reads the whole subtree**, since a tar cannot skip a folder. Only headers are kept, but a huge folder takes as long as reading it. Nothing lists until the Files tab is opened.
- **No delete.** The archive API has none, and deleting through `exec` would not work in a stopped container or an image without a shell. Edit, upload and download cover what the backlog asks for.
- **OrbStack mounts these at `~/OrbStack`; this does not.** On macOS that takes a privileged file server, and it competes on memory. Windows gets **Open in Explorer** through `\\wsl.localhost`, which costs nothing. So on macOS and Linux "reachable from the host" means through the dashboard.
- **A volume is held by a container that never starts**, on an empty image created on the spot, labelled `dockyard.helper` and hidden from the list.
- **Screens were not prototyped first:** this app is Avalonia with no `yarn design` prototype mode, so the build skill's prototype step has nothing to run on. The Files tab follows the existing panels.

## 2026-11-06: Import copies through both engines' APIs

Docker Desktop's disk image format is its own and changes, so the import never reads it: both engines stay up and data goes over their APIs, unbuffered. This covers anything an engine holds and needs no extra space beyond the target.

- **Containers are committed first** and arrive stopped. Pulling their image again would lose what changed inside them, and starting them could clash on ports with what still runs in Docker Desktop.
- **Volumes go through a holder container that is never started**, on an empty image made on the spot, so nothing is pulled and no container runs in the source.
- **A name already in the target is skipped and reported, never overwritten.** Networks get a fresh subnet, since containers find each other by name and the source's range may clash.
- **Tested against a second engine in CI, not against Docker Desktop itself**, which no runner has. Starting Docker Desktop and its socket paths are unverified until a real machine runs it.

## 2026-11-06: The proxy is read at each engine start, and daemon.json is rendered by the app

On macOS and in WSL the app renders the engine's `daemon.json` at every start (macOS through a read-only virtiofs share, WSL by copying it in), so nothing the user would have to edit lives in the engine. On a Linux host the file belongs to the system's Docker, so it is merged, and a `proxies` block somebody else wrote stays.

- **Containers get the proxy through the CLI's `proxies` in `~/.docker/config.json`, keyed by Dockyard's endpoint.** A `default` entry would also change what happens in OrbStack's or Docker Desktop's contexts.
- **A proxy on the host's loopback is rewritten to 198.19.250.254**, the host address only the engine's Linux has, so corporate agents listening on `127.0.0.1` work.
- **A change while the engine runs applies at its next start**, not at once: restarting by itself would stop the user's containers.
- **PAC files are not followed:** the engine takes one fixed proxy. Following one would need a proxy of our own that evaluates JavaScript, and that is memory this app is competing on.
- **No VPN code exists on purpose.** On macOS the VM's traffic goes through gvproxy (vmnet NAT until 2026-11-29) and the Mac's routes, and DNS through the Mac's resolver; WSL mirrored networking and DNS tunnelling do the same. CI cannot run a VPN, so this is unverified until tried on a real one.

## 2026-11-06: Shared Docker paths are only taken when free

`/var/run/docker.sock` and `credsStore` in `~/.docker/config.json` are shared with every other Docker app.

- **The socket:** a link another app made stays, even dangling while that app is stopped, because OrbStack and Docker Desktop recreate and rely on theirs. The cost is that tools that ignore contexts keep using that app. A small LaunchDaemon recreates the link at boot since macOS clears `/var/run`; `~/.docker/run/docker.sock` needs no administrator. `.testcontainers.properties` is only written when the system socket is free, or Testcontainers would silently leave the other app.
- **`credsStore`:** set only when unset. Existing plaintext logins move to the store before they leave the file, and if one fails the file is untouched. Uninstall takes back only a store that Dockyard set (a marker file says so), since a store whose helper is gone breaks every `docker login` and pull.
- **macOS needs the PATH entry first:** docker finds the helper through the PATH, and a store it cannot find would also break `docker login` from other apps. So without administrator approval `docker login` stays as it was until the wizard runs with approval.
- **Linux without a session bus or a working secret service keeps Docker's default.** There is no OS store to go to, and setting one makes `docker login` fail. The wizard says so.

## 2026-11-06: Host and name services live in dockyard-agent, on addresses only the engine's Linux has

Superseded in part by 2026-12-15, "An engine release reaches every install by itself; the apps carry no engine": the agent comes from the engine's release. The addresses still hold.

`host.docker.internal` works without `--add-host` by making the agent the DNS server of every container (daemon.json `dns`), which also gives one place for domains later. The other options were dnsmasq, one more process and config file for no gain, or `--add-host` at each `docker run`, which is not automatic.

- **198.19.250.1 (DNS) and .254 (the host)** sit on `lo` inside the engine's Linux. They are in the benchmark range, and nothing outside that Linux ever sees them, so they cannot clash with a VPN.
- **The host is reached through its loopback, not through the VM's NAT gateway.** Most dev servers bind `127.0.0.1` or `::1`, which the gateway cannot reach, and macOS's firewall can block the gateway. iptables redirects to the agent, which reads `SO_ORIGINAL_DST`, opens a vsock connection, and the helper dials loopback on the Mac, IPv4 then IPv6. As on Docker Desktop and OrbStack, this gives containers the host's loopback services; UDP is not carried.
- **A connection not redirected from the host address is dropped**, and `DOCKYARD-INPUT` drops anything for these addresses that did not come from `lo`, `docker+` or `br-+`, because on a Linux host or mirrored WSL the LAN is one interface away. A container on a bridge renamed by `com.docker.network.bridge.name` does not get these services.
- **On WSL the app carries the agent, since the image is only imported once.** `Dockyard.exe` embeds a tarball of the agent and scripts and lays it over the distro before each start when its hash changed; `dockyard-update` still only replaces Docker. The agent is a static musl binary so it also runs on a glibc host. It exits with dockerd so it does not keep WSL running. `2375` is refused from containers: through `host.docker.internal` it would be the unauthenticated engine.
- **With NAT only the gateway reaches Windows**, for services listening beyond loopback and past its firewall. Mirrored networking is what reaches `127.0.0.1` there. It is written after the distro is imported, as in v0.2.1, so it applies from the next WSL start. It is left out on Windows Server: on Server 2025 mirrored mode gave WSL no network interfaces at all and cut Windows off from `127.0.0.1:2375`.
- **All other names go to whatever `/etc/resolv.conf` says at that moment**, read per query, so a VPN that changes DNS after the engine started takes effect without a restart.

## 2026-11-06: A window waits for the display instead of catching the crash

On a locked Mac, Avalonia's native code aborts at startup with error -6661, so no managed handler can catch it. The wizard and dashboard check the session first (`CGSSessionScreenIsLocked`, console) and wait up to 10 minutes, then exit quietly; the tray waits as long as it takes, because the login item can start before the unlock. The engine does not start until then, which only matters for a tray started on a locked screen.

Uninstall removes every bundle with Dockyard's id that it can find (where the login item points, both Applications folders, `.new` and `.old` leftovers), because the wizard from a one-liner only knew `~/Applications`. A bundle with another id is never touched.

## 2026-11-05: The wizard owns the install, the one-liners only fetch it

Superseded by 2026-11-26, "The CLI is the core; the Toolbox is gone": there is no wizard, the options are `--with` and `--without`, and the file is `dockyard-windows-x64.exe`.

The owner found install logic in `install.ps1` and manual steps in the README. All install logic is now in `Dockyard` itself, one binary with three faces: the wizard window, `--silent`, and the tray. The scripts download it, check `SHA256SUMS` and launch it, passing their arguments through.

- **Rerun:** without `--dashboard` or `--no-dashboard` an existing install keeps what it has. A skipped dashboard must not come back by itself.
- **Updating from the wizard always runs the full install**, not "replace the app". Going from v0.1.0 needs the `dockyard` distro, and replacing the exe alone would leave a tray with no engine.
- **The installed Windows tray can now replace itself:** it renames the running exe aside. Earlier builds copied over their own running exe and failed with a sharing violation (reproduced on a Windows runner), so those installs can only update through the one-liner.
- **`Downloads\Dockyard.exe` stays the Windows download path:** a Defender ASR exclusion goes by path, and machines that already excluded this one should keep working.
- **No sign-out:** `daemon.json`'s `group` names the user next to `docker-users`, and Linux gets an ACL on the socket. Both take effect at once; group membership does not. The name goes in only if it resolves, because dockerd refuses to start on one that does not.
- **`.wslconfig`:** mirrored networking is only added when `networkingMode` is unset, on a marked line that uninstall takes back. WSL is not shut down to apply it, since that would kill the user's other distros.
- **macOS silent shows no dialog:** without passwordless sudo the PATH entry and Rosetta are skipped with a message. The wizard window asks through the normal administrator prompt.
- **Release assets arrive through a draft.** A draft is invisible to `releases/latest`, so nobody can see a release without its assets. The release skill's manual `gh release create` is not run here: it would create the release before the pipeline, which then cannot.
- **Two PRs around the release:** the wizard first, then the tag, then the new scripts. The old scripts work against the new release, and the new scripts need its assets, so main's scripts never point at assets that do not exist.

## 2026-11-05: macOS start always runs prepare, the data disk is only formatted when it reads as zeros

`MacHost.Start` runs `dockyard-vm prepare` before every boot. `vm.json` holds absolute kernel paths and the root image holds the kernel's modules, so without it a moved app does not boot and a self-updated app boots a new kernel on old modules. Prepare only copies when the bundled release changed.

The VM init formats `/dev/vdb` only if its first 64 KiB are zero, and powers off if the disk does not mount. A filesystem probe that misreads a disk would wipe the user's images, and continuing without the disk would put them on the root image, which every update replaces.

## 2026-11-05: OrbStack must-haves came from a stated test

The owner asked which Docker-related OrbStack features Dockyard must have. No source can settle "must", so the [thesis](research/orbstack-docker-features/thesis.md) states a test: a workflow that fails, needs manual setup or is unsafe by default, or a differentiator with evidence beyond OrbStack's own marketing. `DOK-7` to `DOK-17` were added on that basis, and `DOK-2` and `DOK-5` were kept as must-haves. Backlog scope otherwise did not change.

The research standard says a thesis never decides what to build. The owner's brief asked for the classification and the backlog items, so the brief wins for this run. The PR is left for the owner's review, not merged. Mechanism, naming and per-OS design stay open until the slice is prototyped and built.

## 2026-11-13: Sidebar items carry their section's name for automation

The Windows end-to-end run's "Clusters" and "Images" screenshots showed the containers list. The dashboard switched sections fine when clicked; the automation never clicked. A sidebar item's automation name was the `Section` record's `ToString`, so UI Automation's search for "Clusters" found the text inside the item, which has no select pattern, and the script skipped silently. Screen readers read the same record text. Items are now named after their section, a headless test selects each one through its automation peer on every CI platform, and the e2e script selects the list item and fails when it is missing or not selected.

## 2026-11-13: DNS servers in a Linux host's daemon.json become the agent's upstream

The Linux end-to-end run failed once on "daemon.json names the agent". It was not a race: some of GitHub's runners (those provisioned with the hosted compute agent's DNS resolver) boot with `/etc/docker/daemon.json` set to `{"dns": ["168.63.129.16"]}`, written before the job starts; most boot with no file. Dockyard treated any `dns` it had not written as the owner's choice and left it, so on those machines containers silently had no `host.docker.internal` and no `dockyard.test` names. A probe of 30 runners found the file on one.

- **Dockyard now takes the `dns` key and keeps the servers it held** in `/etc/dockyard/dns-upstreams` (resolv.conf form). The agent asks those servers, not `/etc/resolv.conf`, for every name that is not Dockyard's, so containers resolve other names through the same servers as before and also get Dockyard's names. The agent runs in the host's network namespace and as root, so it reaches whatever server the containers could.
- **Uninstall puts those servers back** into `daemon.json`. A reinstall over a file that already names the agent keeps the saved servers; one over a file without `dns` removes them.
- **Rejected: leaving the setting and telling the user**, the old behaviour. It made the product's core feature depend on a file some provisioners write without the user knowing, and the message was easy to miss in a silent install.
- **The e2e starts every run from a daemon.json naming the runner's DNS server**, and the later fresh install from none, so both kinds of runner test both paths.

## 2026-11-13: Each host is a thin IEngineHost over classes that each do one thing

DOK-23. `MacHost`, `LinuxHost`, `WindowsHost` and `MachineSetup` were 450 to 650 lines each, mixing install and uninstall, the running engine and the trust store. They are now classes of their own, and the host only wires `IEngineHost` to them:

- **macOS:** `MacVm` (the helper process, its images, the daemon.json it boots with), `MacComponents` (CLI, plugins, kind, dashboard, self-update), `MacSetup` (bundle, administrator steps, context, sockets, login item), `MacTrust`.
- **Linux:** `LinuxRoot` (getting root, and setup-linux.sh), `LinuxComponents` (Dockyard's packages or tarball, Docker's packages, plugins, kind), `LinuxSetup` (agent and daemon.json, autostart, credential store), `LinuxTrust`. The engine is three systemctl calls and stays in the host.
- **Windows:** `WslEngine` (the distro's keep-alive and the pipes), `WindowsServiceEngine` (the Windows engine's service), `WindowsTrayServices` (published ports, domain relay), `WindowsSetup` (machine steps in or out of elevation). `MachineSetup` keeps only the order of install, update and uninstall, over `MachineEngine`, `MachineApps` and `MachineTrust`.

Separate classes, not partial classes: a partial class keeps one set of fields that every part can touch, which is the coupling the split is meant to remove. No behaviour changed. The code moved as it was, and the unit tests and the three e2e runs are the check.

## 2026-11-25: Container names move to dockyard.internal, without an alias

The owner chose `.internal`, the name space ICANN reserved for private use, over `.test`, which is meant for testing. `*.dockyard.test` stops answering in 0.9.0: no alias. Setup takes out the old NRPT rule on Windows and `/etc/resolver/dockyard.test` on macOS, and the local CA is replaced, because its name constraint names the zone. The machine is asked to trust the new one once.

## 2026-11-25: All installation logic is in the Toolbox; the one-liners only fetch it

Superseded by 2026-11-26, "The CLI is the core; the Toolbox is gone": the logic is in the library `Dockyard.Setup`.

The owner: the Toolbox is meant for installing all components and features, and the scripts the one-liners download stay minimal. Each script finds the release, downloads the Toolbox, checks it against `SHA256SUMS` and starts it with its arguments. `install.ps1` lost `-Build` (`gh run download` and `--assets` do the same by hand), the `-EngineOnly` and `-NoStart` aliases, the clean-up of earlier downloads and the Defender exclusion it added when the Toolbox was blocked; it now says how to allow it. DNS routing rules and trusting the CA stay in the Toolbox's setup, not in dockyard-host, which only runs what has to run while the engine does.

## 2026-11-27: Neither the CLI nor the dashboard is the core; each app packages and installs on its own

Superseded in part by 2026-11-30, "The tray is its own download on every OS", and 2026-12-15, "An engine release reaches every install by itself; the apps carry no engine".

DOK-79 and DOK-78. The owner: "dockyard cli is NOT the core and can be uninstalled/installed seperate from dashboard and vice versa". This replaces DOK-59's CLI as the core component. Both apps are a presentation layer over `Dockyard.Setup`, and either runs the whole setup, silently too: `dockyard setup --silent` and `dockyard-dashboard --setup --silent` take the same arguments, and `--without cli` / `--with cli` add or remove the command. That is what DOK-78 needs, so packagers can later take either app; winget and Homebrew are not done (nothing is published there yet).

- **Each release carries what its app needs.** The dashboard's release has the macOS bundle (without the command inside), its own Linux tarball, deb and rpm, and the Windows zip. The CLI's has its executables and, on Linux, its packages. The engine-only macOS zip is gone: the CLI without a bundle uses a signed `dockyard-host-macos-arm64` from its release and the VM files from the engine's.
- **Linux: one folder per app**, `/usr/lib/dockyard` and `/usr/lib/dockyard-dashboard`, each with its own tray and libraries. Sharing the tray's libraries was what made `dockyard-dashboard` depend on `dockyard`; two copies of two small libraries cost less than a dependency, and dpkg sees no shared file.
- **macOS: the command is an app of its own** in `~/.dockyard/cli/dockyard`, so the bundle is the dashboard's and removing either leaves the other working.
- **Both Windows publishes embed the guest and the host** (`-p:GuestBundle`, `-p:HostExe`), so the dashboard can install the engine alone.
- **Rejected: the dashboard downloads the command to set up.** It would make the command the core again and fail offline.
- **Tags unchanged.** `cli/`, `tray/`, `dashboard/`, `engine/` and `v*`; the CLI's release stays the latest. The one-liners still fetch the command and run `dockyard setup <args>`.

## 2026-12-10: The Mac's engine looks after itself: health check, restart, panic reboot, kept console logs, trim, memory floor

The Linux VM hung for good after an oops and a soft lockup under days of Testcontainers load, nobody noticed, the oops was
lost with the next boot's console log, and a prune freed space the Mac never got back. A second stop that day said only
`stopping` and was never started again. Issues #464–#468.

- **dockyard-host checks the engine, not the apps.** Every 15 s it pings the daemon through the agent (as Dockyard, so it
  is not use that keeps the engine from idling) and checks that the agent reported in the last 45 s. One missed check is
  no verdict (sleep, a busy daemon); two make it unhealthy; two minutes of them stop the VM at once and boot it again. A
  restart kills the containers, so it waits that long. The helper is the one process that always runs under launchd and
  holds the VM; a watch in the tray or the CLI would die with them.
- **What the helper did is the same `EngineRecovery` line Windows' host gives**, on `run/vm.sock` (`recovery`), with a new
  `unhealthy` state. The tray, the dashboard and `engine ls` (`unhealthy`, `restarting`, and the text under Problem) show it
  without Mac-specific code. Starts again at once, then after 30 s and 2 min, then gives up; more than five losses in 30
  minutes also gives up, since restarting a crash loop forever would hide it.
- **The guest kernel panics on an oops or a soft lockup and resets 10 s later** (`panic_on_oops`, `softlockup_panic`,
  `panic=10`), set by dockyard-vm-init rather than the kernel command line, because vm.json keeps the command line of the
  install that wrote it. Since 2027-01-01 (#478) they are on the command line as well, added at each boot.
  Virtualization.framework does not reset an arm64 Linux guest: it sits at "Rebooting in 10
  seconds" for good. So the helper reads each run's console log at every health check and stops the VM as soon as it
  shows `Kernel panic - not syncing`; on a test VM the engine answered again 9 s after a panic. A guest that stops by
  itself goes through the same restart.
- **Console logs of the last five runs are kept** as `vm-console.N.log`, each cut to its last 4 MiB, where a panic ends. Since
  2027-01-02 (#464) Engine logs in the dashboard's engine menu opens them, with `host.log`: one tab with the run to
  choose, rather than a tab per run.
- **Every stop names who asked.** `stop <app> (pid): <why>` on vm.sock; SIGTERM and SIGINT name the sender's path and its
  parent, noted in the signal handler while the sender still runs (a shell's `kill` that exits at once stays a bare
  pid). A signal from launchd (logout, bootout) stops the engine as before; one from anything else exits 75, so launchd
  starts the helper again, and the next helper reports it as restarted.
- **A stop to restart is the helper's to finish.** Applying settings, an update and a new image used to stop the engine
  and rely on the app to start it again; an app that was killed in between (the tray was, at 22:34) left it stopped.
  `stop-to-restart` stops the VM and keeps the helper; docker commands wait for the start, and should none come within two
  minutes, the helper starts the VM itself and reports it. Each boot reloads vm.json and the root image, so an update's
  files apply.
- **No launchd reload over a running helper.** A start that finds the helper answering and the engine silent now fails
  with the reason instead of booting the job out, and a bootout waits for the job to be gone before the bootstrap, which
  failed while the old helper was still stopping and left nothing running the engine.
- **Trim, not `discard`.** Online discard slows every delete; the agent runs `fstrim` on the data and root disks 2 minutes
  after boot, whenever free space on the data disk grew by 1 GiB since the last trim (prunes from anywhere, removed images,
  build cache), and hourly, and logs each result.
- **Memory: a 2 GiB floor, faster regrow, compressed swap.** The balloon never takes the guest below 2 GiB (was 1 GiB),
  keeps 1 GiB headroom, and below 768 MiB available gives back at least 1.5 GiB at once. The agent reports every second
  while less than 1 GiB is available, every 5 s otherwise. A zram swap of half the VM's memory (zstd) turns pressure into
  slowness instead of the OOM killer. The VM's size already follows the Mac's RAM (half, at most 8 GiB): 4096 MiB on an
  8 GiB Mac is that rule, not a fixed number. `scripts/mac-memory-burst.sh` reproduces the suspected burst after an idle
  hand-back.
- **host.log lines carry a UTC timestamp**, without which none of the above can be put in order.
