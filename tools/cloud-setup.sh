#!/usr/bin/env bash
# SPDX-License-Identifier: MPL-2.0
#
# Setup for a cloud session that works on Obrys. A cloud environment's setup script runs it last,
# from the checkout, for example through `vyd cloud script --run tools/cloud-setup.sh`.
#
# It installs the .NET SDK that global.json names, restores the packages in locked mode so that a
# session starts with them, and builds the knowledge index where `vyd` is present. Every step is
# logged, a failed step is reported and passed over, and the script always ends with success, so
# a failure never stops a session from starting.
#
# The environment's network must allow dot.net and builds.dotnet.microsoft.com for the SDK, and
# the package registries for the restore.

set -u
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
install_dir="${OBRYS_DOTNET_DIR:-/usr/local/share/dotnet}"
bin_dir="${OBRYS_BIN_DIR:-/usr/local/bin}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

step() {
  local name="$1"
  shift
  echo "== $name"
  "$@" || echo "FAILED: $name"
}

install_sdk() {
  local script
  script="$(mktemp)" || return 1
  curl -fsSL -o "$script" https://dot.net/v1/dotnet-install.sh || return 1
  bash "$script" --jsonfile "$here/global.json" --install-dir "$install_dir" --no-path || return 1
  rm -f "$script"
  mkdir -p "$bin_dir" && ln -sf "$install_dir/dotnet" "$bin_dir/dotnet"
}

restore_packages() {
  (cd "$here" && "$install_dir/dotnet" restore --locked-mode)
}

build_index() {
  command -v vyd >/dev/null 2>&1 || { echo "vyd is not installed, so no index was built"; return 0; }
  (cd "$here" && vyd build)
}

step "the .NET SDK that global.json names" install_sdk
step "packages restored in locked mode" restore_packages
step "the knowledge index" build_index
echo "== done. dotnet $("$install_dir/dotnet" --version 2>/dev/null || echo "is missing")"
exit 0
