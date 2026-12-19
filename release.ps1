param([string]$Repository = "IndolentJ/CustomTitle")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$manifest = Get-Content CustomTitle.json -Raw | ConvertFrom-Json -AsHashtable
$version = ([xml](Get-Content CustomTitle.csproj -Raw)).Project.PropertyGroup.Version
if ($manifest.AssemblyVersion -ne "$version.0") { throw "Version mismatch" }
dotnet build CustomTitle.csproj -c Release -p:ContinuousIntegrationBuild=true -p:DebugType=None
if ($LASTEXITCODE) { throw "Build failed" }
dotnet run --project Tests/Checks.csproj -c Release
if ($LASTEXITCODE) { throw "Checks failed" }
$out = "bin/Release/net10.0-windows"
if ([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path "$out/CustomTitle.dll").Path).Version.ToString() -ne $manifest.AssemblyVersion) { throw "DLL version mismatch" }
$manifest.RepoUrl = "https://github.com/$Repository"
$tag = "v$version"
$url = "$($manifest.RepoUrl)/releases/download/$tag/CustomTitle.zip"
New-Item dist -ItemType Directory -Force | Out-Null
$manifest | ConvertTo-Json -Depth 10 | Set-Content dist/CustomTitle.json -Encoding utf8
Compress-Archive -LiteralPath "$out/CustomTitle.dll","$out/CustomTitle.deps.json","$out/CustomTitle.runtimeconfig.json","dist/CustomTitle.json","LICENSE","THIRD_PARTY.md" -DestinationPath dist/CustomTitle.zip -Force
$manifest.DownloadLinkInstall = $url
$manifest.DownloadLinkUpdate = $url
$manifest.DownloadLinkTesting = $url
$manifest.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$manifest.DownloadCount = 0
ConvertTo-Json -InputObject @($manifest) -Depth 10 | Set-Content dist/repo.json -Encoding utf8
if ($env:GITHUB_OUTPUT) { "tag=$tag" | Add-Content $env:GITHUB_OUTPUT }
