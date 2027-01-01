[CmdletBinding()]
param(
    [switch] $CompileOnly,
    [string] $Iscc = "$PSScriptRoot\compiler\ISCC.exe"
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $sdkVersion = dotnet --version
    $compiler = "$env:ProgramFiles\dotnet\sdk\$sdkVersion\Roslyn\bincore\csc.dll"
    if (!(Test-Path -LiteralPath $compiler)) {
        throw 'Install the x64 .NET SDK in its default location.'
    }

    $assemblies = @(
        'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms',
        'System.Web.Extensions', 'System.Xaml', 'System.Xml', 'Microsoft.CSharp',
        'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework'
    )
    $references = $assemblies | ForEach-Object { "/r:$framework\$_.dll" }
    dotnet $compiler /nologo /nostdlib /target:winexe /platform:x64 /optimize /win32icon:app.ico `
        /resource:Main.xaml,Main.xaml /resource:CleanupUninstaller.ps1,CleanupUninstaller.ps1 /out:payload\CodexRuntimeGuard.exe @references App.cs UninstallSupport.cs
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
    if ($CompileOnly) { return }

    if (!(Test-Path -LiteralPath $Iscc -PathType Leaf)) {
        throw 'Specify the Inno Setup compiler with -Iscc.'
    }
    if (!(Test-Path -LiteralPath 'payload\runtime\python.exe')) {
        throw 'Missing payload\runtime. See README.md for build prerequisites.'
    }
    & .\payload\runtime\python.exe -B prepare_runtime.py
    if ($LASTEXITCODE) { throw 'Runtime preparation failed.' }
    & $Iscc /Q setup.iss
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    Get-FileHash -LiteralPath 'out\CodexRuntimeGuard_Setup.exe' -Algorithm SHA256
}
finally {
    Pop-Location
}
