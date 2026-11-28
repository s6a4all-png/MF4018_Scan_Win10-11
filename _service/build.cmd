@echo off
setlocal
set CSC="%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist %CSC% set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist %CSC% (
  echo .NET Framework 4.x compiler not found.
  exit /b 1
)

set ROOT=%~dp0..
set SRC=%~dp0src

echo Building MF4018_Scan.exe ...
%CSC% /nologo /target:winexe /main:GuiApp /out:"%ROOT%\MF4018_Scan.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  "%SRC%\GuiApp.cs" ^
  "%SRC%\CropForm.cs" ^
  "%SRC%\ImageTools.cs" ^
  "%SRC%\ScanJob.cs" ^
  "%SRC%\PixmaIclass.cs" ^
  "%SRC%\UsbScanTransport.cs" ^
  "%SRC%\ImageOutput.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)

echo Building USB reset helper ...
%CSC% /nologo /target:exe /main:UsbResetHelper /out:"%ROOT%\_service\UsbResetHelper.exe" ^
  /win32manifest:"%SRC%\UsbResetHelper.exe.manifest" ^
  "%SRC%\UsbResetHelper.cs"
if errorlevel 1 (
  echo BUILD HELPER FAILED
  exit /b 1
)

echo.
echo BUILD OK: %ROOT%\MF4018_Scan.exe
