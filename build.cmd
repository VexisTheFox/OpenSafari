@echo off
rem Builds OpenSafari.exe next to WebKit2.dll with the C# compiler that ships in Windows. Usage: build.cmd [webkit-NNNN]
setlocal
set /p V=<"%~dp0current.txt"
if not "%~1"=="" set V=%~1
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set OUT=%~dp0browser\%V%
copy /y "%~dp0lib\*.dll" "%OUT%" >nul || exit /b 1
rem art is optional: start page pictures, icons.txt and OpenSafari.ico
if not exist "%OUT%\art" mkdir "%OUT%\art"
if exist "%~dp0art" copy /y "%~dp0art\*.*" "%OUT%\art" >nul
set ICON=
if exist "%~dp0art\OpenSafari.ico" set ICON=/win32icon:"%~dp0art\OpenSafari.ico"
"%F%\csc.exe" /nologo /codepage:65001 /platform:x64 /target:winexe /optimize /lib:"%F%\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationTypes.dll,System.Web.dll,System.Web.Extensions.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll /r:"%~dp0lib\Microsoft.Web.WebView2.Core.dll","%~dp0lib\Microsoft.Web.WebView2.Wpf.dll" /win32manifest:"%~dp0src\app.manifest" %ICON% /resource:"%~dp0src\Window.xaml",Window.xaml /resource:"%~dp0src\Readability.js",Readability.js /resource:"%~dp0src\Motion.js",Motion.js /resource:"%~dp0src\Stream.js",Stream.js /resource:"%~dp0src\film.m4v",film.m4v /resource:"%~dp0src\film.m4a",film.m4a /out:"%OUT%\OpenSafari.exe" "%~dp0src\*.cs" || exit /b 1
rem Makes scrolling faster; without it the engine still works, so it never fails the build.
"%OUT%\OpenSafari.exe" --patch
exit /b 0
