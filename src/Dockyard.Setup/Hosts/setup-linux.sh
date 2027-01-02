#!/bin/sh
# Dockyard setup for Linux, run as root (pkexec): setup-linux.sh install <user> [agent] [daemon.json] [dns-upstreams] [engine-version]
#   | uninstall "" [daemon.json] | packages
#   | add-bin <tool> <file> | remove-bin <tool> | add-tool <tool> [kubernetes-minor] [version] | remove-tool <tool> | daemon-json "" <file>
#   | declare-domain <domain> <certificate> | remove-domain <domain>
#   | agent "" <agent> <engine-version>
set -eu

action="${1:?usage: setup-linux.sh install <user> | uninstall | packages}"
user="${2:-}"
agent="${3:-}"
daemon_json="${3:-}"
[ "$action" = install ] && daemon_json="${4:-}"
kept_dns="${5:-}"
# The engine release the agent comes from, recorded next to it for updates.
engine_version=""
case "$action" in agent) engine_version="${4:-}" ;; install) engine_version="${6:-}" ;; esac
case "$engine_version" in *[!0-9A-Za-z.-]*) echo "not a version: $engine_version" >&2; exit 2 ;; esac
tool_arg="${3:-}"
tool_version=""
[ "$action" = add-tool ] && tool_version="${4:-}"
case "$tool_version" in *[!0-9.]*) echo "not a version: $tool_version" >&2; exit 2 ;; esac
# uninstall: the tools, by command and comma separated, that stay.
kept_tools=""
[ "$action" = uninstall ] && kept_tools="${4:-}"
rule=/etc/polkit-1/rules.d/50-dockyard.rules
socket_dropin_dir=/etc/systemd/system/docker.socket.d

[ -f /etc/os-release ] && . /etc/os-release
family=""
for id in ${ID:-} ${ID_LIKE:-}; do
  case "$id" in
    ubuntu|debian) family=apt ;;
    fedora|rhel|centos) family=dnf ;;
    arch) family=pacman ;;
    opensuse*|suse|sles) family=zypper ;;
  esac
  [ -n "$family" ] && break
done

has_systemd() { [ -d /run/systemd/system ]; }

# Only these: the script runs as root, and the name becomes a path.
tool_name() {
  case "$user" in
    kind|kubectl|helm) echo "$user" ;;
    *) echo "unknown tool: $user" >&2; exit 2 ;;
  esac
}

# A tool someone else put in /usr/local/bin stays theirs: Dockyard replaces and removes only the copies it installed.
add_bin() {
  name="$(tool_name)"
  bin="/usr/local/bin/$name"
  if [ -e "$bin" ] && [ ! -f "/etc/dockyard/$name" ]; then
    echo "$bin was not installed by Dockyard and stays as it is"
    return 0
  fi
  install -m 0755 "${tool_arg:?add-bin needs the file}" "$bin"
  mkdir -p /etc/dockyard
  : > "/etc/dockyard/$name"
  echo "Installed $bin"
}

remove_bin() {
  name="$(tool_name)"
  [ -f "/etc/dockyard/$name" ] || return 0
  rm -f "/usr/local/bin/$name" "/etc/dockyard/$name"
  echo "Removed /usr/local/bin/$name"
}

# A version that is not there, or a repository that does not answer, leaves the repository as it was.
keep_repo() {
  repo="$1"
  kept_repo="$(mktemp)"
  [ ! -f "$repo" ] || cat "$repo" > "$kept_repo"
  trap restore_repo EXIT
}

restore_repo() {
  if [ -s "$kept_repo" ]; then cat "$kept_repo" > "$repo"; else rm -f "$repo"; fi
  rm -f "$kept_repo"
  [ "$family" != apt ] || apt-get update -qq || true
}

drop_kept_repo() {
  trap - EXIT
  rm -f "${kept_repo:-}"
}

# pkgs.k8s.io has a repository per minor version, so the one named replaces whichever was there.
add_kubernetes_repo() {
  minor="${tool_arg:?add-tool kubectl needs the minor version}"
  case "$minor" in *[!0-9.]*) echo "not a version: $minor" >&2; exit 2 ;; esac
  url="https://pkgs.k8s.io/core:/stable:/v$minor"
  case "$family" in
    apt)
      keep_repo /etc/apt/sources.list.d/kubernetes.list
      export DEBIAN_FRONTEND=noninteractive
      apt-get update -qq
      apt-get install -y -qq ca-certificates curl >/dev/null
      install -m 0755 -d /etc/apt/keyrings
      curl -fsSL "$url/deb/Release.key" -o /etc/apt/keyrings/kubernetes.asc
      chmod a+r /etc/apt/keyrings/kubernetes.asc
      echo "deb [signed-by=/etc/apt/keyrings/kubernetes.asc] $url/deb/ /" > /etc/apt/sources.list.d/kubernetes.list
      apt-get update -qq
      ;;
    dnf)
      keep_repo /etc/yum.repos.d/kubernetes.repo
      cat > /etc/yum.repos.d/kubernetes.repo <<REPO
[kubernetes]
name=Kubernetes
baseurl=$url/rpm/
enabled=1
gpgcheck=1
gpgkey=$url/rpm/repodata/repomd.xml.key
REPO
      ;;
  esac
}

# Fedora has helm in its own repository; Debian and Ubuntu get Helm's.
add_helm_repo() {
  [ "$family" = apt ] || return 0
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq ca-certificates curl >/dev/null
  install -m 0755 -d /etc/apt/keyrings
  curl -fsSL https://packages.buildkite.com/helm-linux/helm-debian/gpgkey -o /etc/apt/keyrings/helm.asc
  chmod a+r /etc/apt/keyrings/helm.asc
  echo "deb [signed-by=/etc/apt/keyrings/helm.asc] https://packages.buildkite.com/helm-linux/helm-debian/any/ any main" \
    > /etc/apt/sources.list.d/helm-stable-debian.list
  apt-get update -qq
}

# A package's version has a revision after it, such as 1.37.2-1.1, which apt wants in full.
apt_version() {
  apt-cache madison "$1" | awk -F '|' -v wanted="$2" '{ gsub(/ /, "", $2); v = $2; sub(/-.*/, "", v); if (v == wanted) { print $2; exit } }'
}

# Installs or upgrades the package, or moves it to the version chosen, and takes away Dockyard's copy, which would come first on the PATH.
add_tool() {
  name="$(tool_name)"
  case "$name" in
    kubectl) add_kubernetes_repo ;;
    helm) add_helm_repo ;;
    *) echo "$name has no package" >&2; exit 2 ;;
  esac
  case "$family${tool_version:+ chosen}" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get install -y -qq "$name" >/dev/null ;;
    dnf)
      dnf -y -q install "$name"
      dnf -y -q upgrade "$name"
      ;;
    "apt chosen")
      package="$(apt_version "$name" "$tool_version")"
      [ -n "$package" ] || { echo "apt has no $name $tool_version" >&2; exit 4; }
      DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --allow-downgrades "$name=$package" >/dev/null ;;
    "dnf chosen") dnf -y -q install "$name-$tool_version" || { echo "dnf did not install $name $tool_version: its repository may not have it, see dnf's own message" >&2; exit 4; } ;;
    *) echo "No apt or dnf for $name" >&2; exit 4 ;;
  esac
  drop_kept_repo
  echo "Installed $name${tool_version:+ $tool_version} with $family"
  remove_bin
}

remove_tool() {
  name="$(tool_name)"
  case "$family" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get remove -y -qq "$name" >/dev/null ;;
    dnf) dnf -y -q remove "$name" ;;
  esac
  echo "Removed $name"
}

add_docker_repo() {
  case "$family" in
    apt)
      repo=debian
      case " ${ID:-} ${ID_LIKE:-} " in *" ubuntu "*) repo=ubuntu ;; esac
      codename="${UBUNTU_CODENAME:-${VERSION_CODENAME:-}}"
      export DEBIAN_FRONTEND=noninteractive
      apt-get update -qq
      apt-get install -y -qq ca-certificates curl >/dev/null
      install -m 0755 -d /etc/apt/keyrings
      curl -fsSL "https://download.docker.com/linux/$repo/gpg" -o /etc/apt/keyrings/docker.asc
      chmod a+r /etc/apt/keyrings/docker.asc
      echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/$repo $codename stable" \
        > /etc/apt/sources.list.d/docker.list
      apt-get update -qq
      ;;
    dnf)
      repo=rhel
      [ "${ID:-}" = fedora ] && repo=fedora
      url="https://download.docker.com/linux/$repo/docker-ce.repo"
      dnf -y -q install dnf-plugins-core
      dnf config-manager addrepo --from-repofile="$url" 2>/dev/null || dnf config-manager --add-repo "$url"
      ;;
  esac
}

install_packages() {
  if command -v dockerd >/dev/null 2>&1; then
    echo "Docker is already installed: $(dockerd --version)"
    return 0
  fi
  case "$family" in
    apt)
      add_docker_repo
      apt-get install -y -qq docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin >/dev/null
      ;;
    dnf)
      add_docker_repo
      dnf -y -q install docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
      ;;
    pacman) pacman -Sy --noconfirm --needed docker docker-buildx docker-compose ;;
    zypper) zypper --non-interactive install docker docker-buildx docker-compose ;;
    *)
      echo "Dockyard does not know how to install Docker on '${ID:-unknown}'. Install it with your distribution's package manager and run dockyard setup again." >&2
      exit 4
      ;;
  esac
  echo "Installed $(dockerd --version)"
}

# Docker may have come from elsewhere than Docker's repository, which is where these plugins live.
add_plugin() {
  case "$family" in
    apt)
      export DEBIAN_FRONTEND=noninteractive
      apt-get update -qq || true
      if ! apt-get install -y -qq "$user" >/dev/null 2>&1; then
        add_docker_repo
        apt-get install -y -qq "$user" >/dev/null
      fi
      ;;
    dnf) dnf -y -q install "$user" || { add_docker_repo; dnf -y -q install "$user"; } ;;
    pacman) pacman -S --noconfirm --needed "$user" ;;
    zypper) zypper --non-interactive install "$user" ;;
    *) echo "Add $user with your distribution's package manager" >&2; exit 4 ;;
  esac
  echo "Added $user"
}

# The tray icon needs a StatusNotifierItem host; Ubuntu ships one, other GNOME desktops have it as a package.
install_tray_host() {
  command -v gnome-shell >/dev/null 2>&1 || return 0
  case "$family" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get install -y -qq gnome-shell-extension-appindicator >/dev/null 2>&1 || true ;;
    dnf) dnf -y -q install gnome-shell-extension-appindicator >/dev/null 2>&1 || true ;;
  esac
}

install_libsecret() {
  command -v gnome-shell >/dev/null 2>&1 || [ -n "${XDG_CURRENT_DESKTOP:-}" ] || return 0
  case "$family" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get install -y -qq libsecret-1-0 >/dev/null 2>&1 || true ;;
    dnf) dnf -y -q install libsecret >/dev/null 2>&1 || true ;;
    pacman) pacman -S --noconfirm --needed libsecret >/dev/null 2>&1 || true ;;
    zypper) zypper --non-interactive install libsecret-1-0 >/dev/null 2>&1 || true ;;
  esac
}

install_acl() {
  command -v setfacl >/dev/null 2>&1 && return 0
  case "$family" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get install -y -qq acl >/dev/null 2>&1 || true ;;
    dnf) dnf -y -q install acl >/dev/null 2>&1 || true ;;
    pacman) pacman -S --noconfirm --needed acl >/dev/null 2>&1 || true ;;
    zypper) zypper --non-interactive install acl >/dev/null 2>&1 || true ;;
  esac
}

# Group membership only reaches sessions started after it changed. An ACL on the socket lets the user's current
# session use docker right away, without signing out, and the drop-in renews it whenever systemd recreates the socket.
grant_socket_access() {
  [ -n "$user" ] || return 0
  install_acl
  setfacl_bin="$(command -v setfacl 2>/dev/null)" || { echo "setfacl is not available: docker access applies after signing out and back in"; return 0; }
  if has_systemd; then
    mkdir -p "$socket_dropin_dir"
    cat > "$socket_dropin_dir/dockyard.conf" <<EOF
[Socket]
ExecStartPost=-$setfacl_bin -m u:$user:rw /run/docker.sock
EOF
    systemctl daemon-reload
  fi
  if [ -S /run/docker.sock ]; then "$setfacl_bin" -m "u:$user:rw" /run/docker.sock; fi
  echo "$user can use docker right away"
}

# Tied to docker.service in both directions: it needs the engine's socket to be useful, and connecting to that socket
# itself would start an engine that is supposed to start on demand.
install_agent() {
  [ -n "$agent" ] || return 0
  install -d /usr/local/lib/dockyard
  install -m 0755 "$agent" /usr/local/lib/dockyard/dockyard-agent
  [ -z "$engine_version" ] || printf 'VERSION=%s\n' "$engine_version" > /usr/local/lib/dockyard/dockyard-release
  has_systemd || return 0
  cat > /etc/systemd/system/dockyard-host.service <<'EOF'
[Unit]
Description=dockyard-host: host.docker.internal, and the DNS and proxy containers for container names
BindsTo=docker.service
After=docker.service

[Service]
ExecStart=/usr/local/lib/dockyard/dockyard-agent --mode=host
RuntimeDirectory=dockyard
Restart=on-failure

[Install]
WantedBy=docker.service
EOF
  systemctl daemon-reload
  systemctl enable dockyard-host.service >/dev/null 2>&1
  if systemctl is-active --quiet docker.service; then systemctl restart dockyard-host.service; fi
}

# systemd-resolved sends one name space to one server and leaves the rest alone. Without it there is no such thing to
# hook into, and rewriting the machine's only resolver for this would be a poor trade: setup says what is missing.
route_domains() {
  [ -d /run/systemd/resolve ] || { echo "No systemd-resolved: container domains do not resolve by name here"; return 0; }
  mkdir -p /etc/systemd/resolved.conf.d
  printf '[Resolve]\nDNS=127.0.0.1:2353\nDomains=~dockyard.internal\n' > /etc/systemd/resolved.conf.d/dockyard.conf
  systemctl restart systemd-resolved
  echo "This machine asks Dockyard about names under dockyard.internal"
}

# The agent's addresses on lo and its rules outlive it until a reboot. They are found by what only Dockyard uses: its
# address range, its loopback address, its chain and its ports; a rule listed more than once is removed once for each copy.
remove_network() {
  for address in 198.19.250.1 198.19.250.254; do
    ip addr del "$address/32" dev lo 2>/dev/null || true
  done
  command -v iptables >/dev/null 2>&1 || return 0
  for table in filter nat; do
    iptables -w -t "$table" -S 2>/dev/null \
      | grep -E '^-A ' | grep -v '^-A DOCKYARD-INPUT ' \
      | grep -E '198\.19\.250\.|127\.77\.0\.1|DOCKYARD-INPUT|--dports 2378,2380,2381 ' \
      | while read -r line; do
          # shellcheck disable=SC2086
          set -- $line
          shift
          iptables -w -t "$table" -D "$@" || true
        done
  done
  iptables -w -t filter -F DOCKYARD-INPUT 2>/dev/null || true
  iptables -w -t filter -X DOCKYARD-INPUT 2>/dev/null || true
}

# $1 the certificate, $2 the name of its anchor file, $3 the name of the copy kept in /etc/dockyard.
add_anchor() {
  if [ -d /usr/local/share/ca-certificates ] && command -v update-ca-certificates >/dev/null 2>&1; then
    install -m 0644 "$1" "/usr/local/share/ca-certificates/$2.crt"
    update-ca-certificates >/dev/null
  elif command -v update-ca-trust >/dev/null 2>&1; then
    # Arch has this command too, with its anchors elsewhere.
    anchors=/etc/pki/ca-trust/source/anchors
    [ -d "$anchors" ] || anchors=/etc/ca-certificates/trust-source/anchors
    install -d "$anchors"
    install -m 0644 "$1" "$anchors/$2.crt"
    update-ca-trust
  elif command -v trust >/dev/null 2>&1; then
    trust anchor --store "$1"
    # What takes it out again needs the certificate itself.
    install -d /etc/dockyard
    install -m 0644 "$1" "/etc/dockyard/$3.crt"
  else
    echo "This distribution has no trust store Dockyard knows how to change" >&2
    exit 5
  fi
}

remove_anchor() {
  if [ -f "/usr/local/share/ca-certificates/$1.crt" ]; then
    rm -f "/usr/local/share/ca-certificates/$1.crt"
    update-ca-certificates --fresh >/dev/null
  fi
  for anchors in /etc/pki/ca-trust/source/anchors /etc/ca-certificates/trust-source/anchors; do
    if [ -f "$anchors/$1.crt" ]; then
      rm -f "$anchors/$1.crt"
      update-ca-trust
    fi
  done
  if [ -f "/etc/dockyard/$2.crt" ]; then
    trust anchor --remove "/etc/dockyard/$2.crt"
    rm -f "/etc/dockyard/$2.crt"
  fi
}

trust_ca() {
  add_anchor "$agent" dockyard-local-ca local-ca
  echo "This machine trusts Dockyard's certificate, for names under dockyard.internal only"
}

untrust_ca() {
  remove_anchor dockyard-local-ca local-ca
}

# A declared domain becomes a file name and a resolved routing domain, so only plain lower case labels, two or more.
declared_domain() {
  case "$user" in
    *[!a-z0-9.-]*|.*|*.|*..*|*.-*|*-.*|-*|*-) echo "not a domain: $user" >&2; exit 2 ;;
    *.*) echo "$user" ;;
    *) echo "not a domain: $user" >&2; exit 2 ;;
  esac
}

# The routing first: a declined or failed step leaves nothing trusted.
declare_domain() {
  domain="$(declared_domain)"
  if [ -d /run/systemd/resolve ]; then
    mkdir -p /etc/systemd/resolved.conf.d
    printf '[Resolve]\nDNS=127.0.0.1:2353\nDomains=~%s\n' "$domain" > "/etc/systemd/resolved.conf.d/dockyard-domain-$domain.conf"
    systemctl restart systemd-resolved
    echo "This machine asks Dockyard about names under $domain"
  else
    echo "No systemd-resolved: names under $domain do not resolve to Dockyard here"
  fi
  add_anchor "$agent" "dockyard-domain-$domain" "domain-$domain"
  echo "This machine trusts Dockyard's certificate for $domain, for names under $domain only"
}

remove_domain() {
  domain="$(declared_domain)"
  remove_anchor "dockyard-domain-$domain" "domain-$domain"
  if [ -f "/etc/systemd/resolved.conf.d/dockyard-domain-$domain.conf" ]; then
    rm -f "/etc/systemd/resolved.conf.d/dockyard-domain-$domain.conf"
    systemctl restart systemd-resolved 2>/dev/null || true
  fi
}

# Uninstall: every declared domain's anchor and routing, found by their names, whatever the settings still say.
remove_domains() {
  for file in /usr/local/share/ca-certificates/dockyard-domain-*.crt /etc/pki/ca-trust/source/anchors/dockyard-domain-*.crt \
      /etc/ca-certificates/trust-source/anchors/dockyard-domain-*.crt /etc/dockyard/domain-*.crt /etc/systemd/resolved.conf.d/dockyard-domain-*.conf; do
    [ -f "$file" ] || continue
    name="$(basename "$file")"
    name="${name%.*}"
    user="${name#dockyard-}"
    user="${user#domain-}"
    remove_domain
  done
}

# The DNS servers daemon.json named before the agent took their place; the agent asks them for containers. An empty
# file means there are none to keep any more.
keep_dns() {
  [ -n "$kept_dns" ] && [ -f "$kept_dns" ] || return 0
  if [ -s "$kept_dns" ]; then install -m 0644 "$kept_dns" /etc/dockyard/dns-upstreams; else rm -f /etc/dockyard/dns-upstreams; fi
}

# A running engine only reads this when it starts. A restart stops the user's containers, so with any running it waits for
# the engine's next start. Uninstall passes "now": what was written names an agent that is gone, and containers would lose DNS.
apply_daemon_json() {
  [ -n "$daemon_json" ] && [ -f "$daemon_json" ] || return 0
  if [ -f /etc/docker/daemon.json ] && cmp -s "$daemon_json" /etc/docker/daemon.json; then return 0; fi
  install -d /etc/docker
  install -m 0644 "$daemon_json" /etc/docker/daemon.json
  echo "Updated /etc/docker/daemon.json"
  has_systemd && systemctl is-active --quiet docker.service || return 0
  # Dockyard's own containers (DNS, proxy, etcd) always run and come back with the engine; only the user's count.
  if [ "${1:-}" = now ] || [ "$(docker ps --format '{{.Label "dockyard.service"}}' 2>/dev/null | grep -c '^$' || true)" -eq 0 ]; then
    systemctl restart docker.service
  else
    echo "Containers are running, so this applies the next time Docker starts"
  fi
}

# The user's edit from Dockyard: in place right away, and the previous file back when Docker will not start with it.
replace_daemon_json() {
  [ -n "$daemon_json" ] && [ -f "$daemon_json" ] || { echo "daemon-json needs the file" >&2; exit 2; }
  install -d /etc/docker
  previous=""
  if [ -f /etc/docker/daemon.json ]; then
    previous="$(mktemp)"
    cp /etc/docker/daemon.json "$previous"
  fi
  install -m 0644 "$daemon_json" /etc/docker/daemon.json
  echo "Updated /etc/docker/daemon.json"
  if ! has_systemd || ! systemctl is-active --quiet docker.service; then
    rm -f "$previous"
    return 0
  fi
  if systemctl restart docker.service; then
    rm -f "$previous"
    echo "Docker restarted with it"
    return 0
  fi
  if [ -n "$previous" ]; then install -m 0644 "$previous" /etc/docker/daemon.json; rm -f "$previous"; else rm -f /etc/docker/daemon.json; fi
  systemctl reset-failed docker.service docker.socket >/dev/null 2>&1 || true
  systemctl restart docker.service || true
  echo "Docker did not start with these settings, so it has the previous ones again" >&2
  exit 6
}

configure() {
  getent group docker >/dev/null || groupadd docker
  if [ -n "$user" ]; then
    usermod -aG docker "$user"
    echo "Added $user to the docker group"
  fi

  if has_systemd; then
    # Not --now: running this again must not stop the containers of an engine that is already running.
    systemctl disable docker.service containerd.service >/dev/null 2>&1 || true
    # Stopping and starting a few times within a minute trips systemd's limit, which stops the socket with it.
    systemctl reset-failed docker.service docker.socket >/dev/null 2>&1 || true
    systemctl enable --now docker.socket >/dev/null 2>&1
    echo "Docker starts on demand (docker.socket)"
  fi

  mkdir -p "$(dirname "$rule")"
  cat > "$rule" <<'EOF'
// Dockyard: members of the docker group may start and stop the Docker engine.
polkit.addRule(function(action, subject) {
  if (action.id == "org.freedesktop.systemd1.manage-units" && subject.isInGroup("docker")) {
    var unit = action.lookup("unit");
    if (unit == "docker.service" || unit == "docker.socket" || unit == "containerd.service") {
      return polkit.Result.YES;
    }
  }
});
EOF
  echo "Installed $rule"
  mkdir -p /etc/dockyard
  : > /etc/dockyard/installed
}

case "$action" in
  packages) install_packages ;;
  # $2 is the package here.
  add-plugin) add_plugin ;;
  trust-ca) trust_ca ;;
  untrust-ca) untrust_ca ;;
  remove-network) remove_network ;;
  # $2 is the tool here, $3 the checked file (add-bin) or the Kubernetes minor version (add-tool kubectl).
  add-bin) add_bin ;;
  remove-bin) remove_bin ;;
  add-tool) add_tool ;;
  remove-tool) remove_tool ;;
  # $3 is the new daemon.json here.
  daemon-json) replace_daemon_json ;;
  # $2 is the domain here, and $3 its certificate for declare-domain.
  declare-domain) declare_domain ;;
  remove-domain) remove_domain ;;
  # $3 is the new agent here.
  agent) install_agent ;;
  install) install_packages; configure; grant_socket_access; install_tray_host; install_libsecret; install_agent; route_domains; keep_dns; apply_daemon_json ;;
  uninstall)
    untrust_ca
    remove_domains
    if has_systemd; then systemctl disable --now dockyard-host.service >/dev/null 2>&1 || true; fi
    remove_network
    rm -f /etc/systemd/system/dockyard-host.service
    if [ -f /etc/systemd/resolved.conf.d/dockyard.conf ]; then
      rm -f /etc/systemd/resolved.conf.d/dockyard.conf
      systemctl restart systemd-resolved 2>/dev/null || true
    fi
    rm -rf /usr/local/lib/dockyard
    apply_daemon_json now
    rm -f "$rule"
    for tool in kind kubectl helm; do
      case ",$kept_tools," in *",$tool,"*) echo "Kept /usr/local/bin/$tool" ;; *) user="$tool"; remove_bin ;; esac
    done
    rm -rf "$socket_dropin_dir" /etc/dockyard
    rm -f /usr/local/bin/docker-credential-secretservice
    if has_systemd; then
      systemctl daemon-reload
      systemctl enable docker.service containerd.service >/dev/null 2>&1 || true
    fi
    # apt fails on a package it no longer knows, as a removed dashboard is once the local .deb is gone.
    case "$family" in
      apt)
        for package in dockyard-tray dockyard-dashboard dockyard; do
          if dpkg -s "$package" >/dev/null 2>&1; then DEBIAN_FRONTEND=noninteractive apt-get remove -y -qq "$package" >/dev/null; fi
        done
        ;;
      dnf)
        for package in dockyard-tray dockyard-dashboard dockyard; do
          if rpm -q "$package" >/dev/null 2>&1; then dnf -y -q remove "$package"; fi
        done
        ;;
    esac
    echo "Removed Dockyard; Docker packages, images and containers were kept"
    ;;
  *) echo "unknown action: $action" >&2; exit 2 ;;
esac
