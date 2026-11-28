/*
 * probe.c - 世纪战略（Tgs.exe）DirectDraw 能力探针（不启动游戏本体）
 *
 * 目的：把「原版为什么在 Win11 上跑不起来」从推断变成实测。
 *
 * 原版导入表里与图形相关的只有 DDRAW.dll!DirectDrawCreate（1 个函数），
 * 其余 DirectDraw 调用都走 COM vtable（静态导入表看不到）。因此本探针：
 *   1) DirectDrawCreate(NULL) —— 复刻游戏唯一可见的图形入口；
 *   2) QueryInterface IDirectDraw2 / IDirectDraw4 —— 确认可用接口版本；
 *   3) EnumDisplayModes —— 枚举驱动声明的模式（8bpp 是否还在列表里）；
 *   4) 独占模式 SetDisplayMode：640x480x8、800x600x8、1024x768x8、
 *      640x480x16、640x480x32、320x240x24（AVI 常用）—— 逐个记录 HRESULT；
 *   5) 主表面 CreateSurface + Lock：记录真实像素格式与 pitch；
 *   6) 调色板 CreatePalette / SetEntries / SetPalette；
 *   7) 普通（DDSCL_NORMAL）合作级别下的主表面与 8bpp 离屏表面。
 *
 * 构建：build\build-probe.bat（MinGW-w64 i686）
 * 运行：shim\probe\probe.exe > result.txt 2>&1
 * 退出码：0 = 探针自身跑完（不代表 8bpp 可用，看输出）；2 = DirectDrawCreate 失败。
 */

#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0601
#define COBJMACROS
#include <windows.h>
#include <ddraw.h>
#include <stdio.h>
#include <stdarg.h>

/* 自己定义 GUID，避免依赖 dxguid.lib（与 ShuiHu 探针同一做法） */
static const GUID MY_IID_IDirectDraw2 = { 0xB3A6F3E0, 0x2B43, 0x11CF, { 0xA2, 0xDE, 0x00, 0xAA, 0x00, 0xB9, 0x33, 0x56 } };
static const GUID MY_IID_IDirectDraw4 = { 0x9C59509A, 0x39BD, 0x11D1, { 0x8C, 0x4A, 0x00, 0xC0, 0x4F, 0xD9, 0x30, 0xC5 } };

/* EnumDisplayModes 收集器 */
#define MAX_MODES 96
static struct { DWORD w, h, bpp; } g_modes[MAX_MODES];
static int g_mode_count = 0;
static int g_bpp_count[4] = { 0, 0, 0, 0 }; /* 8/16/24/32 */

static void P(const char *fmt, ...)
{
    va_list ap;
    va_start(ap, fmt);
    vprintf(fmt, ap);
    va_end(ap);
    fflush(stdout);
}

static const char *hr_name(HRESULT hr)
{
    switch (hr) {
    case DD_OK: return "DD_OK";
    case E_NOINTERFACE: return "E_NOINTERFACE";
    case E_FAIL: return "E_FAIL";
    case E_INVALIDARG: return "E_INVALIDARG";
    case E_OUTOFMEMORY: return "E_OUTOFMEMORY";
    case REGDB_E_CLASSNOTREG: return "REGDB_E_CLASSNOTREG";
#ifdef DDERR_ALREADYINITIALIZED
    case DDERR_ALREADYINITIALIZED: return "DDERR_ALREADYINITIALIZED";
#endif
#ifdef DDERR_INVALIDMODE
    case DDERR_INVALIDMODE: return "DDERR_INVALIDMODE";
#endif
#ifdef DDERR_INVALIDOBJECT
    case DDERR_INVALIDOBJECT: return "DDERR_INVALIDOBJECT";
#endif
#ifdef DDERR_NOEXCLUSIVEMODE
    case DDERR_NOEXCLUSIVEMODE: return "DDERR_NOEXCLUSIVEMODE";
#endif
#ifdef DDERR_EXCLUSIVEMODEALREADYSET
    case DDERR_EXCLUSIVEMODEALREADYSET: return "DDERR_EXCLUSIVEMODEALREADYSET";
#endif
#ifdef DDERR_UNSUPPORTED
    case DDERR_UNSUPPORTED: return "DDERR_UNSUPPORTED";
#endif
#ifdef DDERR_UNSUPPORTEDMODE
    case DDERR_UNSUPPORTEDMODE: return "DDERR_UNSUPPORTEDMODE";
#endif
#ifdef DDERR_SURFACELOST
    case DDERR_SURFACELOST: return "DDERR_SURFACELOST";
#endif
#ifdef DDERR_INVALIDRECT
    case DDERR_INVALIDRECT: return "DDERR_INVALIDRECT";
#endif
#ifdef DDERR_CURRENTLYNOTAVAIL
    case DDERR_CURRENTLYNOTAVAIL: return "DDERR_CURRENTLYNOTAVAIL";
#endif
#ifdef DDERR_NOPALETTEATTACHED
    case DDERR_NOPALETTEATTACHED: return "DDERR_NOPALETTEATTACHED";
#endif
#ifdef DDERR_NOCOOPERATIVELEVELSET
    case DDERR_NOCOOPERATIVELEVELSET: return "DDERR_NOCOOPERATIVELEVELSET";
#endif
    default: return "?";
    }
}

static void line(const char *what, HRESULT hr)
{
    P("%-44s hr=0x%08lX  %-28s %s\n", what, (unsigned long)hr, hr_name(hr),
      SUCCEEDED(hr) ? "OK" : "FAIL");
}

static HRESULT CALLBACK enum_cb(LPDDSURFACEDESC d, LPVOID ctx)
{
    (void)ctx;
    if (!d) return DDENUMRET_OK;
    {
        int bpp = (int)d->ddpfPixelFormat.dwRGBBitCount;
        int idx = -1;
        if (bpp == 8) idx = 0; else if (bpp == 16) idx = 1;
        else if (bpp == 24) idx = 2; else if (bpp == 32) idx = 3;
        if (idx >= 0) g_bpp_count[idx]++;
        if (g_mode_count < MAX_MODES) {
            g_modes[g_mode_count].w = d->dwWidth;
            g_modes[g_mode_count].h = d->dwHeight;
            g_modes[g_mode_count].bpp = (DWORD)bpp;
            g_mode_count++;
        }
    }
    return DDENUMRET_OK;
}

static void dump_surface_desc(const char *tag, LPDDSURFACEDESC d)
{
    P("  %s: %lux%lu bpp=%lu flags=0x%08lX caps=0x%08lX\n", tag,
      (unsigned long)d->dwWidth, (unsigned long)d->dwHeight,
      (unsigned long)d->ddpfPixelFormat.dwRGBBitCount,
      (unsigned long)d->dwFlags, (unsigned long)d->ddsCaps.dwCaps);
}

static const char *mode_name(DWORD w, DWORD h, DWORD bpp)
{
    static char buf[32];
    sprintf(buf, "%lux%lux%lu", (unsigned long)w, (unsigned long)h, (unsigned long)bpp);
    return buf;
}

int main(void)
{
    HINSTANCE hInst = GetModuleHandleA(NULL);
    WNDCLASSA wc;
    HWND hwnd = NULL;
    LPDIRECTDRAW  dd1 = NULL;
    LPDIRECTDRAW2 dd2 = NULL;
    LPDIRECTDRAW4 dd4 = NULL;
    LPDIRECTDRAWSURFACE surf = NULL;
    LPDIRECTDRAWPALETTE pal = NULL;
    HRESULT hr;
    DWORD sw = (DWORD)GetSystemMetrics(SM_CXSCREEN);
    DWORD sh = (DWORD)GetSystemMetrics(SM_CYSCREEN);
    HDC screen_dc;
    int screen_bpp = 0;

    SetProcessDPIAware();

    screen_dc = GetDC(NULL);
    if (screen_dc) { screen_bpp = GetDeviceCaps(screen_dc, BITSPIXEL); ReleaseDC(NULL, screen_dc); }

    P("=== 世纪战略 DirectDraw probe ===\n");
    P("os              : Windows %lu.%lu build %lu\n",
      (unsigned long)(LOBYTE(LOWORD(GetVersion()))), (unsigned long)(HIBYTE(LOWORD(GetVersion()))),
      (unsigned long)GetVersion() /* 仅示意，准确值见下方 RtlGetVersion */);
    P("screen          : %lux%lu  desktop_bpp=%d\n", (unsigned long)sw, (unsigned long)sh, screen_bpp);

    ZeroMemory(&wc, sizeof(wc));
    wc.lpfnWndProc = DefWindowProcA;
    wc.hInstance = hInst;
    wc.lpszClassName = "TgsProbeWnd";
    RegisterClassA(&wc);
    hwnd = CreateWindowExA(0, "TgsProbeWnd", "TGS DD Probe", WS_POPUP | WS_VISIBLE,
                           CW_USEDEFAULT, CW_USEDEFAULT, 640, 480, NULL, NULL, hInst, NULL);
    P("hwnd            : 0x%08lX  (visible=%d)\n", (unsigned long)(ULONG_PTR)hwnd, (int)(hwnd != NULL));
    if (!hwnd) { P("ABORT: CreateWindow failed\n"); return 2; }

    /* ---------- 1) 游戏唯一可见的图形入口 ---------- */
    hr = DirectDrawCreate(NULL, &dd1, NULL);
    line("DirectDrawCreate(NULL)", hr);
    if (FAILED(hr) || !dd1) { P("ABORT: no IDirectDraw\n"); DestroyWindow(hwnd); return 2; }

    /* ---------- 2) 接口版本 ---------- */
    hr = IDirectDraw_QueryInterface(dd1, &MY_IID_IDirectDraw2, (void **)&dd2);
    line("QueryInterface(IDirectDraw2)", hr);
    if (FAILED(hr)) dd2 = NULL;
    hr = IDirectDraw_QueryInterface(dd1, &MY_IID_IDirectDraw4, (void **)&dd4);
    line("QueryInterface(IDirectDraw4)", hr);
    if (FAILED(hr)) dd4 = NULL;

    /* ---------- 3) 驱动声明的显示模式 ---------- */
    hr = IDirectDraw_EnumDisplayModes(dd1, 0, NULL, NULL, enum_cb);
    line("EnumDisplayModes", hr);
    P("  modes total=%d  8bpp=%d 16bpp=%d 24bpp=%d 32bpp=%d\n",
      g_mode_count, g_bpp_count[0], g_bpp_count[1], g_bpp_count[2], g_bpp_count[3]);
    {
        int i, shown = 0;
        P("  first 8bpp modes:");
        for (i = 0; i < g_mode_count && shown < 15; i++) {
            if (g_modes[i].bpp == 8) { P(" %lux%lu", (unsigned long)g_modes[i].w, (unsigned long)g_modes[i].h); shown++; }
        }
        if (shown == 0) P(" (none)");
        P("\n");
    }

    /* ---------- 4) 独占模式 SetDisplayMode ---------- */
    hr = IDirectDraw_SetCooperativeLevel(dd1, hwnd, DDSCL_EXCLUSIVE | DDSCL_FULLSCREEN);
    line("SetCooperativeLevel(EXCLUSIVE|FULLSCREEN)", hr);

    {
        struct { DWORD w, h, bpp; } tries[] = {
            { 640, 480, 8 }, { 800, 600, 8 }, { 1024, 768, 8 },
            { 640, 480, 16 }, { 640, 480, 32 }, { 320, 240, 24 }
        };
        int i, size = (int)(sizeof(tries) / sizeof(tries[0]));
        for (i = 0; i < size; i++) {
            char label[64];
            sprintf(label, "SetDisplayMode(%s)", mode_name(tries[i].w, tries[i].h, tries[i].bpp));
            hr = IDirectDraw_SetDisplayMode(dd1, tries[i].w, tries[i].h, tries[i].bpp);
            line(label, hr);
            if (SUCCEEDED(hr)) {
                DDSURFACEDESC dm;
                ZeroMemory(&dm, sizeof(dm)); dm.dwSize = sizeof(dm);
                if (SUCCEEDED(IDirectDraw_GetDisplayMode(dd1, &dm))) {
                    P("  current mode after success: %lux%lux%lu\n",
                      (unsigned long)dm.dwWidth, (unsigned long)dm.dwHeight,
                      (unsigned long)dm.ddpfPixelFormat.dwRGBBitCount);
                }
                IDirectDraw_RestoreDisplayMode(dd1);
            }
        }
    }

    /* ---------- 5) 主表面（独占 / 8bpp 首选，失败则当前模式） ---------- */
    hr = IDirectDraw_SetDisplayMode(dd1, 640, 480, 8);
    if (SUCCEEDED(hr)) {
        DDSURFACEDESC ddsd;
        ZeroMemory(&ddsd, sizeof(ddsd));
        ddsd.dwSize = sizeof(ddsd);
        ddsd.dwFlags = DDSD_CAPS;
        ddsd.ddsCaps.dwCaps = DDSCAPS_PRIMARYSURFACE;
        hr = IDirectDraw_CreateSurface(dd1, &ddsd, &surf, NULL);
        line("CreateSurface(PRIMARY, after 8bpp)", hr);
        if (SUCCEEDED(hr) && surf) {
            DDSURFACEDESC sc;
            ZeroMemory(&sc, sizeof(sc)); sc.dwSize = sizeof(sc);
            hr = IDirectDrawSurface_GetSurfaceDesc(surf, &sc);
            if (SUCCEEDED(hr)) dump_surface_desc("surface", &sc);
            {
                DDSURFACEDESC lk;
                ZeroMemory(&lk, sizeof(lk)); lk.dwSize = sizeof(lk);
                hr = IDirectDrawSurface_Lock(surf, NULL, &lk, DDLOCK_WAIT, NULL);
                line("Lock(PRIMARY, DDLOCK_WAIT)", hr);
                if (SUCCEEDED(hr)) {
                    P("  lpSurface=0x%08lX pitch=%ld w=%lu h=%lu bpp=%lu\n",
                      (unsigned long)(ULONG_PTR)lk.lpSurface, (long)lk.lPitch,
                      (unsigned long)lk.dwWidth, (unsigned long)lk.dwHeight,
                      (unsigned long)lk.ddpfPixelFormat.dwRGBBitCount);
                    if (lk.lpSurface) memset(lk.lpSurface, 0, 640 * 480);
                    line("Unlock(PRIMARY)", IDirectDrawSurface_Unlock(surf, NULL));
                }
            }
        }
    } else {
        line("SetDisplayMode(640,480,8) [for PRIMARY]", hr);
    }

    /* ---------- 6) 调色板 ---------- */
    {
        PALETTEENTRY pe[256];
        int i;
        for (i = 0; i < 256; i++) { pe[i].peRed = pe[i].peGreen = pe[i].peBlue = (BYTE)i; pe[i].peFlags = 0; }
        hr = IDirectDraw_CreatePalette(dd1, DDPCAPS_8BIT | DDPCAPS_ALLOW256, pe, &pal, NULL);
        line("CreatePalette(8bit, 256 entries)", hr);
        if (SUCCEEDED(hr) && pal) {
            line("Palette.SetEntries(0..255)", IDirectDrawPalette_SetEntries(pal, 0, 0, 256, pe));
            if (surf) line("Surface.SetPalette", IDirectDrawSurface_SetPalette(surf, pal));
        }
    }

    if (surf) { IDirectDrawSurface_Release(surf); surf = NULL; }
    IDirectDraw_RestoreDisplayMode(dd1);
    IDirectDraw_SetCooperativeLevel(dd1, NULL, DDSCL_NORMAL);

    /* ---------- 7) 普通合作级别：主表面 + 显式 8bpp 离屏表面 ---------- */
    hr = IDirectDraw_SetCooperativeLevel(dd1, hwnd, DDSCL_NORMAL);
    line("SetCooperativeLevel(NORMAL)", hr);
    {
        DDSURFACEDESC ddsd;
        ZeroMemory(&ddsd, sizeof(ddsd));
        ddsd.dwSize = sizeof(ddsd);
        ddsd.dwFlags = DDSD_CAPS;
        ddsd.ddsCaps.dwCaps = DDSCAPS_PRIMARYSURFACE;
        hr = IDirectDraw_CreateSurface(dd1, &ddsd, &surf, NULL);
        line("CreateSurface(PRIMARY, NORMAL)", hr);
        if (SUCCEEDED(hr) && surf) {
            DDSURFACEDESC sc;
            ZeroMemory(&sc, sizeof(sc)); sc.dwSize = sizeof(sc);
            if (SUCCEEDED(IDirectDrawSurface_GetSurfaceDesc(surf, &sc))) dump_surface_desc("normal surface", &sc);
            IDirectDrawSurface_Release(surf); surf = NULL;
        }
    }
    {
        DDSURFACEDESC ddsd;
        ZeroMemory(&ddsd, sizeof(ddsd));
        ddsd.dwSize = sizeof(ddsd);
        ddsd.dwFlags = DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PIXELFORMAT;
        ddsd.dwWidth = 640;
        ddsd.dwHeight = 480;
        ddsd.ddsCaps.dwCaps = DDSCAPS_OFFSCREENPLAIN | DDSCAPS_SYSTEMMEMORY;
        ddsd.ddpfPixelFormat.dwSize = sizeof(DDPIXELFORMAT);
        ddsd.ddpfPixelFormat.dwFlags = DDPF_PALETTEINDEXED8 | DDPF_RGB;
        ddsd.ddpfPixelFormat.dwRGBBitCount = 8;
        hr = IDirectDraw_CreateSurface(dd1, &ddsd, &surf, NULL);
        line("CreateSurface(640x480x8 OFFSCREEN, NORMAL)", hr);
        if (SUCCEEDED(hr) && surf) {
            DDSURFACEDESC lk;
            ZeroMemory(&lk, sizeof(lk)); lk.dwSize = sizeof(lk);
            if (SUCCEEDED(IDirectDrawSurface_Lock(surf, NULL, &lk, DDLOCK_WAIT, NULL))) {
                P("  offscreen lpSurface=0x%08lX pitch=%ld bpp=%lu\n",
                  (unsigned long)(ULONG_PTR)lk.lpSurface, (long)lk.lPitch,
                  (unsigned long)lk.ddpfPixelFormat.dwRGBBitCount);
                IDirectDrawSurface_Unlock(surf, NULL);
            }
            IDirectDrawSurface_Release(surf); surf = NULL;
        }
    }

    if (pal) { IDirectDrawPalette_Release(pal); pal = NULL; }
    if (dd4) { IDirectDraw4_Release(dd4); dd4 = NULL; }
    if (dd2) { IDirectDraw2_Release(dd2); dd2 = NULL; }
    if (dd1) { IDirectDraw_Release(dd1); dd1 = NULL; }

    P("screen after    : %ldx%ld\n", (long)GetSystemMetrics(SM_CXSCREEN), (long)GetSystemMetrics(SM_CYSCREEN));
    P("=== done ===\n");
    DestroyWindow(hwnd);
    return 0;
}
