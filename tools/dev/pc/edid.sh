#!/bin/bash
# What Volt reads from the EDID of all monitors in github.com/linuxhw/EDID against edid-decode, see edid.cs.txt. On a Linux server of
# GitHub, about five minutes. Usage: edid.sh [-old]   (-old: the way of beta.40)
set -eu
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$here/../../.." && pwd); w=$(mktemp -d)
cp "$here/edid.cs.txt" "$w/Program.cs"
cat > "$w/edid.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>Volt.Tests</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><ServerGarbageCollector>true</ServerGarbageCollector>$([ "${1:-}" = -old ] && echo '<DefineConstants>OLD</DefineConstants>')</PropertyGroup>
<ItemGroup><ProjectReference Include="$repo/src/Volt.Windows/Volt.Windows.csproj"/></ItemGroup></Project>
EOF
dotnet build "$w/edid.csproj" -c Release -o "$w/out" -v q --nologo -p:EnableWindowsTargeting=true 2>&1 | grep -E ' error ' | sort -u | head -8 || true
[ -d /tmp/edid ] || git clone -q --depth 1 https://github.com/linuxhw/EDID /tmp/edid
timeout 15m dotnet "$w/out/Volt.Tests.dll" /tmp/edid
