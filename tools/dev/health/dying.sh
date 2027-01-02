#!/bin/bash
# Drives with the clearest signs of dying, and what Volt says about them; see dying.cs.txt. On a Linux server of GitHub, about ten minutes.
# Usage: dying.sh [folder with the repository of an older version, to see every verdict that has changed]
set -eu
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$here/../../.." && pwd)
[ -d /tmp/smart ] || git clone -q --depth 1 https://github.com/linuxhw/SMART /tmp/smart
run() { # repository, arguments for the program
  w=$(mktemp -d); cp "$here/dying.cs.txt" "$w/Program.cs"
  cat > "$w/dying.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>Volt.Tests</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><ServerGarbageCollector>true</ServerGarbageCollector></PropertyGroup><ItemGroup><ProjectReference Include="$1/src/Volt.Windows/Volt.Windows.csproj"/></ItemGroup></Project>
EOF
  dotnet build "$w/dying.csproj" -c Release -o "$w/out" -v q --nologo -p:EnableWindowsTargeting=true 2>&1 | grep -E ' error ' | sort -u | head -8 || true
  shift; timeout 15m dotnet "$w/out/Volt.Tests.dll" /tmp/smart "$@"
}
if [ -n "${1:-}" ]; then run "$(realpath "$1")" /tmp/before.txt > /dev/null; run "$repo" /tmp/now.txt /tmp/before.txt; else run "$repo" /tmp/now.txt; fi
