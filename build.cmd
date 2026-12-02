@echo off
rem Builds out\dxgi.dll (x64, MSVC) and out\R8Hook.dll (.NET Framework 4, csc, the public build: /define:PUBLIC).
rem The graphics and menus compile against Run8's own SharpDX and Noesis DLLs, so the build needs a Run8 install:
rem RUN8_DIR, else the default folder. Run it from a "x64 Native Tools Command Prompt for VS", or let it find
rem Visual Studio 2022 itself.
setlocal
cd /d "%~dp0"
if not exist out mkdir out
where cl >nul 2>nul || call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cl /nologo /O2 /LD /W3 src\dxgi.c /Fo:out\dxgi.obj /Fe:out\dxgi.dll /link /DEF:src\dxgi.def mscoree.lib || exit /b 1
if "%RUN8_DIR%"=="" set "RUN8_DIR=C:\Run8Studios\Run8 Train Simulator V3"
if not exist "%RUN8_DIR%\SharpDX.Toolkit.Graphics.dll" (echo Run8 not found in "%RUN8_DIR%": set RUN8_DIR & exit /b 1)
set GFX=/define:GFX /r:"%RUN8_DIR%\SharpDX.dll" /r:"%RUN8_DIR%\SharpDX.Toolkit.dll" /r:"%RUN8_DIR%\SharpDX.Toolkit.Graphics.dll" /r:"%RUN8_DIR%\SharpDX.Toolkit.Compiler.dll" /r:"%RUN8_DIR%\SharpDX.Direct3D11.dll" /r:"%RUN8_DIR%\SharpDX.DXGI.dll" /r:"%RUN8_DIR%\SharpDX.D3DCompiler.dll" /r:"%RUN8_DIR%\Noesis.GUI.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\netstandard.dll"
set "FONTS="
for %%f in (SofiaSans-Regular SofiaSans-SemiBold SofiaSans-Bold SofiaSans-ExtraBold SofiaSansCondensed-Bold SofiaSansCondensed-ExtraBold) do call set "FONTS=%%FONTS%% /resource:src\fonts\%%f.ttf,font.%%f.ttf"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /define:PUBLIC %GFX% /out:out\R8Hook.dll /resource:src\R8Grass.hlsl,R8Grass.hlsl /resource:src\heat.txt,heat.txt /resource:src\R8Hook.names,R8Hook.names /resource:src\R8Ui.layout.txt,R8Ui.layout %FONTS% src\R8Hook.cs src\R8Gfx.cs src\R8Relief.cs src\R8Ties.cs src\R8Grass.cs src\R8Rails.cs src\R8Heat.cs src\R8Tscx.cs src\R8Ui.cs src\R8Menus.cs || exit /b 1
echo built out\dxgi.dll and out\R8Hook.dll
