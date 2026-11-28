@echo off
rem Builds RTL-SDR Serial Tool with the C# compiler built into Windows (.NET Framework 4.x).
rem No Visual Studio or SDK needed.
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Could not find csc.exe from .NET Framework 4.x.
  echo Enable ".NET Framework 4.8 Advanced Services" in Windows Features and try again.
  pause
  exit /b 1
)

set OPTS=/nologo /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll

echo Building RtlSerialTool.exe (both rtlsdr.dll builds embedded)...
"%CSC%" %OPTS% /platform:anycpu /resource:lib\x64\rtlsdr.dll,rtlsdr_x64.dll /resource:lib\x86\rtlsdr.dll,rtlsdr_x86.dll /out:RtlSerialTool.exe src\RtlSerialTool.cs || goto :err

echo.
echo Done: RtlSerialTool.exe - a single file, no DLLs needed next to it.
pause
exit /b 0

:err
echo.
echo Build failed - see the errors above.
pause
exit /b 1
