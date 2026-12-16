@echo off
setlocal EnableExtensions

rem Run this file as Administrator on the API server.
rem Values are stored as machine-level environment variables and are not written to disk.

net session >nul 2>&1
if not "%errorlevel%"=="0" (
    echo ERROR: Right-click this file and select "Run as administrator".
    pause
    exit /b 1
)

echo.
echo BCLMS External Home Affairs configuration
echo =========================================
echo.
set /p "CLIENT_ID=External client ID [bclms-home-affairs-client]: "
if not defined CLIENT_ID set "CLIENT_ID=bclms-home-affairs-client"

set /p "AUDIT_USER_ID=BCLMS audit user ID: "
if not defined AUDIT_USER_ID (
    echo ERROR: A valid BCLMS audit user ID is required.
    pause
    exit /b 1
)

set /p "APP_POOL=IIS app pool name: "
if not defined APP_POOL (
    echo ERROR: IIS app pool name is required.
    pause
    exit /b 1
)

echo.
echo Choose the shared secret option:
echo 1. Generate a new 32-byte secret
echo 2. Enter an existing Base64 secret
choice /c 12 /n /m "Selection: "
if errorlevel 2 goto :existing_secret

for /f "usebackq delims=" %%S in (`powershell.exe -NoProfile -NonInteractive -Command "[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))"`) do set "SHARED_SECRET=%%S"
echo Generated secret:
echo %SHARED_SECRET%
echo Save this value securely and provide it to the external system once.
goto :secret_ready

:existing_secret
set /p "SHARED_SECRET=Base64 shared secret: "
if not defined SHARED_SECRET (
    echo ERROR: Shared secret is required.
    pause
    exit /b 1
)

:secret_ready
set "CLOCK_SKEW=300"

echo.
echo Writing machine-level environment variables...
set "BCLMS_EHA_CLIENT_ID=%CLIENT_ID%"
set "BCLMS_EHA_SECRET=%SHARED_SECRET%"
set "BCLMS_EHA_AUDIT_USER_ID=%AUDIT_USER_ID%"
set "BCLMS_EHA_CLOCK_SKEW=%CLOCK_SKEW%"

powershell.exe -NoProfile -NonInteractive -Command "[Environment]::SetEnvironmentVariable('ExternalHomeAffairs__ClientId', $env:BCLMS_EHA_CLIENT_ID, 'Machine'); [Environment]::SetEnvironmentVariable('ExternalHomeAffairs__SharedSecretBase64', $env:BCLMS_EHA_SECRET, 'Machine'); [Environment]::SetEnvironmentVariable('ExternalHomeAffairs__AuditUserId', $env:BCLMS_EHA_AUDIT_USER_ID, 'Machine'); [Environment]::SetEnvironmentVariable('ExternalHomeAffairs__ClockSkewSeconds', $env:BCLMS_EHA_CLOCK_SKEW, 'Machine')"
if not "%errorlevel%"=="0" (
    echo ERROR: Failed to write machine-level environment variables.
    pause
    exit /b 1
)

echo Recycling IIS app pool: %APP_POOL%
"%windir%\system32\inetsrv\appcmd.exe" recycle apppool /apppool.name:"%APP_POOL%"
if not "%errorlevel%"=="0" (
    echo WARNING: Settings were saved, but the app pool could not be recycled.
    echo Recycle it manually before testing.
    pause
    exit /b 1
)

echo.
echo Configuration complete.
echo External system client ID: %CLIENT_ID%
echo Endpoint: /api/external/home-affairs/applications/{applicationId}/lookup
echo Request signing details: EXTERNAL-HOME-AFFAIRS.md
pause
exit /b 0
