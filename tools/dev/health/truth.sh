#!/bin/bash
# Volt's judgement of 285,000 real drives against their own word, see truth.cs.txt. On a Linux server of GitHub, about five minutes.
# Usage: truth.sh [-old]   (-old: the code of a version without DiskDetails.HoursOf)
set -eu
here=$(cd "$(dirname "$0")" && pwd); repo=${REPO:-$(cd "$here/../../.." && pwd)}; w=$(mktemp -d)
cp "$here/truth.cs.txt" "$w/Program.cs"
cat > "$w/truth.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>Volt.Tests</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><ServerGarbageCollector>true</ServerGarbageCollector>$([ "${1:-}" = -old ] && echo '<DefineConstants>OLD</DefineConstants>')</PropertyGroup>
<ItemGroup><ProjectReference Include="$repo/src/Volt.Windows/Volt.Windows.csproj"/></ItemGroup></Project>
EOF
dotnet build "$w/truth.csproj" -c Release -o "$w/out" -v q --nologo -p:EnableWindowsTargeting=true 2>&1 | grep -E ' error ' | sort -u | head -8 || true
[ -d /tmp/smart ] || git clone -q --depth 1 https://github.com/linuxhw/SMART /tmp/smart
timeout 15m dotnet "$w/out/Volt.Tests.dll" /tmp/smart
