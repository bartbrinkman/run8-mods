/* the loader both proxies share (version.c, dinput8.c): in "Run-8 Train Simulator V3.exe" only, and only with
   R8Hook.dll beside it, R8Hook.dll is run in the game's own .NET runtime once it has started (R8Hook.Hook.Start);
   every step logged to run8hook.log beside the exe. R8PROXY names the proxy in the log. */
static wchar_t dir[MAX_PATH];                 /* the game's folder, with a trailing backslash */

static void say(const char *fmt, ...){
  wchar_t p[MAX_PATH];
  FILE *f;
  va_list a;
  SYSTEMTIME t;
  lstrcpyW(p, dir); lstrcatW(p, L"run8hook.log");
  if(_wfopen_s(&f, p, L"a") || !f) return;
  GetLocalTime(&t);
  fprintf(f, "%04d-%02d-%02d %02d:%02d:%02d " R8PROXY ": ", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
  va_start(a, fmt); vfprintf(f, fmt, a); va_end(a);
  fputc('\n', f);
  fclose(f);
}

/* waits for the game to start its runtime (it is the game's own .NET Framework 4 runtime), then runs R8Hook.Hook.Start */
static DWORD WINAPI load(LPVOID unused){
  wchar_t hook[MAX_PATH];
  ICLRMetaHost *meta = NULL;
  int i;
  lstrcpyW(hook, dir); lstrcatW(hook, L"R8Hook.dll");
  for(i = 0; i < 1200; i++, Sleep(100)){      /* up to 2 minutes */
    IEnumUnknown *e = NULL;
    IUnknown *u = NULL;
    ULONG got = 0;
    if(!GetModuleHandleW(L"clr.dll")) continue;
    if(!meta && FAILED(CLRCreateInstance(&CLSID_CLRMetaHost, &IID_ICLRMetaHost, (void **)&meta))){ say("CLRCreateInstance failed"); return 1; }
    if(FAILED(ICLRMetaHost_EnumerateLoadedRuntimes(meta, GetCurrentProcess(), &e)) || !e) continue;
    while(IEnumUnknown_Next(e, 1, &u, &got) == S_OK && got == 1){
      ICLRRuntimeInfo *info = NULL;
      ICLRRuntimeHost *host = NULL;
      BOOL started = FALSE;
      DWORD flags = 0, ret = 0;
      HRESULT hr;
      if(FAILED(IUnknown_QueryInterface(u, &IID_ICLRRuntimeInfo, (void **)&info))){ IUnknown_Release(u); continue; }
      IUnknown_Release(u);
      if(FAILED(ICLRRuntimeInfo_IsStarted(info, &started, &flags)) || !started){ ICLRRuntimeInfo_Release(info); continue; }
      if(FAILED(ICLRRuntimeInfo_GetInterface(info, &CLSID_CLRRuntimeHost, &IID_ICLRRuntimeHost, (void **)&host))){
        say("the runtime host is not available"); ICLRRuntimeInfo_Release(info); IEnumUnknown_Release(e); return 1;
      }
      hr = ICLRRuntimeHost_ExecuteInDefaultAppDomain(host, hook, L"R8Hook.Hook", L"Start", dir, &ret);
      say("loaded R8Hook.dll: hr 0x%08lx, Start returned %lu", (unsigned long)hr, (unsigned long)ret);
      ICLRRuntimeHost_Release(host); ICLRRuntimeInfo_Release(info); IEnumUnknown_Release(e); ICLRMetaHost_Release(meta);
      return 0;
    }
    IEnumUnknown_Release(e);
  }
  say("the game's runtime did not start within 2 minutes; R8Hook.dll not loaded");
  if(meta) ICLRMetaHost_Release(meta);
  return 1;
}


static void r8attach(HINSTANCE self){
  wchar_t exe[MAX_PATH], *name, hook[MAX_PATH];
  DisableThreadLibraryCalls(self);
  GetModuleFileNameW(NULL, exe, MAX_PATH);
  name = wcsrchr(exe, L'\\');
  if(!name || lstrcmpiW(name + 1, L"Run-8 Train Simulator V3.exe")) return;          /* not the game: forwarding only */
  lstrcpynW(dir, exe, (int)(name - exe) + 2);
  lstrcpyW(hook, dir); lstrcatW(hook, L"R8Hook.dll");
  if(GetFileAttributesW(hook) == INVALID_FILE_ATTRIBUTES) return;                      /* no hook beside it: forwarding only */
  say("in the game, R8Hook.dll beside it: waiting for the game's runtime");
  CloseHandle(CreateThread(NULL, 0, load, NULL, 0, NULL));
}
