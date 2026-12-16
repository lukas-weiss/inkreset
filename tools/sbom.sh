#!/usr/bin/env bash
# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Creates the SBOM (CycloneDX 1.7, JSON) of InkReset.exe and InkResetProbe.exe and checks that it is complete (ADR-025).
#   tools/sbom.sh [version] [output file]
#   defaults: $INKRESET_VERSION or 0.0.0-dev, build/sbom/InkReset.cdx.json; $INKRESET_RUNTIME overrides the runtime version
# The packages come from CycloneDX for .NET (local dotnet tool, .config/dotnet-tools.json), read from the GUI project
# and its project references: they hold every package of both executables (InkResetProbe uses a subset of the modules).
# Not in any lock file, so added from a metadata template as parts of InkReset: the bundled .NET runtime (version of the
# runtime pack this SDK publishes with, as in build.sh), the model data of epson_print_conf and the D4 code ported from
# epson-usb (see THIRD-PARTY-NOTICES.txt). Fails if a package from the lock files of the two executables is missing.
# Runs under WSL/Linux and in Git Bash; restores locked against the lock files when CI=true (Directory.Build.props).
set -euo pipefail
cd "$(dirname "$0")/.."

version=${1:-${INKRESET_VERSION:-0.0.0-dev}}
out=${2:-build/sbom/InkReset.cdx.json}
out_dir=$(dirname "$out")
mkdir -p "$out_dir"

# INKRESET_RUNTIME: the release passes the runtime version of the job that built the executables
runtime=${INKRESET_RUNTIME:-$(dotnet msbuild src/InkReset -getProperty:BundledNETCoreAppPackageVersion | tr -d '\r')}
[ -n "$runtime" ] || { echo "no BundledNETCoreAppPackageVersion from the SDK"; exit 1; }
models_sha=$(sha256sum src/InkReset.Printers/Models/epson_print_conf.json | cut -d' ' -f1)

# Relative path: Git Bash would have to translate an absolute /tmp path for dotnet.exe
template="$out_dir/sbom-metadata.xml"
trap 'rm -f "$template"' EXIT
cat > "$template" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<bom xmlns="http://cyclonedx.org/schema/bom/1.7" version="1">
  <metadata>
    <component type="application">
      <name>InkReset</name>
      <version>0.0.0</version>
      <licenses><license><id>EUPL-1.2</id></license></licenses>
      <externalReferences>
        <reference type="vcs"><url>https://github.com/lukas-weiss/inkreset</url></reference>
      </externalReferences>
      <components>
        <component type="framework">
          <name>Microsoft.NETCore.App.Runtime.win-x64</name>
          <version>$runtime</version>
          <description>.NET runtime bundled into the self-contained executables</description>
          <licenses><license><id>MIT</id></license></licenses>
          <purl>pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@$runtime</purl>
        </component>
        <component type="data">
          <name>epson_print_conf model data</name>
          <description>Model table of epson_print_conf by Ircama, embedded as data</description>
          <hashes><hash alg="SHA-256">$models_sha</hash></hashes>
          <licenses><license><id>EUPL-1.2</id></license></licenses>
          <externalReferences>
            <reference type="vcs"><url>https://github.com/Ircama/epson_print_conf</url></reference>
          </externalReferences>
        </component>
        <component type="library">
          <name>epson-usb</name>
          <version>0.1.2</version>
          <description>D4 code ported to C# (src/InkReset.Transport/UsbWinUsb.cs)</description>
          <licenses><license><id>MIT</id></license></licenses>
          <purl>pkg:pypi/epson-usb@0.1.2</purl>
        </component>
      </components>
    </component>
  </metadata>
</bom>
EOF

dotnet tool restore
dotnet dotnet-CycloneDX src/InkReset/InkReset.csproj --recursive --runtime win-x64 --configuration Release \
  --output-format Json --set-name InkReset --set-version "$version" --import-metadata-path "$template" \
  --output "$out_dir" --filename "$(basename "$out")"

# Every package from the lock files of the two executables must be in the SBOM. NuGet writes each package as
# a line `      "Name": {` followed by its `"resolved": "version"`; project references have no "resolved".
packages=$(awk '/^      "[^"]+": \{\r?$/ { name = $1; gsub(/[":]/, "", name) }
                /"resolved":/ { v = $2; gsub(/[",\r]/, "", v); print name, v }' \
             src/InkReset/packages.lock.json src/InkReset.Probe/packages.lock.json | sort -u)
# An empty list would make the check pass without checking anything (e.g. if NuGet changes the lock file layout)
[ -n "$packages" ] || { echo "no packages read from the lock files: has their layout changed?"; exit 1; }
missing=0
while read -r name pkg_version; do
  if ! grep -qF "\"pkg:nuget/$name@$pkg_version\"" "$out"; then
    echo "missing in the SBOM: $name $pkg_version"
    missing=1
  fi
done <<< "$packages"
grep -qF "\"pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@$runtime\"" "$out" || { echo "missing in the SBOM: .NET runtime $runtime"; missing=1; }
[ "$missing" = 0 ] || exit 1
echo "SBOM: $out (InkReset $version, .NET runtime $runtime, $(wc -l <<< "$packages") packages checked)"
