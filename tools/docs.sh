#!/usr/bin/env bash
# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Baut die Doku-Seite nach build/docs/ (später GitHub Pages):
#   index.html               Startseite (docs/index.adoc)
#   guide/de, guide/en       Benutzeranleitung (docs/guide/*/index.adoc)
#   architecture/            arc42 mit C4-PlantUML (docs/arc42/index.adoc)
# Stil wie die App: docs/theme/docinfo.html (eigenes CSS, hell/dunkel nach System). Keine Web-Fonts, keine Icon-Fonts
# vom CDN, Diagramme lokal gerendert (PlantUML-Standardbibliothek): nichts geht an fremde Server.
# Läuft im offiziellen Docker-Image von Asciidoctor; dasselbe Image kann eine GitHub Action nutzen.
set -euo pipefail
cd "$(dirname "$0")/.."

# Image pinned by digest in tools/docs-image/Dockerfile (Dependabot keeps it up to date)
image=${ASCIIDOCTOR_IMAGE:-$(sed -n "s/^FROM //p" tools/docs-image/Dockerfile)}
[ -n "$image" ] || { echo "no FROM line in tools/docs-image/Dockerfile"; exit 1; }
command -v docker >/dev/null || { echo "docker nicht gefunden (Docker Desktop mit WSL-Integration starten)"; exit 1; }

rm -rf build/docs
mkdir -p build/docs/theme build/docs/guide
cp docs/theme/logo.png build/docs/theme/
cp -R docs/guide/images build/docs/guide/images

# Gemeinsame Attribute: eigenes CSS über docinfo, keine Google-Fonts, keine Font-Awesome-Icons
common='-a docinfo=shared -a docinfodir=/documents/docs/theme -a webfonts! -a icons! --failure-level WARN'
# shellcheck disable=SC2016  # $common wird im Container expandiert
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -e common="$common" -v "$PWD:/documents" -w /documents "$image" sh -ec '
  asciidoctor $common -D build/docs -o index.html docs/index.adoc
  asciidoctor $common -D build/docs/guide/de -o index.html docs/guide/de/index.adoc
  asciidoctor $common -D build/docs/guide/en -o index.html docs/guide/en/index.adoc
  asciidoctor $common -r asciidoctor-diagram -D build/docs/architecture -o index.html docs/arc42/index.adoc
'
# Zwischendateien von asciidoctor-diagram nicht mit ausliefern
rm -rf build/docs/architecture/.asciidoctor build/docs/architecture/images/.asciidoctor docs/arc42/.asciidoctor
echo "Fertig: $(pwd)/build/docs/index.html"
