@echo off
title Aether Prohlizec (WebView2)
cd /d "%~dp0"
if exist "AetherBrowser\bin\Release\net10.0-windows\AetherBrowser.exe" (
    start "" "AetherBrowser\bin\Release\net10.0-windows\AetherBrowser.exe"
) else if exist "AetherBrowser\bin\Debug\net10.0-windows\AetherBrowser.exe" (
    start "" "AetherBrowser\bin\Debug\net10.0-windows\AetherBrowser.exe"
) else (
    dotnet run --project AetherBrowser\AetherBrowser.csproj
)
