@echo off
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /out:GK75-RGB.exe /win32icon:icon.ico GK75Studio.cs
if errorlevel 1 (echo [ERROR] No se pudo compilar. & pause & exit /b 1)
echo [OK] GK75-RGB.exe generado.
pause
