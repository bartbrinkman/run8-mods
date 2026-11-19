/* dxgi.dll beside "Run-8 Train Simulator V3.exe", the way ReShade installs (Bart, 2026-10-31: "use only legit version.dll
   behaviour like mods do"). version.dll beside the exe is never loaded (the game's .NET runtime takes it from System32);
   dinput8.dll is loaded only late (no DirectInput at the main menu, seen 2026-10-31); dxgi.dll is loaded at start
   (SharpDX.DXGI by P/Invoke and System32's d3d11.dll by import, both searching the game's folder first). Every export,
   by name and ordinal as System32's dxgi.dll has them, is passed straight to it; the rest is hookload.h, the same as
   version.c: in the game only, with R8Hook.dll beside it, logged to run8hook.log. Installed by copying beside the exe,
   removed by deleting it. Built by build.cmd (x64, MSVC). */
#define WIN32_LEAN_AND_MEAN
#define COBJMACROS
#include <windows.h>
#include <stdio.h>
#include <initguid.h>
#include <metahost.h>
#include <mscoree.h>

static HMODULE real;
static FARPROC at(const char *name){
  if(!real){
    wchar_t p[MAX_PATH];
    GetSystemDirectoryW(p, MAX_PATH);
    lstrcatW(p, L"\\dxgi.dll");
    real = LoadLibraryW(p);
  }
  return real ? GetProcAddress(real, name) : NULL;
}

/* x64 has one calling convention: eight integer arguments cover every export (none takes floats) */
typedef INT_PTR (WINAPI *r8fn)(INT_PTR, INT_PTR, INT_PTR, INT_PTR, INT_PTR, INT_PTR, INT_PTR, INT_PTR);
#define R8PASS(n) INT_PTR WINAPI p_##n(INT_PTR a, INT_PTR b, INT_PTR c, INT_PTR d, INT_PTR e, INT_PTR f, INT_PTR g, INT_PTR h){ \
  static r8fn fn; if(!fn) fn = (r8fn)at(#n); return fn ? fn(a, b, c, d, e, f, g, h) : 0; }
R8PASS(ApplyCompatResolutionQuirking) R8PASS(CompatString) R8PASS(CompatValue) R8PASS(CreateDXGIFactory) R8PASS(CreateDXGIFactory1) R8PASS(CreateDXGIFactory2) R8PASS(DXGID3D10CreateDevice) R8PASS(DXGID3D10CreateLayeredDevice) R8PASS(DXGID3D10GetLayeredDeviceSize) R8PASS(DXGID3D10RegisterLayers) R8PASS(DXGIDeclareAdapterRemovalSupport) R8PASS(DXGIDisableVBlankVirtualization) R8PASS(DXGIDumpJournal) R8PASS(DXGIGetDebugInterface1) R8PASS(DXGIReportAdapterConfiguration) R8PASS(PIXBeginCapture) R8PASS(PIXEndCapture) R8PASS(PIXGetCaptureState) R8PASS(SetAppCompatStringPointer) R8PASS(UpdateHMDEmulationStatus)

#define R8PROXY "dxgi.dll"
#include "hookload.h"

BOOL WINAPI DllMain(HINSTANCE self, DWORD why, LPVOID unused){
  if(why == DLL_PROCESS_ATTACH) r8attach(self);
  return TRUE;
}
