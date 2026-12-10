#!/usr/bin/env bash
# Baut die Architekturdoku (docs/arc42, AsciiDoc mit C4-PlantUML) als HTML nach build/docs/.
# Läuft im offiziellen Docker-Image von Asciidoctor (mit asciidoctor-diagram, PlantUML und Java);
# dasselbe Image kann später eine GitHub Action für GitHub Pages nutzen. Diagramme werden lokal gerendert,
# nichts geht an fremde Server (PlantUML-Standardbibliothek statt !include aus dem Netz).
set -euo pipefail
cd "$(dirname "$0")/.."

image=${ASCIIDOCTOR_IMAGE:-asciidoctor/docker-asciidoctor:1}
command -v docker >/dev/null || { echo "docker nicht gefunden (Docker Desktop mit WSL-Integration starten)"; exit 1; }

rm -rf build/docs
mkdir -p build/docs
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD:/documents" -w /documents "$image" \
  asciidoctor -r asciidoctor-diagram --failure-level WARN -D build/docs -o index.html docs/arc42/index.adoc
# Zwischendateien von asciidoctor-diagram nicht mit ausliefern
rm -rf build/docs/images/.asciidoctor docs/arc42/.asciidoctor
echo "Fertig: $(pwd)/build/docs/index.html"
