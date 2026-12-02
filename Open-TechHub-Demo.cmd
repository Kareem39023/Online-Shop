@echo off
setlocal
set "TECHHUB_DATABASE_PATH=%~dp0TestData\TechHub-Demo\techhub.db"
set "APP=%~dp0MyForm\bin\Release\net8.0-windows\MyForm.exe"
if not exist "%APP%" (
  echo Build the Release project before opening the demo.
  pause
  exit /b 1
)
start "TechHub Demo" "%APP%"
endlocal
