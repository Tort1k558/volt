# Do the commands Volt offers for the caches of developers name the right folder, and do they really free it?
# Installs a few packages and CLEARS THE CACHES, so it runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Library)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This clears caches and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-caches'; New-Item -ItemType Directory "$work\p", "$work\w" -Force | Out-Null
$management = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'Include="System\.Management" Version="([^"]+)"').Matches[0].Groups[1].Value
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><PackageReference Include=`"System.Management`" Version=`"$management`"/></ItemGroup></Project>" | Set-Content "$work\p\c.csproj" -Encoding utf8
'if (args.Length > 0) { Console.WriteLine(Volt.Windows.Space.FolderMover.Obstacle(args[0])); return; } foreach (var (n, p, c) in Volt.Windows.Space.SpaceAdvisor.DeveloperCaches()) Console.WriteLine($"{n}|{p}|{c}");' | Set-Content "$work\p\Program.cs" -Encoding utf8
$b = dotnet build "$work\p\c.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 5 | ForEach-Object Line; exit 1 }
$known = @{}; & (Get-ChildItem "$work\p\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName | ForEach-Object { $x = $_ -split '\|'; $known[$x[0]] = @($x[1], $x[2]) }
Set-Location "$work\w"; $env:COREPACK_ENABLE_DOWNLOAD_PROMPT = '0'
foreach ($k in 'npm_config_cache', 'YARN_CACHE_FOLDER', 'PIP_CACHE_DIR', 'PIP_NO_CACHE_DIR', 'UV_CACHE_DIR', 'NUGET_PACKAGES', 'GOPATH', 'GOMODCACHE') { if (Test-Path "Env:$k") { "server sets $k=$((Get-Item "Env:$k").Value)"; Remove-Item "Env:$k" } }
$env:npm_config_cache = "$env:LOCALAPPDATA\npm-cache" # the server has moved it
python -m pip install --quiet uv 2>&1 | Out-Null
npm install -g pnpm@9 yarn@1 --silent 2>&1 | Out-Null
'{"name":"x","version":"1.0.0"}' | Set-Content package.json -Encoding ascii
function Size($p) { if (Test-Path $p) { [Math]::Round(((Get-ChildItem $p -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum) / 1MB, 1) } else { 0 } }
$tools = @(
    @('npm', { npm config get cache }, { npm install typescript lodash --silent }),
    @('Yarn', { yarn cache dir }, { yarn add typescript lodash --silent }),
    @('pnpm', { pnpm store path }, { New-Item -ItemType Directory pn -Force | Out-Null; Push-Location pn; '{"name":"y"}' | Set-Content package.json -Encoding ascii; pnpm add typescript lodash; Pop-Location; cmd /c rmdir /s /q pn }),
    @('pip', { python -m pip cache dir }, { python -m pip install --quiet --target p1 numpy pandas }),
    @('uv', { uv cache dir }, { uv pip install --python (Get-Command python).Source --target u1 numpy pandas }),
    @('Go', { go env GOMODCACHE }, { 'module x' | Set-Content go.mod -Encoding ascii; go get golang.org/x/tools@v0.24.0 }),
    @('NuGet', { ((dotnet nuget locals global-packages --list) -split ': ', 2)[1] }, { }))
foreach ($x in $tools) {
    $name = $x[0]; $path, $command = $known[$name]
    $made = & $x[2] 2>&1 | Select-Object -Last 3
    $own = "$(& $x[1] 2>$null | Select-Object -Last 1)".Trim().TrimEnd('\')
    $before = Size $path
    $said = "$(cmd /c "$command 2>&1" | Select-Object -Last 2)"; $code = $LASTEXITCODE; $after = Size $path
    $right = $own.StartsWith($path, [StringComparison]::OrdinalIgnoreCase); $freed = $before -gt 5 -and $after -lt $before * 0.1
    "$(if ($right -and $freed) { 'ok   ' } else { 'WRONG' }) ${name}: $before -> $after MB by '$command' (exit $code)$(if (-not $right) { "; the tool says $own, Volt $path" })$(if (-not $freed) { "; said: $said; filling said: $made" })"
}
# A real folder of Hugging Face: is it known beforehand that it cannot be moved?
python -m pip install --quiet huggingface_hub 2>&1 | Out-Null
$env:HF_HUB_CACHE = "$work\hub"; $env:PYTHONIOENCODING = 'utf-8'
python -c "from huggingface_hub import snapshot_download; snapshot_download('hf-internal-testing/tiny-random-bert')" 2>&1 | Out-Null
$links = @(Get-ChildItem "$work\hub" -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count
$said = & (Get-ChildItem "$work\p\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName "$work\hub"
"$(if ($links -gt 0 -and $said -eq 'links') { 'ok   ' } else { 'WRONG' }) Hugging Face: $links links, Volt says '$said'"
