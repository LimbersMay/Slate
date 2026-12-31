# Compila Slate, la instala para este usuario y crea los accesos directos.
$ErrorActionPreference = 'Stop'
$destino = Join-Path $env:LOCALAPPDATA 'Programs\Slate'
$exe = Join-Path $destino 'Slate.exe'

if (Get-Process Slate -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) {
    throw 'Cierra Slate antes de instalar.'
}
dotnet publish $PSScriptRoot -c Release -o $destino --nologo -v q
if ($LASTEXITCODE) { throw 'No se pudo compilar.' }

# Windows guarda el icono de cada ruta y no lo renueva; con un nombre por versión del icono, siempre muestra el actual.
$icono = Join-Path $destino "slate-$((Get-FileHash "$PSScriptRoot\icono.ico").Hash.Substring(0, 8)).ico"
Get-ChildItem $destino -Filter 'slate-*.ico' | Where-Object FullName -ne $icono | Remove-Item
Copy-Item "$PSScriptRoot\icono.ico" $icono

$shell = New-Object -ComObject WScript.Shell
foreach ($carpeta in [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs')) {
    $acceso = $shell.CreateShortcut((Join-Path $carpeta 'Slate.lnk'))
    $acceso.TargetPath = $exe
    $acceso.WorkingDirectory = $destino
    $acceso.IconLocation = "$icono,0"
    $acceso.Save()
}
"Instalada en $destino"
