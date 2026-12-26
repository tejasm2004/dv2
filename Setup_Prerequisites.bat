@echo off
setlocal EnableExtensions EnableDelayedExpansion
title Decentralized Voting System - Prerequisites Scanner and Installer
cd /d "%~dp0"

echo ============================================================
echo   Decentralized Voting System - System Prerequisites Check
echo ============================================================
echo.

:: Add common user-local Node/Python paths to current session PATH
if exist "%LOCALAPPDATA%\Programs\nodejs" set "PATH=%LOCALAPPDATA%\Programs\nodejs;%PATH%"
if exist "%ProgramFiles%\nodejs" set "PATH=%ProgramFiles%\nodejs;%PATH%"
if exist "%LOCALAPPDATA%\Programs\Python\Python311" set "PATH=%LOCALAPPDATA%\Programs\Python\Python311;%LOCALAPPDATA%\Programs\Python\Python311\Scripts;%PATH%"
if exist "%ProgramFiles%\Python311" set "PATH=%ProgramFiles%\Python311;%ProgramFiles%\Python311\Scripts;%PATH%"

set "ERRORS=0"

:: ------------------------------------------------------------
:: 1. Check Node.js
:: ------------------------------------------------------------
echo [1/6] Checking Node.js...
where node >nul 2>&1
if %errorlevel%==0 (
    for /f "delims=" %%v in ('node -v') do echo   [OK] Node.js is already installed ^(%%v^). Skipping.
) else (
    echo   [MISSING] Node.js not found. Installing Node.js LTS...
    where winget >nul 2>&1
    if %errorlevel%==0 (
        winget install -e --id OpenJS.NodeJS.LTS --accept-package-agreements --accept-source-agreements
    ) else (
        echo   Downloading Node.js LTS installer...
        powershell -NoProfile -Command "Invoke-WebRequest -Uri 'https://nodejs.org/dist/v20.18.0/node-v20.18.0-x64.msi' -OutFile '$env:TEMP\node_lts.msi'; Start-Process msiexec.exe -Wait -ArgumentList '/i', '$env:TEMP\node_lts.msi', '/passive'"
    )
    if exist "%ProgramFiles%\nodejs" set "PATH=%ProgramFiles%\nodejs;%PATH%"
    if exist "%LOCALAPPDATA%\Programs\nodejs" set "PATH=%LOCALAPPDATA%\Programs\nodejs;%PATH%"
    where node >nul 2>&1
    if %errorlevel%==0 (
        for /f "delims=" %%v in ('node -v') do echo   [INSTALLED] Node.js ^(%%v^) installed successfully.
    ) else (
        echo   [ERROR] Failed to install Node.js automatically. Please install from https://nodejs.org/
        set "ERRORS=1"
    )
)
echo.

:: ------------------------------------------------------------
:: 2. Check Python 3
:: ------------------------------------------------------------
echo [2/6] Checking Python 3...
where python >nul 2>&1
if %errorlevel%==0 (
    for /f "delims=" %%v in ('python --version') do echo   [OK] %%v is already installed. Skipping.
) else (
    echo   [MISSING] Python not found. Installing Python 3.11...
    where winget >nul 2>&1
    if %errorlevel%==0 (
        winget install -e --id Python.Python.3.11 --accept-package-agreements --accept-source-agreements
    ) else (
        echo   Downloading Python 3.11 installer...
        powershell -NoProfile -Command "Invoke-WebRequest -Uri 'https://www.python.org/ftp/python/3.11.9/python-3.11.9-amd64.exe' -OutFile '$env:TEMP\py311.exe'; Start-Process '$env:TEMP\py311.exe' -Wait -ArgumentList '/quiet', 'InstallAllUsers=0', 'PrependPath=1'"
    )
    if exist "%LOCALAPPDATA%\Programs\Python\Python311" set "PATH=%LOCALAPPDATA%\Programs\Python\Python311;%LOCALAPPDATA%\Programs\Python\Python311\Scripts;%PATH%"
    if exist "%ProgramFiles%\Python311" set "PATH=%ProgramFiles%\Python311;%ProgramFiles%\Python311\Scripts;%PATH%"
    where python >nul 2>&1
    if %errorlevel%==0 (
        for /f "delims=" %%v in ('python --version') do echo   [INSTALLED] %%v installed successfully.
    ) else (
        echo   [ERROR] Failed to install Python automatically. Please install Python 3.11 from https://www.python.org/downloads/
        set "ERRORS=1"
    )
)
echo.

:: ------------------------------------------------------------
:: 3. Check Node.js Dependencies (node_modules)
:: ------------------------------------------------------------
echo [3/6] Checking Node.js project packages ^(node_modules^)...
if exist "node_modules\.bin\truffle.cmd" if exist "node_modules\.bin\ganache.cmd" (
    echo   [OK] Node.js dependencies are already installed. Skipping.
) else (
    echo   [MISSING] Installing npm packages ^(this may take a few minutes^)...
    call npm install
    if %errorlevel%==0 (
        echo   [INSTALLED] npm packages installed successfully.
    ) else (
        echo   [ERROR] npm install failed.
        set "ERRORS=1"
    )
)
echo.

:: ------------------------------------------------------------
:: 4. Check Python Dependencies (requirements.txt)
:: ------------------------------------------------------------
echo [4/6] Checking Python packages ^(fastapi, uvicorn, pydantic, dotenv, PyJWT^)...
python -c "import fastapi, uvicorn, pydantic, dotenv, jwt" >nul 2>&1
if %errorlevel%==0 (
    echo   [OK] All Python packages are already installed. Skipping.
) else (
    echo   [MISSING] Installing Python packages from requirements.txt...
    python -m pip install -r requirements.txt
    if %errorlevel%==0 (
        echo   [INSTALLED] Python packages installed successfully.
    ) else (
        echo   [ERROR] pip install failed.
        set "ERRORS=1"
    )
)
echo.

:: ------------------------------------------------------------
:: 5. Check Compiled Smart Contracts & Frontend Bundle
:: ------------------------------------------------------------
echo [5/6] Checking Smart Contract artifacts ^& Frontend bundle...
if exist "build\contracts\Voting.json" (
    echo   [OK] Smart contract artifacts already compiled. Skipping.
) else (
    echo   [MISSING] Compiling Solidity smart contracts...
    call npx truffle compile
    if %errorlevel% neq 0 (
        echo   [ERROR] truffle compile failed.
        set "ERRORS=1"
    )
)

if exist "src\dist\app.bundle.js" (
    echo   [OK] Frontend bundle ^(src\dist\app.bundle.js^) already built. Skipping.
) else (
    echo   [MISSING] Building frontend bundle...
    if not exist "src\dist" mkdir "src\dist"
    call npx browserify -i cheerio src/js/app.js -o src/dist/app.bundle.js
    if %errorlevel% neq 0 (
        echo   [ERROR] browserify bundle failed.
        set "ERRORS=1"
    )
)
echo.

:: ------------------------------------------------------------
:: 6. Check VotingSystem.exe Launcher
:: ------------------------------------------------------------
echo [6/6] Checking VotingSystem.exe launcher...
if exist "VotingSystem.exe" (
    echo   [OK] VotingSystem.exe is present. Skipping.
) else (
    if exist "launcher\Program.cs" if exist "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" (
        echo   [MISSING] Building VotingSystem.exe...
        C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize /out:VotingSystem.exe launcher\Program.cs
        if %errorlevel%==0 (
            echo   [INSTALLED] VotingSystem.exe built successfully.
        ) else (
            echo   [ERROR] Failed to build VotingSystem.exe.
            set "ERRORS=1"
        )
    ) else (
        echo   [WARN] VotingSystem.exe or .NET compiler not found. You can still use run.ps1.
    )
)
echo.

echo ============================================================
if "%ERRORS%"=="0" (
    echo   ALL PREREQUISITES READY!
    echo   You can now double-click VotingSystem.exe to run the app.
) else (
    echo   COMPLETED WITH ERRORS. Please review the messages above.
)
echo ============================================================
echo.
pause
endlocal
