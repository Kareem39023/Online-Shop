$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $root '.dotnet-home'

dotnet restore (Join-Path $root 'MyForm\MyForm.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet restore (Join-Path $root 'TechHub.LocalMailProxy\TechHub.LocalMailProxy.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet build (Join-Path $root 'TechHub.LocalMailProxy\TechHub.LocalMailProxy.csproj') -c Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet build (Join-Path $root 'MyForm\MyForm.csproj') -c Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$proxyOutput = Join-Path $root 'TechHub.LocalMailProxy\bin\Release\net8.0-windows'
$appOutput = Join-Path $root 'MyForm\bin\Release\net8.0-windows'
$bundledProxy = Join-Path $appOutput 'LocalMailProxy'
New-Item -ItemType Directory -Path $bundledProxy -Force | Out-Null
Copy-Item -Path (Join-Path $proxyOutput '*') -Destination $bundledProxy -Recurse -Force
Write-Output "Build complete. Launch: $appOutput\MyForm.exe"
