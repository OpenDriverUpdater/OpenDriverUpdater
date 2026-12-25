@echo off
REM ============================================================================
REM OpenDriverUpdater v2.0.3 Release Automation Script
REM Creates GitHub release and uploads Windows/Linux build artifacts
REM ============================================================================
REM Prerequisites:
REM   - GitHub CLI (gh) installed and authenticated: gh auth login
REM   - Git for Windows installed
REM   - .NET 11 SDK (for building if needed)
REM ============================================================================

setlocal EnableDelayedExpansion

REM ============================================================================
REM Configuration
REM ============================================================================
set "REPO=CRTYPUBG/OpenDriverUpdater"
set "VERSION=v2.0.3"
set "SCRIPT_DIR=%~dp0"
set "PROJECT_ROOT=%SCRIPT_DIR%.."
set "RELEASE_DIR=%PROJECT_ROOT%\release_%VERSION%"

REM Colors for output (using Windows ANSI sequences)
set "COLOR_CYAN=[96m"
set "COLOR_GREEN=[92m"
set "COLOR_YELLOW=[93m"
set "COLOR_RED=[91m"
set "COLOR_RESET=[0m"

REM ============================================================================
REM Main Script
REM ============================================================================
echo.
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo %COLOR_CYAN%OpenDriverUpdater v%VERSION% Release Automation%COLOR_RESET%
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo.

REM Change to project root
cd /d "%PROJECT_ROOT%"

REM ============================================================================
REM Step 1: Check prerequisites
REM ============================================================================
echo [1/6] Checking prerequisites...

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

where git >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: git not found.%COLOR_RESET%
    exit /b 1
)

where powershell >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: PowerShell not found.%COLOR_RESET%
    exit /b 1
)

echo %COLOR_GREEN%[OK]%COLOR_RESET% All prerequisites satisfied.
echo.

REM ============================================================================
REM Step 2: Get the latest build artifacts from CI
REM ============================================================================
echo [2/6] Downloading build artifacts from GitHub Actions CI...

REM Create release directory
if exist "%RELEASE_DIR%" (
    rd /s /q "%RELEASE_DIR%"
)
mkdir "%RELEASE_DIR%"

REM Use PowerShell to download artifacts with better error handling
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "& {
        $ErrorActionPreference = 'Stop'
        $Repo = '%REPO%'
        $OutputDir = '%RELEASE_DIR%'

        Write-Host '  Fetching latest successful workflow run...' -ForegroundColor Cyan

        # Get workflow runs
        $runs = gh api repos/$Repo/actions/uses \
            --jq '.workflowuses[].id' 2>$null

        # Alternative: get latest run
        $runId = gh api repos/$Repo/actions/runs \
            --jq '.workflow_runs[] | select(.status == \"completed\" and .conclusion == \"success\") | .id' \
            2>$null | Select-Object -First 1

        if (-not $runId) {
            Write-Host '  No successful runs found on main branch' -ForegroundColor Yellow
            Write-Host '  Trying to download from any recent successful run...' -ForegroundColor Yellow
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

        # Try to download Windows artifact
        try {
            Write-Host '  Downloading Windows artifact...' -ForegroundColor Cyan
            gh run download $runId --name 'OpenDriverUpdater-Windows' --repo $Repo -D $winDir -f 2>$null
            $winExe = Get-ChildItem $winDir -Recurse -Filter '*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($winExe) {
                $dest = Join-Path $OutputDir 'OpenDriverUpdater-v2.0.3-win-x64.exe'
                Copy-Item $winExe.FullName $dest -Force
                Write-Host '  Windows: Downloaded successfully' -ForegroundColor Green
            } else {
                Write-Host '  Windows: No .exe found in artifact' -ForegroundColor Yellow
            }
        } catch {
            Write-Host \"  Windows download warning:$_\" -ForegroundColor Yellow
        }

        # Try to download Linux artifact
        try {
            Write-Host '  Downloading Linux artifact...' -ForegroundColor Cyan
            gh run download $runId --name 'OpenDriverUpdater-Linux' --repo $Repo -D $linuxDir -f 2>$null
            $linuxOdu = Get-ChildItem $linuxDir -Recurse -Filter 'odu' -File -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($linuxOdu) {
                # Create tar.gz
                Push-Location $linuxDir
                tar -czf (Join-Path $OutputDir 'odu-v2.0.3-linux-x64.tar.gz') odu 2>$null
                Pop-Location
                Write-Host '  Linux: Downloaded and packaged successfully' -ForegroundColor Green
            } else {
                Write-Host '  Linux: No odu binary found in artifact' -ForegroundColor Yellow
            }
        } catch {
            Write-Host \"  Linux download warning:$_\" -ForegroundColor Yellow
        }

        # Cleanup
        Remove-Item $winDir -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $linuxDir -Recurse -Force -ErrorAction SilentlyContinue

        # Check if we got artifacts
        if (-not (Test-Path (Join-Path $OutputDir 'OpenDriverUpdater-v2.0.3-win-x64.exe'))) {
            throw 'Failed to download Windows artifact'
        }
        if (-not (Test-Path (Join-Path $OutputDir 'odu-v2.0.3-linux-x64.tar.gz'))) {
            throw 'Failed to download Linux artifact'
        }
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

echo %COLOR_GREEN%[OK]%COLOR_RESET% Artifacts downloaded successfully.
echo.

REM ============================================================================
REM Step 3: Verify artifacts
REM ============================================================================
echo [3/6] Verifying artifacts...

if not exist "%RELEASE_DIR%\OpenDriverUpdater-v2.0.3-win-x64.exe" (
    echo %COLOR_RED%ERROR: Windows executable not found!%COLOR_RESET%
    exit /b 1
)

if not exist "%RELEASE_DIR%\odu-v2.0.3-linux-x64.tar.gz" (
    echo %COLOR_RED%ERROR: Linux tar.gz not found!%COLOR_RESET%
    exit /b 1
)

echo %COLOR_GREEN%[OK]%COLOR_RESET% All artifacts present.
echo.

REM ============================================================================
REM Step 4: Generate SHA256 checksums
REM ============================================================================
echo [4/6] Generating SHA256 checksums...

cd /d "%RELEASE_DIR%"

powershell -NoProfile -Command "& {
    $hashFile = 'SHA256SUMS.txt'
    if (Test-Path $hashFile) { Remove-Item $hashFile -Force }

    Get-ChildItem *.exe,*.tar.gz | ForEach-Object {
        $hash = Get-FileHash $_.FullName -Algorithm SHA256
        \"$($hash.Hash.ToLower())  $($_.Name)\" | Out-File -FilePath $hashFile -Append -Encoding ascii
    }

    Write-Host 'SHA256SUMS.txt contents:'
    Get-Content $hashFile | ForEach-Object { Write-Host \"  $_\" }
}"

cd /d "%PROJECT_ROOT%"

echo %COLOR_GREEN%[OK]%COLOR_RESET% Checksums generated.
echo.

REM ============================================================================
REM Step 5: Create GitHub Release
REM ============================================================================
echo [5/6] Creating GitHub Release...

REM Check if release already exists
gh release view %VERSION% --repo %REPO% >nul 2>&1
if %ERRORLEVEL% equ 0 (
    echo Release already exists, uploading assets...
    gh release upload %VERSION% "%RELEASE_DIR%\*" --clobber --repo %REPO%
) else (
    REM Create the release
    echo Creating new release %VERSION%...

    REM Build the release command
    set "RELEASE_ARGS=release create %VERSION%"
    set "RELEASE_ARGS=%RELEASE_ARGS% --target $(git rev-parse HEAD)"
    set "RELEASE_ARGS=%RELEASE_ARGS% --title 'OpenDriverUpdater %VERSION%'"
    set "RELEASE_ARGS=%RELEASE_ARGS% --notes '**OpenDriverUpdater v2.0.3 Release**`n`n## Assets`n- Windows x64 executable (exe)`n- Linux x64 CLI (tar.gz)`n- SHA256 checksums`n`n## Installation`n`n### Windows\n1. Download the .exe file\n2. Run with administrator privileges (recommended)\n3. Follow on-screen instructions\n`n### Linux\n1. Download the tar.gz\n2. Extract: \`tar -xzf odu-v2.0.3-linux-x64.tar.gz\`\n3. Run: \`./odu --help\`\n`n## Verification\nDownload SHA256SUMS.txt and verify:`n\`\`\`bash\nsha256sum -c SHA256SUMS.txt\n\`\`\`"
    set "RELEASE_ARGS=%RELEASE_ARGS% --generate-notes"

    REM Execute using PowerShell for better argument handling
    powershell -NoProfile -Command "& {
        gh release create '%VERSION%' ^
            --target '$(git rev-parse HEAD)' ^
            --title 'OpenDriverUpdater %VERSION%' ^
            --notes 'OpenDriverUpdater v%VERSION% - Stable release`n`n**Assets:**`n- OpenDriverUpdater Windows x64 (exe)`n- Linux CLI x64 (tar.gz)`n- SHA256SUMS.txt checksums`n`n**Verification:** Download SHA256SUMS.txt and verify with: \`sha256sum -c SHA256SUMS.txt\`' ^
            '%RELEASE_DIR%\OpenDriverUpdater-v%VERSION%-win-x64.exe' ^
            '%RELEASE_DIR%\odu-v%VERSION%-linux-x64.tar.gz' ^
            '%RELEASE_DIR%\SHA256SUMS.txt' ^
            --repo '%REPO%'
    }"
)

if %ERRORLEVEL% neq 0 (
    echo %COLOR_RED%ERROR: Failed to create GitHub release%COLOR_RESET%
    exit /b 1
)

echo %COLOR_GREEN%[OK]%COLOR_RESET% Release created successfully.
echo.

REM ============================================================================
REM Step 6: Summary
REM ============================================================================
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo %COLOR_GREEN%[SUCCESS] Release %VERSION% created successfully!%COLOR_RESET%
echo %COLOR_CYAN%============================================================================%COLOR_RESET%
echo.
echo Assets uploaded:
echo   - OpenDriverUpdater-%VERSION%-win-x64.exe
echo   - odu-%VERSION%-linux-x64.tar.gz
echo   - SHA256SUMS.txt
echo.
echo Download URL: https://github.com/%REPO%/releases/tag/%VERSION%
echo.

REM Cleanup temp files
if exist "%RELEASE_DIR%\win_temp" rd /s /q "%RELEASE_DIR%\win_temp" 2>nul
if exist "%RELEASE_DIR%\linux_temp" rd /s /q "%RELEASE_DIR%\linux_temp" 2>nul

endlocal