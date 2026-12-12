param([switch]$Online, [string]$Preview)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$model = Join-Path $PSScriptRoot '..\windows\LinkSettings.cs'
$tests = Join-Path $PSScriptRoot 'SettingsTests.cs'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('TinyHorizonTests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    $exe = Join-Path $scratch 'SettingsTests.exe'
    & $compiler /nologo /platform:x64 /reference:System.Web.Extensions.dll /out:$exe $model $tests
    if ($LASTEXITCODE -ne 0) { throw 'Settings tests failed to compile.' }
    & $exe $scratch
    if ($LASTEXITCODE -ne 0) { throw 'Settings tests failed.' }

    $app = Join-Path $PSScriptRoot '..\windows'
    $previewExe = Join-Path $scratch 'SettingsPreview.exe'
    $mediaReferences = & "$app\MediaReferences.ps1"
    $sources = @($model, "$app\SettingsForm.cs", "$app\Horizon.cs", "$app\Media.cs", "$app\WindowsMedia.cs", "$PSScriptRoot\SettingsPreview.cs")
    & $compiler /nologo /platform:x64 /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll /main:SettingsPreview "/win32icon:$app\link.ico" "/resource:$app\landscape.png,landscape.png" "/out:$previewExe" @mediaReferences @sources
    if ($LASTEXITCODE -ne 0) { throw 'Settings UI tests failed to compile.' }
    if (!$Preview) { $Preview = Join-Path $scratch 'settings.png' }
    $options = @($Preview)
    if ($Online) { $options += '--online' }
    & $previewExe @options
    if ($LASTEXITCODE -ne 0) { throw 'Settings UI tests failed.' }
} finally {
    Get-ChildItem -LiteralPath $scratch -File | Remove-Item
    Remove-Item -LiteralPath $scratch
}
