# Windows PowerShell is available before mise has installed any tools.
$ErrorActionPreference = 'Stop'

# A mise shim left by an earlier install only forwards commands.
$data = if ($env:MISE_DATA_DIR) { $env:MISE_DATA_DIR }
        elseif ($env:XDG_DATA_HOME) { Join-Path $env:XDG_DATA_HOME 'mise' }
        else { Join-Path $env:LOCALAPPDATA 'mise' }
$shims = if ($env:MISE_SHIMS_DIR) { $env:MISE_SHIMS_DIR } else { Join-Path $data 'shims' }
$shimPaths = @((Join-Path $shims 'pwsh.exe'))
if ($env:MISE_SYSTEM_SHIMS_DIR) {
    $shimPaths += Join-Path $env:MISE_SYSTEM_SHIMS_DIR 'pwsh.exe'
}
elseif ($env:MISE_SYSTEM_DATA_DIR) {
    $shimPaths += Join-Path $env:MISE_SYSTEM_DATA_DIR 'shims\pwsh.exe'
}
$pwsh = Get-Command pwsh.exe -CommandType Application -All -ErrorAction SilentlyContinue |
    Where-Object { $_.Source -notin $shimPaths } |
    Select-Object -First 1

if ($pwsh) {
    # Regression child processes also resolve pwsh from PATH.
    $env:PATH = "$(Split-Path -Parent $pwsh.Source);$env:PATH"
    & $pwsh.Source -NoProfile -NonInteractive @args
}
else {
    mise run managed-pwsh -- @args
}
exit $LASTEXITCODE
