param([switch]$Live)
$ErrorActionPreference='Stop'
$app=Join-Path $PSScriptRoot '..\windows'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$mediaReferences=& "$app\MediaReferences.ps1"
$sources=@("$app\Horizon.cs","$app\SettingsForm.cs","$app\LinkSettings.cs","$app\Media.cs",
           "$app\WindowsMedia.cs","$PSScriptRoot\MediaProbe.cs","$PSScriptRoot\MediaTests.cs")
$exe=Join-Path ([IO.Path]::GetTempPath()) ('TinyHorizonMediaTests-'+[Guid]::NewGuid().ToString('N')+'.exe')
try {
    & $compiler /nologo /platform:x64 /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll /main:MediaTests "/out:$exe" @mediaReferences @sources
    if($LASTEXITCODE -ne 0) {throw 'Media tests failed to compile.'}
    if($Live) { & $exe --live } else { & $exe }
    if($LASTEXITCODE -ne 0) {throw 'Media tests failed.'}
} finally {
    if(Test-Path -LiteralPath $exe) {Remove-Item -LiteralPath $exe}
}
