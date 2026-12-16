#!/usr/bin/env bash
# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Static analysis (SAST) with Semgrep Community Edition (ADR-026), the same way locally and in any CI:
#   tools/semgrep.sh [sarif-file]    default build/semgrep/semgrep.sarif
# Rule sets from the Semgrep Registry: p/csharp (C# code), p/github-actions (workflows), p/secrets (committed keys).
# Fails on any finding. A false positive is silenced in the code with "// nosemgrep: <rule-id> - <reason>".
# Runs in the Docker image pinned in tools/semgrep-image/Dockerfile; no metrics, no login, no version check.
set -euo pipefail
cd "$(dirname "$0")/.."

image=${SEMGREP_IMAGE:-$(sed -n "s/^FROM //p" tools/semgrep-image/Dockerfile)}
[ -n "$image" ] || { echo "no FROM line in tools/semgrep-image/Dockerfile"; exit 1; }
command -v docker >/dev/null || { echo "docker not found (start Docker Desktop with WSL integration)"; exit 1; }

sarif=${1:-build/semgrep/semgrep.sarif}
case $sarif in
  /*|*..*) echo "sarif file must be a relative path inside the repository: $sarif"; exit 1 ;;
esac
mkdir -p "$(dirname "$sarif")"

docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -e SEMGREP_SEND_METRICS=off \
  -v "$PWD:/src" -w /src "$image" \
  semgrep scan --metrics off --disable-version-check --error \
    --config p/csharp --config p/github-actions --config p/secrets \
    --sarif-output "$sarif" --text
