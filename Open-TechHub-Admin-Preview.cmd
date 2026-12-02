@echo off
setlocal
set "DB=%~dp0TestData\Admin-Preview\TechHub-Demo\techhub.db"
set "APP=%~dp0MyForm\bin\Release\net8.0-windows\MyForm.exe"
if not exist "%APP%" (
  echo Build the Release project before opening the admin preview.
  pause
  exit /b 1
)
if not exist "%DB%" (
  echo The separate admin preview database is missing.
  pause
  exit /b 2
)
start "TechHub Admin Preview" "%APP%" --admin-preview "%DB%"
endlocal
