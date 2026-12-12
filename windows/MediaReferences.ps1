# Compile against the WinRT metadata shipped with Windows. No SDK or NuGet required.
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
foreach ($path in @("$metadata\Windows.Foundation.winmd", "$metadata\Windows.Media.winmd",
                    "$framework\System.Runtime.dll", "$framework\System.Runtime.InteropServices.WindowsRuntime.dll")) {
    if (!(Test-Path -LiteralPath $path)) {
        throw 'Building Tiny Horizon Link requires 64-bit Windows 10 1809 or later with .NET Framework 4.8.'
    }
    "/reference:$path"
}
