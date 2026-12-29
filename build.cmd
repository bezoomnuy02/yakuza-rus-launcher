@echo off
rem Builds the launcher with the C# compiler that ships with Windows.
cd /d "%~dp0"
if not exist out mkdir out
setlocal enabledelayedexpansion
set GAMES=
for %%G in (src\games\*.json) do set GAMES=!GAMES! /resource:%%G,game.%%~nxG
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:x64 /win32icon:src\launcher.ico /resource:src\dragon.jpg,dragon.jpg %GAMES% /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:out\YakuzaRU-Launcher.exe src\Delta.cs src\Fast.cs src\Core.cs src\Ui.cs
pause
