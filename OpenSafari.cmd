@if not exist "%~dp0current.txt" echo Extract the whole zip first, then start OpenSafari.cmd in the new folder.& pause & exit /b 1
@set /p V=<"%~dp0current.txt"
@start "" "%~dp0browser\%V%\OpenSafari.exe" %*
