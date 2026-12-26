@echo off
rem Builds Diplomacy.CoopCompat and packs the module zip into artifacts. Set CoopBin to the bin folder of a Coop
rem build with Coop.Api.dll (after 0.1.9) for the addon and 0Harmony.dll for both, and GameFolder to a Bannerlord 1.5.7 game.
setlocal
cd /d "%~dp0"
set "OUT=%~dp0artifacts"
set "MOD=%OUT%\Diplomacy.CoopCompat"
set "LOG=%OUT%\diplomacy-coopcompat-build.log"
if not exist "%OUT%" mkdir "%OUT%"
echo Building Diplomacy.CoopCompat... > "%LOG%"
if not exist "%CoopBin%\Coop.Api.dll" (
  echo CoopBin has no Coop.Api.dll: "%CoopBin%"
  pause
  exit /b 1
)
if not exist "%GameFolder%\bin\Win64_Shipping_Client\TaleWorlds.Core.dll" (
  echo GameFolder has no Bannerlord: "%GameFolder%"
  pause
  exit /b 1
)
dotnet build DiplomacyCoopCompat.csproj -c Release -o "%~dp0bin\Release" >> "%LOG%" 2>&1 && dotnet build Addon\DiplomacyCoopAddon.csproj -c Release -o "%~dp0bin\Addon" >> "%LOG%" 2>&1
if errorlevel 1 (
  echo BUILD FAILED >> "%LOG%"
  echo Build failed. See %LOG%
  pause
  exit /b 1
)
if exist "%MOD%" rmdir /s /q "%MOD%"
if exist "%MOD%" (
  echo PACKING FAILED, the old module folder is in use >> "%LOG%"
  echo Could not delete the old "%MOD%". Close what uses it and try again.
  pause
  exit /b 1
)
rem The same DLLs for both: the server starts Diplomacy itself, a player's PC only shows what the server decides.
mkdir "%MOD%\bin\Win64_Shipping_Client"
mkdir "%MOD%\bin\Win64_Shipping_Server"
copy /y SubModule.xml "%MOD%\" >> "%LOG%"
copy /y README.txt "%MOD%\" >> "%LOG%"
copy /y LICENSE.txt "%MOD%\" >> "%LOG%"
copy /y "bin\Release\Diplomacy.CoopCompat.dll" "%MOD%\bin\Win64_Shipping_Client\" >> "%LOG%"
copy /y "bin\Addon\Diplomacy.CoopCompat.CoopAddon.dll" "%MOD%\bin\Win64_Shipping_Client\" >> "%LOG%"
copy /y "bin\Release\Diplomacy.CoopCompat.dll" "%MOD%\bin\Win64_Shipping_Server\" >> "%LOG%"
copy /y "bin\Addon\Diplomacy.CoopCompat.CoopAddon.dll" "%MOD%\bin\Win64_Shipping_Server\" >> "%LOG%"
set "DLL=Diplomacy.CoopCompat"
for %%F in (SubModule.xml README.txt LICENSE.txt bin\Win64_Shipping_Client\%DLL%.dll bin\Win64_Shipping_Client\%DLL%.CoopAddon.dll bin\Win64_Shipping_Server\%DLL%.dll bin\Win64_Shipping_Server\%DLL%.CoopAddon.dll) do if not exist "%MOD%\%%F" (
  echo PACKING FAILED, %%F is missing >> "%LOG%"
  echo %%F is missing from the module folder.
  pause
  exit /b 1
)
if exist "%OUT%\Diplomacy.CoopCompat-v2.0.0.zip" del /q "%OUT%\Diplomacy.CoopCompat-v2.0.0.zip"
rem Windows' own tar writes / in zip entry names. PowerShell's ZipFile and
rem Compress-Archive on Windows PowerShell 5 write \, which breaks the zip elsewhere.
"%SystemRoot%\System32\tar.exe" -a -c -f "%OUT%\Diplomacy.CoopCompat-v2.0.0.zip" -C "%OUT%" Diplomacy.CoopCompat >> "%LOG%" 2>&1
if errorlevel 1 (
  echo PACKING FAILED >> "%LOG%"
  echo Making the zip failed. See %LOG%
  pause
  exit /b 1
)
echo BUILD OK >> "%LOG%"
echo Done. %OUT%\Diplomacy.CoopCompat-v2.0.0.zip
pause
