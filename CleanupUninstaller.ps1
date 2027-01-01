# Run from the embedded resource. Never enumerate other Inno Setup directories.
$ErrorActionPreference = 'Stop'
$folder = $env:CRG_UNINSTALL_FOLDER
if ($folder -notmatch '^is-[A-Za-z0-9]+-uninstall\.tmp$') { exit 1 }
$directory = Join-Path ([IO.Path]::GetTempPath()) $folder
$uninstaller = Join-Path $directory '_unins.tmp'
$marker = Join-Path $directory '_unins-done.tmp'
$process = Get-Process -Id ([int]$env:CRG_UNINSTALL_PID) -ErrorAction SilentlyContinue
if ($process -and !$process.WaitForExit(300000)) { exit 1 }

$removed = $false
for ($attempt = 0; $attempt -lt 30; $attempt++) {
    try {
        foreach ($path in @($directory, $marker)) {
            if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) { exit 1 }
        }
        if ([IO.FileInfo]::new($marker).Length -ne 0) { exit 1 }
        if (!$removed) {
            if ([IO.File]::GetAttributes($uninstaller) -band [IO.FileAttributes]::ReparsePoint) { exit 1 }
            $stream = [IO.File]::OpenRead($uninstaller)
            $sha = [Security.Cryptography.SHA256]::Create()
            try {
                $digest = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
                if ($digest -ne $env:CRG_UNINSTALL_HASH) { exit 1 }
            } finally {
                $sha.Dispose()
                $stream.Dispose()
            }
            [IO.File]::Delete($uninstaller)
            $removed = $true
        }
        [IO.File]::Delete($marker)
        [IO.Directory]::Delete($directory, $false)
        exit 0
    } catch [IO.IOException] {
        Start-Sleep -Milliseconds 200
    } catch [UnauthorizedAccessException] {
        Start-Sleep -Milliseconds 200
    }
}
