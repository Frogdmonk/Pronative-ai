# Loads KEY=VALUE lines from .env into this PowerShell session.
# Run it with a leading dot so the variables stay in your session:
#   . .\scripts\load-env.ps1
$envFile = Join-Path (Split-Path $PSScriptRoot -Parent) '.env'
if (-not (Test-Path $envFile)) {
    Write-Error ".env not found. Run: Copy-Item .env.example .env"
    return
}

$names = @()
foreach ($line in Get-Content $envFile) {
    $trimmed = $line.Trim()
    if ($trimmed -eq '' -or $trimmed.StartsWith('#')) { continue }

    $separator = $trimmed.IndexOf('=')
    if ($separator -lt 1) { continue }

    $name = $trimmed.Substring(0, $separator).Trim()
    $value = $trimmed.Substring($separator + 1).Trim().Trim('"').Trim("'")
    [Environment]::SetEnvironmentVariable($name, $value, 'Process')
    $names += $name
}

# Print names only, never values.
Write-Host "Loaded from .env (names only): $($names -join ', ')"
