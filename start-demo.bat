@echo off
cd /d "%~dp0"
start "WhiteboardServer (TCP 5000 / UDP 5001)" "%~dp0WhiteboardServer\bin\Debug\net9.0\WhiteboardServer.exe"
timeout /t 2 /nobreak >nul
start "" "%~dp0WhiteboardClient\bin\Debug\net9.0-windows\WhiteboardClient.exe"
start "" "%~dp0WhiteboardClient\bin\Debug\net9.0-windows\WhiteboardClient.exe"
