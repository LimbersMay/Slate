# Compila Slate, la instala para este usuario y crea los accesos directos.
$ErrorActionPreference = 'Stop'
$destino = Join-Path $env:LOCALAPPDATA 'Programs\Slate'
$exe = Join-Path $destino 'Slate.exe'

if (Get-Process Slate -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) {
    throw 'Cierra Slate antes de instalar.'
}
dotnet publish $PSScriptRoot -c Release -o $destino --nologo -v q
if ($LASTEXITCODE) { throw 'No se pudo compilar.' }

$shell = New-Object -ComObject WScript.Shell
foreach ($carpeta in [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs')) {
    $acceso = $shell.CreateShortcut((Join-Path $carpeta 'Slate.lnk'))
    $acceso.TargetPath = $exe
    $acceso.WorkingDirectory = $destino
    $acceso.Save()
}
"Instalada en $destino"
