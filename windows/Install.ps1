param(
    [Parameter(Mandatory)][ValidatePattern('^([A-Fa-f0-9]{2}:){5}[A-Fa-f0-9]{2}$')][string]$SerialNumber,
    [ValidateRange(-90,90)][double]$Latitude,
    [ValidateRange(-180,180)][double]$Longitude,
    [switch]$StartAtLogin
)
$ErrorActionPreference='Stop'
if ($PSBoundParameters.ContainsKey('Latitude') -xor $PSBoundParameters.ContainsKey('Longitude')) {
    throw 'Supply both latitude and longitude or omit both to skip weather.'
}
$dir=Join-Path $env:LOCALAPPDATA 'ESP32LCD'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$exe=Join-Path $dir 'Horizon.exe'
$src=Join-Path $PSScriptRoot 'Horizon.cs'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /optimize+ /platform:x64 /target:winexe /reference:System.Web.Extensions.dll /out:$exe $src
if($LASTEXITCODE -ne 0) {throw 'Compilation failed. Exit the old tray app before reinstalling.'}
$SerialNumber | Set-Content -LiteralPath (Join-Path $dir 'device.txt') -Encoding ascii
$location=Join-Path $dir 'location.txt'
if ($PSBoundParameters.ContainsKey('Latitude')) {
    $culture=[Globalization.CultureInfo]::InvariantCulture
    @($Latitude.ToString($culture),$Longitude.ToString($culture)) | Set-Content -LiteralPath $location -Encoding ascii
} else {
    Set-Content -LiteralPath $location -Value '' -Encoding ascii
}
if ($StartAtLogin) {
    $startup=[Environment]::GetFolderPath('Startup')
    $shortcut=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $startup 'Horizon ESP32LCD.lnk'))
    $shortcut.TargetPath=$exe
    $shortcut.WorkingDirectory=$dir
    $shortcut.Description='Send PC stats and clock to Tiny Horizon over USB'
    $shortcut.Save()
}
Start-Process -FilePath $exe -WorkingDirectory $dir -WindowStyle Hidden
Start-Sleep -Seconds 5
Get-Process -Name Horizon | Select-Object Id,Path
if (Test-Path (Join-Path $dir 'status.txt')) { Get-Content -LiteralPath (Join-Path $dir 'status.txt') }
