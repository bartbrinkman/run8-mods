@echo off
rem Builds out\dxgi.dll (x64, MSVC) and out\R8Hook.dll (.NET Framework 4, csc, the public build: /define:PUBLIC).
rem Run it from a "x64 Native Tools Command Prompt for VS", or let it find Visual Studio 2022 itself.
setlocal
cd /d "%~dp0"
if not exist out mkdir out
where cl >nul 2>nul || call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cl /nologo /O2 /LD /W3 src\dxgi.c /Fo:out\dxgi.obj /Fe:out\dxgi.dll /link /DEF:src\dxgi.def mscoree.lib || exit /b 1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /define:PUBLIC /out:out\R8Hook.dll src\R8Hook.cs || exit /b 1
echo built out\dxgi.dll and out\R8Hook.dll
