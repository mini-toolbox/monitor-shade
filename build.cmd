@echo off
setlocal EnableExtensions
pushd "%~dp0" || exit /b 1
set "csc=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "common=/nologo /noconfig /langversion:5 /codepage:65001 /warnaserror+ /optimize+ /platform:anycpu"
if not exist "%csc%" (
    echo The .NET Framework 4.x C# compiler was not found.
    goto fail
)
if not "%~1"=="" if /i not "%~1"=="test" (
    echo Usage: build.cmd [test]
    goto fail
)
if not exist dist mkdir dist
if errorlevel 1 goto fail
"%csc%" %common% /target:winexe /out:dist\MonitorShade.exe /win32manifest:src\MonitorShade\MonitorShade.manifest @src\MonitorShade\Icons\resources.rsp /reference:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,Microsoft.CSharp.dll src\MonitorShade\*.cs
if errorlevel 1 goto fail
echo Built "%CD%\dist\MonitorShade.exe"
if /i not "%~1"=="test" goto done
if not exist build mkdir build
if errorlevel 1 goto fail
"%csc%" %common% /target:exe /out:build\ShadePolicyTests.exe /reference:System.dll,System.Core.dll src\MonitorShade\ShadePolicy.cs src\MonitorShade\Preferences.cs tests\ShadePolicyTests.cs
if errorlevel 1 goto fail
build\ShadePolicyTests.exe
if errorlevel 1 goto fail
:done
popd
exit /b 0
:fail
popd
exit /b 1
