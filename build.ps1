[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 (x64) for Windows.' }
    $arguments = @(
        '/nologo', '/platform:x64', '/optimize+', '/warn:4', '/codepage:65001',
        '/win32manifest:assets\app.manifest', '/win32icon:assets\SoundScout.ico',
        '/resource:src\MainWindow.xaml,MainWindow.xaml',
        '/resource:assets\SoundScout.png,SoundScout.png',
        '/reference:System.dll', '/reference:System.Core.dll',
        '/reference:System.Drawing.dll', '/reference:System.Xaml.dll',
        '/reference:System.Xml.dll',
        "/reference:$framework\WPF\PresentationFramework.dll",
        "/reference:$framework\WPF\WindowsBase.dll",
        "/reference:$framework\WPF\PresentationCore.dll",
        "/reference:$framework\WPF\UIAutomationTypes.dll",
        'src\CoreAudio.cs','src\Levels.cs','src\Program.cs','src\SessionRow.cs','src\Watch.cs'
    )
    New-Item -ItemType Directory -Path 'bin' -Force | Out-Null
    if ($Test) {
        & $compiler '/target:exe' '/out:bin\SoundScout.Tests.exe' '/main:SoundScout.Tests' @arguments 'tests\Tests.cs'
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        & '.\bin\SoundScout.Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    } else {
        & $compiler '/target:winexe' '/out:bin\SoundScout.exe' @arguments
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
        Get-Item -LiteralPath 'bin\SoundScout.exe' | Select-Object FullName,Length
    }
} finally {
    Pop-Location
}
