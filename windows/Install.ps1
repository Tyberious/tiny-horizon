param(
    [ValidatePattern('^([A-Fa-f0-9]{2}:){5}[A-Fa-f0-9]{2}$')][string]$SerialNumber,
    [ValidateRange(-90,90)][double]$Latitude,
    [ValidateRange(-180,180)][double]$Longitude,
    [switch]$StartAtLogin,
    [switch]$BuildOnly
)
$ErrorActionPreference='Stop'
if ($PSBoundParameters.ContainsKey('Latitude') -xor $PSBoundParameters.ContainsKey('Longitude')) {
    throw 'Supply both latitude and longitude or omit both to keep existing weather settings.'
}

$dir=Join-Path $env:LOCALAPPDATA 'ESP32LCD'
$exe=Join-Path $dir 'Horizon.exe'
$build=Join-Path $PSScriptRoot '..\build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$output=Join-Path $build 'Horizon.exe'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$mediaReferences = & "$PSScriptRoot\MediaReferences.ps1"
$files=@('Horizon.cs','SettingsForm.cs','LinkSettings.cs','Media.cs','WindowsMedia.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$icon=Join-Path $PSScriptRoot 'link.ico'
$banner=Join-Path $PSScriptRoot 'landscape.png'
& $compiler /nologo /optimize+ /platform:x64 /target:winexe /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll "/win32icon:$icon" "/resource:$banner,landscape.png" "/out:$output" @mediaReferences @files
if($LASTEXITCODE -ne 0) {throw 'Tiny Horizon Link failed to compile.'}
if($BuildOnly) { Get-Item -LiteralPath $output; return }

if(Get-Process -Name Horizon -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Exit the running Tiny Horizon Link tray app before installing.'
}
New-Item -ItemType Directory -Path $dir -Force | Out-Null
Copy-Item -LiteralPath $output -Destination $exe -Force
$launch=@{FilePath=$exe; WorkingDirectory=$dir; WindowStyle='Normal'}
$arguments=@()
if($SerialNumber) { $arguments+='--serial'; $arguments+=$SerialNumber }
if($PSBoundParameters.ContainsKey('Latitude')) {
    $culture=[Globalization.CultureInfo]::InvariantCulture
    $arguments+='--weather'
    $arguments+=$Latitude.ToString('0.########',$culture)
    $arguments+=$Longitude.ToString('0.########',$culture)
}
if($StartAtLogin) { $arguments+='--startup' }
if($arguments.Count -gt 0) { $launch.ArgumentList=$arguments }
else { $launch.ArgumentList='--settings' }
Start-Process @launch
