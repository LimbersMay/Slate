# Genera en dist\ el ejecutable que se descarga desde GitHub: un solo archivo que no necesita .NET instalado.
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content "$PSScriptRoot\Slate.csproj" -Raw)).Project.PropertyGroup.Version
$dist = Join-Path $PSScriptRoot 'dist'
$salida = Join-Path $PSScriptRoot 'obj\publicar'

dotnet publish $PSScriptRoot -c Release -r win-x64 --self-contained -o $salida --nologo -v q `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:RestoreSources=https://api.nuget.org/v3/index.json
if ($LASTEXITCODE) { throw 'No se pudo compilar.' }

New-Item -ItemType Directory -Force $dist | Out-Null
$nombre = "Slate-$version-win-x64.exe"
Copy-Item (Join-Path $salida 'Slate.exe') (Join-Path $dist $nombre) -Force
$suma = (Get-FileHash (Join-Path $dist $nombre) -Algorithm SHA256).Hash.ToLower()
"$suma  $nombre`n" | Set-Content (Join-Path $dist 'SHA256SUMS.txt') -NoNewline # Con saltos de Windows, sha256sum no lo lee.
"$nombre  $([math]::Round((Get-Item (Join-Path $dist $nombre)).Length / 1MB)) MB"
