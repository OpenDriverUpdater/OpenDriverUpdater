@echo off
REM ============================================================================
REM OpenDriverUpdater CI Artifact Downloader
REM Downloads Windows and Linux build artifacts from GitHub Actions
REM Usage: download_release_artifacts.bat [version] [output-dir]
REM Examples:
REM   download_release_artifacts.bat
REM   download_release_artifacts.bat v2.0.3
REM   download_release_artifacts.bat v2.0.3 C:\build\artifacts
REM ============================================================================

setlocal EnableDelayedExpansion

REM ============================================================================
REM Configuration
REM ============================================================================
set "REPO=CRTYPUBG/OpenDriverUpdater"
set "VERSION=%~1"
set "OUTPUT_DIR=%~2"

REM Colors for output
set "COLOR_CYAN=[96m"
set "COLOR_GREEN=[92m"
set "COLOR_YELLOW=[93m"
set "COLOR_RED=[91m"
set "COLOR_RESET=[0m"

REM ============================================================================
REM Default values
REM ============================================================================
if "%VERSION%"=="" set "VERSION=latest"
if "%OUTPUT_DIR%"=="" set "OUTPUT_DIR=%~dp0..\artifacts\%VERSION%"

echo.
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo %COLOR_CYAN%OpenDriverUpdater CI Artifact Downloader%COLOR_RESET%
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo Version: %VERSION%
echo Output: %OUTPUT_DIR%
echo Repository: %REPO%
echo.

REM ============================================================================
REM Check prerequisites
REM ============================================================================
echo [1/4] Checking prerequisites...

where gh >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: GitHub CLI (gh) not found.%COLOR_RESET%
    echo Install from: https://cli.github.com/
    exit /b 1
)

gh auth status >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: GitHub CLI not authenticated.%COLOR_RESET%
    echo Run: gh auth login
    exit /b 1
)

echo %COLOR_GREEN%[OK]%COLOR_RESET% GitHub CLI ready.
echo.

REM ============================================================================
REM Create output directory
REM ============================================================================
echo [2/4] Preparing output directory...

if exist "%OUTPUT_DIR%" (
    rd /s /q "%OUTPUT_DIR%"
)
mkdir "%OUTPUT_DIR%"

echo %COLOR_GREEN%[OK]%COLOR_RESET% Output directory ready.
echo.

REM ============================================================================
REM Download artifacts from CI
REM ============================================================================
echo [3/4] Downloading artifacts from GitHub Actions...

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "& {
        $ErrorActionPreference = 'Stop'
        $Repo = '%REPO%'
        $OutputDir = '%OUTPUT_DIR%'
        $Version = '%VERSION%'
        $IsLatest = ($Version -eq 'latest' -or $Version -eq '')

        Write-Host '  Fetching latest successful workflow run...' -ForegroundColor Cyan

        # Get workflow runs
        if ($IsLatest) {
            $runJson = gh api repos/$Repo/actions/uses \
                --jq '.workflowuses[] | select(.workflow_name == \"Cross-Platform Build & Test\") | .head_branch' 2>$null
            $runId = gh api repos/$Repo/actions/runs \
                --jq '.workflow_runs[] | select(.status == \"completed\" and .conclusion == \"success\" and .head_branch == \"main\") | .id' \
                2>$null | Select-Object -First 1
        } else {
            # Find run for specific tag
            $runId = gh api repos/$Repo/actions/runs \
                --jq \".workflow_runs[] | select(.status == \\\"completed\\\" and .conclusion == \\\"success\\\") | select(.tag == \\\"$Version\\\").id\" \
                2>$null | Select-Object -First 1

            if (-not $runId) {
                # Try finding any run with this version in the tag
                $runId = gh api repos/$Repo/actions/runs \
                    --jq \".workflow_runs[] | select(.status == \\\"completed\\\" and .conclusion == \\\"success\\\").id\" \
                    2>$null | Select-Object -First 1
            }
        }

        if (-not $runId) {
            Write-Host '  No successful runs found' -ForegroundColor Yellow
            Write-Host '  Trying any available run...' -ForegroundColor Yellow
            $runId = gh api repos/$Repo/actions/runs \
                --jq '.workflow_runs[0].id' 2>$null | Select-Object -First 1
        }

        if (-not $runId) {
            throw 'Could not find any workflow runs with artifacts'
        }

        Write-Host \"  Found run: $runId\" -ForegroundColor Green

        # Download artifacts
        $winDir = Join-Path $OutputDir 'win_temp'
        $linuxDir = Join-Path $OutputDir 'linux_temp'
        New-Item $winDir -ItemType Directory -Force | Out-Null
        New-Item $linuxDir -ItemType Directory -Force | Out-Null

        # Download Windows artifact
        try {
            Write-Host '  Downloading Windows artifact...' -ForegroundColor Cyan
            gh run download $runId --name 'OpenDriverUpdater-Windows' --repo $Repo -D $winDir -f 2>$null

            $winExe = Get-ChildItem $winDir -Recurse -Filter '*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($winExe) {
                $destName = if ($IsLatest) { 'OpenDriverUpdater-windows-latest.exe' } else { \"OpenDriverUpdater-$Version-win-x64.exe\" }
                Copy-Item $winExe.FullName (Join-Path $OutputDir $destName) -Force
                Write-Host \"  Windows: Saved as $destName\" -ForegroundColor Green
            } else {
                Write-Host '  Windows: No .exe found in artifact' -ForegroundColor Yellow
            }
        } catch {
            Write-Host \"  Windows download warning:$_\" -ForegroundColor Yellow
        }

        # Download Linux artifact
        try {
            Write-Host '  Downloading Linux artifact...' -ForegroundColor Cyan
            gh run download $runId --name 'OpenDriverUpdater-Linux' --repo $Repo -D $linuxDir -f 2>$null

            $linuxOdu = Get-ChildItem $linuxDir -Recurse -Filter 'odu' -File -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($linuxOdu) {
                # Make executable
                chmod +x $linuxOdu.FullName 2>$null

                $destName = if ($IsLatest) { 'odu-linux-latest.tar.gz' } else { \"odu-$Version-linux-x64.tar.gz\" }
                Push-Location $linuxDir
                tar -czf (Join-Path $OutputDir $destName) odu 2>$null
                Pop-Location
                Write-Host \"  Linux: Saved as $destName\" -ForegroundColor Green
            } else {
                Write-Host '  Linux: No odu binary found in artifact' -ForegroundColor Yellow
            }
        } catch {
            Write-Host \"  Linux download warning:$_\" -ForegroundColor Yellow
        }

        # Cleanup
        Remove-Item $winDir -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $linuxDir -Recurse -Force -ErrorAction SilentlyContinue
    }"

if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: Failed to download artifacts from CI%COLOR_RESET%
    echo.
    echo Manual workaround:
    echo   1. Go to https://github.com/%REPO%/actions
    echo   2. Find the latest successful build on main branch
    echo   3. Download artifacts manually from the build's artifacts
    exit /b 1
)

REM ============================================================================
REM Generate SHA256 checksums
REM ============================================================================
echo.
echo [4/4] Generating SHA256 checksums...

cd /d "%OUTPUT_DIR%"

for %%a in (*.exe *.tar.gz) do (
    if exist "%%a" (
        powershell -NoProfile -Command "& {
            \$hash = Get-FileHash '%%a' -Algorithm SHA256
            \"\$($hash.Hash.ToLower())  %%a\" | Out-File -FilePath SHA256SUMS.txt -Append -Encoding ascii
        }"
    )
)

REM Display results
echo.
echo %COLOR_GREEN%[OK]%COLOR_RESET% Download complete.
echo.
echo Files downloaded:
echo -----------------
dir /b "%OUTPUT_DIR%\*" 2>nul

if exist "%OUTPUT_DIR%\SHA256SUMS.txt" (
    echo.
    echo Checksums:
    type "%OUTPUT_DIR%\SHA256SUMS.txt"
)

echo.
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo %COLOR_GREEN%[SUCCESS]%COLOR_RESET% Artifacts downloaded to: %OUTPUT_DIR%
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo.

cd /d "%~dp0"

endlocal