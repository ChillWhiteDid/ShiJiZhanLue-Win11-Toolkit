/*
 * ddraw-proxy.c — 世纪战略（Tgs.exe）的 app-local DDRAW 假实现（P2 原型）
 *
 * 路线（已实测确认）：
 *   Tgs.exe 的 DDRAW.dll 导入表只有 DirectDrawCreate（直接导入，非 COM CoCreateInstance），
 *   所以《水浒传》那种 HKCU CLSID\DirectDraw\InprocServer32 的 COM 劫持对本作无效；
 *   把本 DLL 命名为 ddraw.dll 放到游戏目录（app-local）即可被优先加载（阶段 1 已验证）。
 *
 * 本文件（阶段 3）：不转发系统 ddraw，直接返回自造的 IDirectDraw4 / 表面 / clipper / palette。
 * 目的：先让游戏通过 SetDisplayMode / CreateSurface / Lock 等初始化，观察它真正要求什么；
 * 用 16bpp RGB565 内存主表面 + Unlock 时 StretchDIBits 呈现到游戏窗口。
 * 所有 vtable 方法都实现（未实现的行为打日志 + 返回 DD_OK），据此迭代。
 *
 * 构建：build\build-proxy.bat → bin\ddraw.dll（MinGW i686，导出名不带 @N）
 * 测试：复制 bin\ddraw.dll 到 out\game\ddraw.dll 运行原版，读 out\game\ddraw-proxy.log
 */

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <unknwn.h>
#include <ddraw.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <stdlib.h>

/* ---------------- 日志 ---------------- */
static HINSTANCE g_self = NULL;
static FILE     *g_log = NULL;
static LONG      g_inited = 0;

static void log_open(void)
{
    char path[MAX_PATH];
    DWORD n;
    if (g_log) return;
    n = GetModuleFileNameA(g_self, path, MAX_PATH);
    if (!n || n >= MAX_PATH) return;
    {
        char *p = strrchr(path, '\\');
        if (!p) return;
        strcpy(p + 1, "ddraw-proxy.log");
    }
    g_log = fopen(path, "a");
    if (g_log) fprintf(g_log, "=== ddraw-proxy(fake) attach pid=%lu ===\n", (unsigned long)GetCurrentProcessId());
}

static void pp(const char *fmt, ...)
{
    va_list ap;
    if (!g_log) return;
    va_start(ap, fmt);
    vfprintf(g_log, fmt, ap);
    va_end(ap);
    fputc('\n', g_log);
    fflush(g_log);
}

/* ---------------- GUID ---------------- */
static const GUID G_IUnknown            = { 0x00000000,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46} };
static const GUID G_IDirectDraw         = { 0x6C14DB80,0xA733,0x11CE,{0xA5,0x21,0x00,0x20,0xAF,0x0B,0xE5,0x60} };
static const GUID G_IDirectDraw2        = { 0xB3A6F3E0,0x2B43,0x11CF,{0xA2,0xDE,0x00,0xAA,0x00,0xB9,0x33,0x56} };
static const GUID G_IDirectDraw4        = { 0x9C59509A,0x39BD,0x11D1,{0x8C,0x4A,0x00,0xC0,0x4F,0xD9,0x30,0xC5} };
static const GUID G_IDirectDrawSurface  = { 0x6C14DB81,0xA733,0x11CE,{0xA5,0x21,0x00,0x20,0xAF,0x0B,0xE5,0x60} };
static const GUID G_IDirectDrawSurface2 = { 0x57805885,0x6ECC,0x11CF,{0x94,0x41,0xA8,0x23,0x03,0xC1,0x0E,0x27} };
static const GUID G_IDirectDrawSurface3 = { 0xDA044E00,0x69B2,0x11D0,{0xA1,0xD5,0x00,0xAA,0x00,0xB8,0xDF,0xBB} };
static const GUID G_IDirectDrawSurface4 = { 0x0B2B8630,0xAD35,0x11D0,{0x8E,0xA6,0x00,0x60,0x97,0x97,0xEA,0x5B} };
static const GUID G_IDirectDrawClipper  = { 0x6C14DB85,0xA733,0x11CE,{0xA5,0x21,0x00,0x20,0xAF,0x0B,0xE5,0x60} };
static const GUID G_IDirectDrawPalette  = { 0x6C14DB84,0xA733,0x11CE,{0xA5,0x21,0x00,0x20,0xAF,0x0B,0xE5,0x60} };

static int guid_eq(const GUID *a, const GUID *b)
{
    return a && b && memcmp(a, b, sizeof(GUID)) == 0;
}

/* ---------------- 对象结构 ---------------- */
typedef struct FakeDD FakeDD;
typedef struct FakeSurf FakeSurf;

struct FakeDD {
    void **vt;
    LONG   ref;
    HWND   hwnd;
    DWORD  mode_w, mode_h, mode_bpp;
    int    mode_set;
    FakeSurf *primary;
    FakeSurf *gdi_surface;
};

struct FakeSurf {
    void **vt;
    LONG   ref;
    FakeDD *dd;
    int    primary;
    DWORD  w, h, bpp;
    LONG   pitch;
    BYTE  *buf;
    BYTE  *conv;          /* 32bpp 转换缓冲 */
    int    locked;
    int    present_budget; /* 前 N 帧每帧都日志，之后每 60 帧一次 */
    unsigned long frames;
    void  *clipper;
    void  *palette;
    HWND   dc_hwnd;       /* GetDC 出去的窗口 */
};

typedef struct {
    void **vt;
    LONG   ref;
} FakeClip;

typedef struct {
    void **vt;
    LONG   ref;
    PALETTEENTRY entries[256];
    int    nentries;
} FakePal;

/* ---------------- 前向声明 ---------------- */
static HRESULT WINAPI dd_QueryInterface(void *self, const GUID *iid, void **out);
static ULONG   WINAPI dd_AddRef(void *self);
static ULONG   WINAPI dd_Release(void *self);
static HRESULT WINAPI dd_SetCooperativeLevel(void *self, HWND hwnd, DWORD flags);
static HRESULT WINAPI dd_SetDisplayMode(void *self, DWORD w, DWORD h, DWORD bpp, DWORD refresh, DWORD flags);
static HRESULT WINAPI dd_GetDisplayMode(void *self, DDSURFACEDESC2 *desc);
static HRESULT WINAPI dd_RestoreDisplayMode(void *self);
static HRESULT WINAPI dd_CreateSurface(void *self, DDSURFACEDESC2 *desc, void **out, IUnknown *outer);
static HRESULT WINAPI dd_CreateClipper(void *self, DWORD flags, void **out, IUnknown *outer);
static HRESULT WINAPI dd_CreatePalette(void *self, DWORD flags, PALETTEENTRY *entries, void **out, IUnknown *outer);
static HRESULT WINAPI dd_GetCaps(void *self, void *hal, void *hel);
static HRESULT WINAPI dd_GetGDISurface(void *self, void **out);
static HRESULT WINAPI dd_EnumDisplayModes(void *self, DWORD flags, DDSURFACEDESC2 *desc, void *ctx, void *cb);
static HRESULT WINAPI dd_GetAvailableVidMem(void *self, void *caps, DWORD *total, DWORD *free);
static HRESULT WINAPI dd_TestCooperativeLevel(void *self);
static HRESULT WINAPI dd_Initialize(void *self, GUID *guid);

static HRESULT WINAPI surf_QueryInterface(void *self, const GUID *iid, void **out);
static ULONG   WINAPI surf_AddRef(void *self);
static ULONG   WINAPI surf_Release(void *self);
static HRESULT WINAPI surf_GetSurfaceDesc(void *self, DDSURFACEDESC2 *desc);
static HRESULT WINAPI surf_Lock(void *self, RECT *rect, DDSURFACEDESC2 *desc, DWORD flags, HANDLE h);
static HRESULT WINAPI surf_Unlock(void *self, RECT *rect);
static HRESULT WINAPI surf_SetClipper(void *self, void *clip);
static HRESULT WINAPI surf_SetPalette(void *self, void *pal);
static HRESULT WINAPI surf_GetPalette(void *self, void **pal);
static HRESULT WINAPI surf_GetPixelFormat(void *self, DDPIXELFORMAT *pf);
static HRESULT WINAPI surf_GetDC(void *self, HDC *dc);
static HRESULT WINAPI surf_ReleaseDC(void *self, HDC dc);
static HRESULT WINAPI surf_IsLost(void *self);
static HRESULT WINAPI surf_Restore(void *self);
static HRESULT WINAPI surf_Blt(void *self, RECT *dest, void *src, RECT *srcrect, DWORD flags, void *fx);
static HRESULT WINAPI surf_BltFast(void *self, DWORD dx, DWORD dy, void *src, RECT *srcrect, DWORD flags);
static HRESULT WINAPI surf_Flip(void *self, void *dest, DWORD flags);

static HRESULT WINAPI clip_QueryInterface(void *self, const GUID *iid, void **out);
static ULONG   WINAPI clip_AddRef(void *self);
static ULONG   WINAPI clip_Release(void *self);
static HRESULT WINAPI clip_SetHWnd(void *self, DWORD flags, HWND hwnd);
static HRESULT WINAPI clip_GetHWnd(void *self, HWND *hwnd);
static HRESULT WINAPI clip_SetClipList(void *self, RGNDATA *rgndata, DWORD flags);
static HRESULT WINAPI clip_GetClipList(void *self, RECT *rect, RGNDATA *rgndata, DWORD *size);

static HRESULT WINAPI pal_QueryInterface(void *self, const GUID *iid, void **out);
static ULONG   WINAPI pal_AddRef(void *self);
static ULONG   WINAPI pal_Release(void *self);
static HRESULT WINAPI pal_GetCaps(void *self, DWORD *caps);
static HRESULT WINAPI pal_GetEntries(void *self, DWORD flags, DWORD start, DWORD count, PALETTEENTRY *entries);
static HRESULT WINAPI pal_SetEntries(void *self, DWORD flags, DWORD start, DWORD count, PALETTEENTRY *entries);
static HRESULT WINAPI pal_Initialize(void *self, void *dd, DWORD flags, PALETTEENTRY *entries);

/* ---------------- vtable ---------------- */
static void *g_dd_vt[28];
static void *g_surf_vt[45];
static void *g_clip_vt[9];
static void *g_pal_vt[7];

/* 通用 stub：按「参数个数（含 this）」生成，返回 DD_OK */
#define A1 void*p1
#define A2 A1,void*p2
#define A3 A2,void*p3
#define A4 A3,void*p4
#define A5 A4,void*p5
#define A6 A5,void*p6
#define STUB(name,n) static HRESULT WINAPI name(A##n) { pp("  " #name " [stub->DD_OK]"); return DD_OK; }

STUB(dd_Compact,1)
STUB(dd_DuplicateSurface,3)
STUB(dd_EnumSurfaces,5)
STUB(dd_FlipToGDISurface,1)
STUB(dd_GetFourCCCodes,3)
STUB(dd_GetMonitorFrequency,2)
STUB(dd_GetScanLine,2)
STUB(dd_GetVerticalBlankStatus,2)
STUB(dd_WaitForVerticalBlank,3)
STUB(dd_GetSurfaceFromDC,3)
STUB(dd_RestoreAllSurfaces,1)
STUB(dd_GetDeviceIdentifier,3)

STUB(surf_AddAttachedSurface,2)
STUB(surf_AddOverlayDirtyRect,2)
STUB(surf_BltBatch,4)
STUB(surf_DeleteAttachedSurface,3)
STUB(surf_EnumAttachedSurfaces,3)
STUB(surf_EnumOverlayZOrders,4)
STUB(surf_GetAttachedSurface,3)
STUB(surf_GetBltStatus,2)
STUB(surf_GetCaps,2)
STUB(surf_GetClipper,2)
STUB(surf_GetColorKey,3)STUB(surf_GetFlipStatus,2)
STUB(surf_GetOverlayPosition,3)
STUB(surf_Initialize,3)
STUB(surf_SetColorKey,3)
STUB(surf_SetOverlayPosition,3)
STUB(surf_UpdateOverlay,6)
STUB(surf_UpdateOverlayDisplay,2)
STUB(surf_UpdateOverlayZOrder,3)
STUB(surf_GetDDInterface,2)
STUB(surf_PageLock,2)
STUB(surf_PageUnlock,2)
STUB(surf_SetSurfaceDesc,3)
STUB(surf_SetPrivateData,5)
STUB(surf_GetPrivateData,4)
STUB(surf_FreePrivateData,2)
STUB(surf_GetUniquenessValue,2)
STUB(surf_ChangeUniquenessValue,1)

STUB(clip_Initialize,3)
STUB(clip_IsClipListChanged,2)

static void vts_init(void)
{
    if (g_dd_vt[0]) return;
    g_dd_vt[0x00/4] = (void *)dd_QueryInterface;
    g_dd_vt[0x04/4] = (void *)dd_AddRef;
    g_dd_vt[0x08/4] = (void *)dd_Release;
    g_dd_vt[0x0C/4] = (void *)dd_Compact;
    g_dd_vt[0x10/4] = (void *)dd_CreateClipper;
    g_dd_vt[0x14/4] = (void *)dd_CreatePalette;
    g_dd_vt[0x18/4] = (void *)dd_CreateSurface;
    g_dd_vt[0x1C/4] = (void *)dd_DuplicateSurface;
    g_dd_vt[0x20/4] = (void *)dd_EnumDisplayModes;
    g_dd_vt[0x24/4] = (void *)dd_EnumSurfaces;
    g_dd_vt[0x28/4] = (void *)dd_FlipToGDISurface;
    g_dd_vt[0x2C/4] = (void *)dd_GetCaps;
    g_dd_vt[0x30/4] = (void *)dd_GetDisplayMode;
    g_dd_vt[0x34/4] = (void *)dd_GetFourCCCodes;
    g_dd_vt[0x38/4] = (void *)dd_GetGDISurface;
    g_dd_vt[0x3C/4] = (void *)dd_GetMonitorFrequency;
    g_dd_vt[0x40/4] = (void *)dd_GetScanLine;
    g_dd_vt[0x44/4] = (void *)dd_GetVerticalBlankStatus;
    g_dd_vt[0x48/4] = (void *)dd_Initialize;
    g_dd_vt[0x4C/4] = (void *)dd_RestoreDisplayMode;
    g_dd_vt[0x50/4] = (void *)dd_SetCooperativeLevel;
    g_dd_vt[0x54/4] = (void *)dd_SetDisplayMode;
    g_dd_vt[0x58/4] = (void *)dd_WaitForVerticalBlank;
    g_dd_vt[0x5C/4] = (void *)dd_GetAvailableVidMem;
    g_dd_vt[0x60/4] = (void *)dd_GetSurfaceFromDC;
    g_dd_vt[0x64/4] = (void *)dd_RestoreAllSurfaces;
    g_dd_vt[0x68/4] = (void *)dd_TestCooperativeLevel;
    g_dd_vt[0x6C/4] = (void *)dd_GetDeviceIdentifier;

    g_surf_vt[0x00/4]  = (void *)surf_QueryInterface;
    g_surf_vt[0x04/4]  = (void *)surf_AddRef;
    g_surf_vt[0x08/4]  = (void *)surf_Release;
    g_surf_vt[0x0C/4]  = (void *)surf_AddAttachedSurface;
    g_surf_vt[0x10/4]  = (void *)surf_AddOverlayDirtyRect;
    g_surf_vt[0x14/4]  = (void *)surf_Blt;
    g_surf_vt[0x18/4]  = (void *)surf_BltBatch;
    g_surf_vt[0x1C/4]  = (void *)surf_BltFast;
    g_surf_vt[0x20/4]  = (void *)surf_DeleteAttachedSurface;
    g_surf_vt[0x24/4]  = (void *)surf_EnumAttachedSurfaces;
    g_surf_vt[0x28/4]  = (void *)surf_EnumOverlayZOrders;
    g_surf_vt[0x2C/4]  = (void *)surf_Flip;
    g_surf_vt[0x30/4]  = (void *)surf_GetAttachedSurface;
    g_surf_vt[0x34/4]  = (void *)surf_GetBltStatus;
    g_surf_vt[0x38/4]  = (void *)surf_GetCaps;
    g_surf_vt[0x3C/4]  = (void *)surf_GetClipper;
    g_surf_vt[0x40/4]  = (void *)surf_GetColorKey;
    g_surf_vt[0x44/4]  = (void *)surf_GetDC;
    g_surf_vt[0x48/4]  = (void *)surf_GetFlipStatus;
    g_surf_vt[0x4C/4]  = (void *)surf_GetOverlayPosition;
    g_surf_vt[0x50/4]  = (void *)surf_GetPalette;
    g_surf_vt[0x54/4]  = (void *)surf_GetPixelFormat;
    g_surf_vt[0x58/4]  = (void *)surf_GetSurfaceDesc;
    g_surf_vt[0x5C/4]  = (void *)surf_Initialize;
    g_surf_vt[0x60/4]  = (void *)surf_IsLost;
    g_surf_vt[0x64/4]  = (void *)surf_Lock;
    g_surf_vt[0x68/4]  = (void *)surf_ReleaseDC;
    g_surf_vt[0x6C/4]  = (void *)surf_Restore;
    g_surf_vt[0x70/4]  = (void *)surf_SetClipper;
    g_surf_vt[0x74/4]  = (void *)surf_SetColorKey;
    g_surf_vt[0x78/4]  = (void *)surf_SetOverlayPosition;
    g_surf_vt[0x7C/4]  = (void *)surf_SetPalette;
    g_surf_vt[0x80/4]  = (void *)surf_Unlock;
    g_surf_vt[0x84/4]  = (void *)surf_UpdateOverlay;
    g_surf_vt[0x88/4]  = (void *)surf_UpdateOverlayDisplay;
    g_surf_vt[0x8C/4]  = (void *)surf_UpdateOverlayZOrder;
    g_surf_vt[0x90/4]  = (void *)surf_GetDDInterface;
    g_surf_vt[0x94/4]  = (void *)surf_PageLock;
    g_surf_vt[0x98/4]  = (void *)surf_PageUnlock;
    g_surf_vt[0x9C/4]  = (void *)surf_SetSurfaceDesc;
    g_surf_vt[0xA0/4]  = (void *)surf_SetPrivateData;
    g_surf_vt[0xA4/4]  = (void *)surf_GetPrivateData;
    g_surf_vt[0xA8/4]  = (void *)surf_FreePrivateData;
    g_surf_vt[0xAC/4]  = (void *)surf_GetUniquenessValue;
    g_surf_vt[0xB0/4]  = (void *)surf_ChangeUniquenessValue;

    g_clip_vt[0x00/4] = (void *)clip_QueryInterface;
    g_clip_vt[0x04/4] = (void *)clip_AddRef;
    g_clip_vt[0x08/4] = (void *)clip_Release;
    g_clip_vt[0x0C/4] = (void *)clip_GetClipList;
    g_clip_vt[0x10/4] = (void *)clip_GetHWnd;
    g_clip_vt[0x14/4] = (void *)clip_Initialize;
    g_clip_vt[0x18/4] = (void *)clip_IsClipListChanged;
    g_clip_vt[0x1C/4] = (void *)clip_SetClipList;
    g_clip_vt[0x20/4] = (void *)clip_SetHWnd;

    g_pal_vt[0x00/4] = (void *)pal_QueryInterface;
    g_pal_vt[0x04/4] = (void *)pal_AddRef;
    g_pal_vt[0x08/4] = (void *)pal_Release;
    g_pal_vt[0x0C/4] = (void *)pal_GetCaps;
    g_pal_vt[0x10/4] = (void *)pal_GetEntries;
    g_pal_vt[0x14/4] = (void *)pal_Initialize;
    g_pal_vt[0x18/4] = (void *)pal_SetEntries;
}

/* ---------------- 工具 ---------------- */
static LONG g_surface_count = 0;
static LONG g_present_count = 0;

static void fill_surface_desc(FakeSurf *s, DDSURFACEDESC2 *d)
{
    DWORD size = d->dwSize;
    ZeroMemory(d, sizeof(*d));
    d->dwSize = size ? size : sizeof(DDSURFACEDESC2);
    d->dwFlags = DDSD_CAPS | DDSD_WIDTH | DDSD_HEIGHT | DDSD_PITCH | DDSD_PIXELFORMAT;
    d->dwWidth = s->w;
    d->dwHeight = s->h;
    d->lPitch = s->pitch;
    d->ddsCaps.dwCaps = s->primary ? DDSCAPS_PRIMARYSURFACE : (DDSCAPS_OFFSCREENPLAIN | DDSCAPS_SYSTEMMEMORY);
    d->ddpfPixelFormat.dwSize = sizeof(DDPIXELFORMAT);
    d->ddpfPixelFormat.dwFlags = DDPF_RGB;
    d->ddpfPixelFormat.dwRGBBitCount = s->bpp;
    if (s->bpp == 16) {
        d->ddpfPixelFormat.dwRBitMask = 0xF800;
        d->ddpfPixelFormat.dwGBitMask = 0x07E0;
        d->ddpfPixelFormat.dwBBitMask = 0x001F;
    } else if (s->bpp == 32) {
        d->ddpfPixelFormat.dwRBitMask = 0x00FF0000;
        d->ddpfPixelFormat.dwGBitMask = 0x0000FF00;
        d->ddpfPixelFormat.dwBBitMask = 0x000000FF;
    } else {
        d->ddpfPixelFormat.dwFlags = DDPF_PALETTEINDEXED8;
    }
    d->lpSurface = s->locked ? s->buf : NULL;
}

static void present_surface(FakeSurf *s)
{
    HWND hwnd = s->dd ? s->dd->hwnd : NULL;
    HDC dc;
    RECT rc;
    BITMAPINFO bmi;
    unsigned long i, n;
    if (!hwnd || !s->buf) return;
    n = s->w * s->h;
    if (!s->conv) s->conv = (BYTE *)malloc(n * 4);
    if (!s->conv) return;
    if (s->bpp == 16) {
        WORD *src = (WORD *)s->buf;
        DWORD *dst = (DWORD *)s->conv;
        for (i = 0; i < n; i++) {
            WORD v = src[i];
            DWORD r = (v >> 11) & 0x1F, g = (v >> 5) & 0x3F, b = v & 0x1F;
            dst[i] = ((r * 255 / 31)) | (((g * 255 / 63)) << 8) | (((b * 255 / 31)) << 16);
        }
    } else if (s->bpp == 32) {
        memcpy(s->conv, s->buf, n * 4);
    } else if (s->bpp == 8) {
        BYTE *src = s->buf;
        DWORD *dst = (DWORD *)s->conv;
        FakePal *pal = (FakePal *)s->palette;
        for (i = 0; i < n; i++) {
            BYTE idx = src[i];
            BYTE r = 0, g = 0, b = 0;
            if (pal) { r = pal->entries[idx].peRed; g = pal->entries[idx].peGreen; b = pal->entries[idx].peBlue; }
            else { r = g = b = idx; }
            dst[i] = (DWORD)r | ((DWORD)g << 8) | ((DWORD)b << 16);
        }
    } else return;

    dc = GetDC(hwnd);
    if (!dc) return;
    GetClientRect(hwnd, &rc);
    ZeroMemory(&bmi, sizeof(bmi));
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = (LONG)s->w;
    bmi.bmiHeader.biHeight = -(LONG)s->h;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;
    SetStretchBltMode(dc, COLORONCOLOR);
    StretchDIBits(dc, 0, 0, rc.right - rc.left, rc.bottom - rc.top, 0, 0, (int)s->w, (int)s->h,
                  s->conv, &bmi, DIB_RGB_COLORS, SRCCOPY);
    ReleaseDC(hwnd, dc);
    s->frames++;
    g_present_count++;
    if (s->present_budget > 0 || (s->frames % 120) == 0)
        pp("  [present] frame=%lu %lux%lu bpp=%lu window=%ldx%ld", s->frames,
           (unsigned long)s->w, (unsigned long)s->h, (unsigned long)s->bpp,
           (long)(rc.right - rc.left), (long)(rc.bottom - rc.top));
    if (s->present_budget > 0) s->present_budget--;
}

/* ---------------- IDirectDraw4 ---------------- */
static HRESULT WINAPI dd_QueryInterface(void *self, const GUID *iid, void **out)
{
    FakeDD *d = (FakeDD *)self;
    pp("IDirectDraw4::QueryInterface(%08lX-%04X-%04X-%02X%02X…)",
       (unsigned long)iid->Data1, iid->Data2, iid->Data3, iid->Data4[0], iid->Data4[1]);
    if (!out) return E_POINTER;
    if (guid_eq(iid, &G_IUnknown) || guid_eq(iid, &G_IDirectDraw) ||
        guid_eq(iid, &G_IDirectDraw2) || guid_eq(iid, &G_IDirectDraw4)) {
        d->ref++;
        *out = self;
        pp("  -> same object (ref=%ld)", (long)d->ref);
        return DD_OK;
    }
    *out = NULL;
    pp("  -> E_NOINTERFACE");
    return E_NOINTERFACE;
}

static ULONG WINAPI dd_AddRef(void *self) { return (ULONG)InterlockedIncrement(&((FakeDD *)self)->ref); }
static ULONG WINAPI dd_Release(void *self)
{
    FakeDD *d = (FakeDD *)self;
    LONG r = InterlockedDecrement(&d->ref);
    pp("IDirectDraw4::Release -> ref=%ld", (long)r);
    if (r == 0) free(d);
    return (ULONG)r;
}

static HRESULT WINAPI dd_Initialize(void *self, GUID *guid)
{
    (void)self; (void)guid;
    pp("IDirectDraw4::Initialize() -> DD_OK");
    return DD_OK;
}

static HRESULT WINAPI dd_SetCooperativeLevel(void *self, HWND hwnd, DWORD flags)
{
    FakeDD *d = (FakeDD *)self;
    d->hwnd = hwnd;
    pp("IDirectDraw4::SetCooperativeLevel(hwnd=%p flags=0x%lX) -> DD_OK", (void *)hwnd, (unsigned long)flags);
    return DD_OK;
}

static HRESULT WINAPI dd_SetDisplayMode(void *self, DWORD w, DWORD h, DWORD bpp, DWORD refresh, DWORD flags)
{
    FakeDD *d = (FakeDD *)self;
    d->mode_w = w; d->mode_h = h; d->mode_bpp = bpp; d->mode_set = 1;
    pp("IDirectDraw4::SetDisplayMode(%lu x %lu x %lu refresh=%lu flags=0x%lX) -> DD_OK（记录模式）",
       (unsigned long)w, (unsigned long)h, (unsigned long)bpp, (unsigned long)refresh, (unsigned long)flags);
    return DD_OK;
}

static HRESULT WINAPI dd_GetDisplayMode(void *self, DDSURFACEDESC2 *desc)
{
    FakeDD *d = (FakeDD *)self;
    DWORD size = desc->dwSize;
    ZeroMemory(desc, sizeof(*desc));
    desc->dwSize = size ? size : sizeof(DDSURFACEDESC2);
    desc->dwFlags = DDSD_WIDTH | DDSD_HEIGHT | DDSD_PIXELFORMAT;
    desc->dwWidth = d->mode_w ? d->mode_w : 640;
    desc->dwHeight = d->mode_h ? d->mode_h : 480;
    desc->ddpfPixelFormat.dwSize = sizeof(DDPIXELFORMAT);
    desc->ddpfPixelFormat.dwFlags = DDPF_RGB;
    desc->ddpfPixelFormat.dwRGBBitCount = d->mode_bpp ? d->mode_bpp : 16;
    if (desc->ddpfPixelFormat.dwRGBBitCount == 16) {
        desc->ddpfPixelFormat.dwRBitMask = 0xF800;
        desc->ddpfPixelFormat.dwGBitMask = 0x07E0;
        desc->ddpfPixelFormat.dwBBitMask = 0x001F;
    }
    pp("IDirectDraw4::GetDisplayMode() -> %lux%lux%lu",
       (unsigned long)desc->dwWidth, (unsigned long)desc->dwHeight,
       (unsigned long)desc->ddpfPixelFormat.dwRGBBitCount);
    return DD_OK;
}

static HRESULT WINAPI dd_RestoreDisplayMode(void *self)
{
    (void)self;
    pp("IDirectDraw4::RestoreDisplayMode() -> DD_OK");
    return DD_OK;
}

static FakeSurf *surface_new(FakeDD *dd, DWORD w, DWORD h, DWORD bpp, int primary)
{
    FakeSurf *s = (FakeSurf *)calloc(1, sizeof(FakeSurf));
    if (!s) return NULL;
    if (w == 0) w = 640;
    if (h == 0) h = 480;
    if (bpp == 0) bpp = primary ? (dd->mode_bpp ? dd->mode_bpp : 16) : 16;
    if (primary) {
        if (dd->mode_w) w = dd->mode_w;
        if (dd->mode_h) h = dd->mode_h;
        if (dd->mode_bpp) bpp = dd->mode_bpp;
    } else if (dd->mode_bpp == 16) {
        bpp = 16;
    }
    s->vt = g_surf_vt;
    s->ref = 1;
    s->dd = dd;
    s->primary = primary;
    s->w = w; s->h = h; s->bpp = bpp;
    s->pitch = (LONG)(w * (bpp / 8));
    s->buf = (BYTE *)calloc(1, (size_t)s->pitch * h + 16);
    if (!s->buf) { free(s); return NULL; }
    s->present_budget = primary ? 8 : 0;
    g_surface_count++;
    pp("  [new surface] %lux%lu bpp=%lu pitch=%ld primary=%d buf=%p (total=%ld)",
       (unsigned long)w, (unsigned long)h, (unsigned long)bpp, (long)s->pitch, primary,
       (void *)s->buf, (long)g_surface_count);
    return s;
}

static HRESULT WINAPI dd_CreateSurface(void *self, DDSURFACEDESC2 *desc, void **out, IUnknown *outer)
{
    FakeDD *d = (FakeDD *)self;
    DWORD caps, w, h, bpp;
    int primary;
    FakeSurf *s;
    (void)outer;
    if (!desc || !out) return DDERR_INVALIDPARAMS;
    caps = desc->ddsCaps.dwCaps;
    primary = (caps & DDSCAPS_PRIMARYSURFACE) ? 1 : 0;
    w = (desc->dwFlags & DDSD_WIDTH) ? desc->dwWidth : 0;
    h = (desc->dwFlags & DDSD_HEIGHT) ? desc->dwHeight : 0;
    bpp = (desc->dwFlags & DDSD_PIXELFORMAT) ? desc->ddpfPixelFormat.dwRGBBitCount : 0;
    pp("IDirectDraw4::CreateSurface(flags=0x%08lX %lux%lu bpp=%lu caps=0x%08lX)",
       (unsigned long)desc->dwFlags, (unsigned long)w, (unsigned long)h, (unsigned long)bpp, (unsigned long)caps);
    s = surface_new(d, w, h, bpp, primary);
    if (!s) return DDERR_OUTOFMEMORY;
    *out = s;
    if (primary) { if (d->primary) { /* 泄漏旧 primary（游戏只建一次） */ } d->primary = s; }
    return DD_OK;
}

static HRESULT WINAPI dd_CreateClipper(void *self, DWORD flags, void **out, IUnknown *outer)
{
    FakeClip *c;
    (void)self; (void)outer;
    c = (FakeClip *)calloc(1, sizeof(FakeClip));
    if (!c) return DDERR_OUTOFMEMORY;
    c->vt = g_clip_vt; c->ref = 1;
    *out = c;
    pp("IDirectDraw4::CreateClipper(flags=0x%lX) -> %p", (unsigned long)flags, (void *)c);
    return DD_OK;
}

static HRESULT WINAPI dd_CreatePalette(void *self, DWORD flags, PALETTEENTRY *entries, void **out, IUnknown *outer)
{
    FakePal *p;
    (void)self; (void)outer;
    p = (FakePal *)calloc(1, sizeof(FakePal));
    if (!p) return DDERR_OUTOFMEMORY;
    p->vt = g_pal_vt; p->ref = 1;
    if (entries) { memcpy(p->entries, entries, 256 * sizeof(PALETTEENTRY)); p->nentries = 256; }
    *out = p;
    pp("IDirectDraw4::CreatePalette(flags=0x%lX entries=%p)", (unsigned long)flags, (void *)entries);
    return DD_OK;
}

static HRESULT WINAPI dd_GetCaps(void *self, void *hal, void *hel)
{
    DDCAPS *h = (DDCAPS *)hal, *e = (DDCAPS *)hel;
    (void)self;
    if (h) { DWORD sz = h->dwSize; ZeroMemory(h, sizeof(DDCAPS)); h->dwSize = sz ? sz : sizeof(DDCAPS); h->dwCaps = DDCAPS_BLT | DDCAPS_BLTCOLORFILL | DDCAPS_BLTDEPTHFILL | DDCAPS_CANBLTSYSMEM; }
    if (e) { DWORD sz = e->dwSize; ZeroMemory(e, sizeof(DDCAPS)); e->dwSize = sz ? sz : sizeof(DDCAPS); e->dwCaps = DDCAPS_BLT | DDCAPS_BLTCOLORFILL | DDCAPS_BLTDEPTHFILL | DDCAPS_CANBLTSYSMEM; }
    pp("IDirectDraw4::GetCaps() -> DD_OK");
    return DD_OK;
}

static HRESULT WINAPI dd_GetGDISurface(void *self, void **out)
{
    FakeDD *d = (FakeDD *)self;
    (void)d;
    if (out) *out = d->primary;
    pp("IDirectDraw4::GetGDISurface() -> %p", (void *)(out ? *out : NULL));
    return DD_OK;
}

static HRESULT WINAPI dd_EnumDisplayModes(void *self, DWORD flags, DDSURFACEDESC2 *desc, void *ctx, void *cb)
{
    FakeDD *d = (FakeDD *)self;
    DDSURFACEDESC2 md;
    LPDDENUMMODESCALLBACK2 fn = (LPDDENUMMODESCALLBACK2)cb;
    DWORD size;
    (void)flags; (void)desc;
    pp("IDirectDraw4::EnumDisplayModes(cb=%p) -> 回调 %lu x %lu x %lu", cb,
       (unsigned long)(d->mode_w ? d->mode_w : 640), (unsigned long)(d->mode_h ? d->mode_h : 480),
       (unsigned long)(d->mode_bpp ? d->mode_bpp : 16));
    if (fn) {
        ZeroMemory(&md, sizeof(md)); md.dwSize = sizeof(md);
        md.dwFlags = DDSD_WIDTH | DDSD_HEIGHT | DDSD_PIXELFORMAT;
        md.dwWidth = d->mode_w ? d->mode_w : 640;
        md.dwHeight = d->mode_h ? d->mode_h : 480;
        md.ddpfPixelFormat.dwSize = sizeof(DDPIXELFORMAT);
        md.ddpfPixelFormat.dwFlags = DDPF_RGB;
        md.ddpfPixelFormat.dwRGBBitCount = d->mode_bpp ? d->mode_bpp : 16;
        if (md.ddpfPixelFormat.dwRGBBitCount == 16) {
            md.ddpfPixelFormat.dwRBitMask = 0xF800;
            md.ddpfPixelFormat.dwGBitMask = 0x07E0;
            md.ddpfPixelFormat.dwBBitMask = 0x001F;
        }
        size = 0;
        fn(&md, ctx);
    }
    return DD_OK;
}

static HRESULT WINAPI dd_GetAvailableVidMem(void *self, void *caps, DWORD *total, DWORD *free)
{
    (void)self; (void)caps;
    if (total) *total = 64u * 1024 * 1024;
    if (free) *free = 64u * 1024 * 1024;
    pp("IDirectDraw4::GetAvailableVidMem() -> 64MB");
    return DD_OK;
}

static HRESULT WINAPI dd_TestCooperativeLevel(void *self)
{
    (void)self;
    return DD_OK;
}

/* ---------------- Surface ---------------- */
static HRESULT WINAPI surf_QueryInterface(void *self, const GUID *iid, void **out)
{
    FakeSurf *s = (FakeSurf *)self;
    pp("Surface::QueryInterface(%08lX-%04X-%04X…)", (unsigned long)iid->Data1, iid->Data2, iid->Data3);
    if (!out) return E_POINTER;
    if (guid_eq(iid, &G_IUnknown) || guid_eq(iid, &G_IDirectDrawSurface) ||
        guid_eq(iid, &G_IDirectDrawSurface2) || guid_eq(iid, &G_IDirectDrawSurface3) ||
        guid_eq(iid, &G_IDirectDrawSurface4)) {
        s->ref++; *out = self; return DD_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI surf_AddRef(void *self) { return (ULONG)InterlockedIncrement(&((FakeSurf *)self)->ref); }
static ULONG WINAPI surf_Release(void *self)
{
    FakeSurf *s = (FakeSurf *)self;
    LONG r = InterlockedDecrement(&s->ref);
    pp("Surface::Release -> ref=%ld", (long)r);
    if (r == 0) { free(s->buf); free(s->conv); free(s); }
    return (ULONG)r;
}

static HRESULT WINAPI surf_GetSurfaceDesc(void *self, DDSURFACEDESC2 *desc)
{
    FakeSurf *s = (FakeSurf *)self;
    if (!desc) return DDERR_INVALIDPARAMS;
    fill_surface_desc(s, desc);
    pp("Surface::GetSurfaceDesc() -> %lux%lu bpp=%lu", (unsigned long)s->w, (unsigned long)s->h, (unsigned long)s->bpp);
    return DD_OK;
}

static HRESULT WINAPI surf_Lock(void *self, RECT *rect, DDSURFACEDESC2 *desc, DWORD flags, HANDLE h)
{
    FakeSurf *s = (FakeSurf *)self;
    (void)rect; (void)h;
    if (!desc) return DDERR_INVALIDPARAMS;
    fill_surface_desc(s, desc);
    desc->lpSurface = s->buf;
    s->locked = 1;
    pp("Surface::Lock(flags=0x%lX) -> %lux%lu bpp=%lu pitch=%ld lpSurface=%p",
       (unsigned long)flags, (unsigned long)s->w, (unsigned long)s->h, (unsigned long)s->bpp,
       (long)s->pitch, (void *)s->buf);
    return DD_OK;
}

static HRESULT WINAPI surf_Unlock(void *self, RECT *rect)
{
    FakeSurf *s = (FakeSurf *)self;
    (void)rect;
    s->locked = 0;
    if (s->frames < 8 || (s->frames % 120) == 0)
        pp("Surface::Unlock(%s %lux%lu)", s->primary ? "PRIMARY" : "offscreen",
           (unsigned long)s->w, (unsigned long)s->h);
    if (s->primary) present_surface(s);
    return DD_OK;
}

static HRESULT WINAPI surf_SetClipper(void *self, void *clip)
{
    FakeSurf *s = (FakeSurf *)self;
    s->clipper = clip;
    pp("Surface::SetClipper(%p)", clip);
    return DD_OK;
}
static HRESULT WINAPI surf_SetPalette(void *self, void *pal)
{
    FakeSurf *s = (FakeSurf *)self;
    s->palette = pal;
    pp("Surface::SetPalette(%p)", pal);
    return DD_OK;
}
static HRESULT WINAPI surf_GetPalette(void *self, void **pal)
{
    FakeSurf *s = (FakeSurf *)self;
    if (pal) *pal = s->palette;
    return DD_OK;
}
static HRESULT WINAPI surf_GetPixelFormat(void *self, DDPIXELFORMAT *pf)
{
    FakeSurf *s = (FakeSurf *)self;
    DWORD size = pf->dwSize;
    ZeroMemory(pf, sizeof(*pf));
    pf->dwSize = size ? size : sizeof(*pf);
    pf->dwFlags = DDPF_RGB;
    pf->dwRGBBitCount = s->bpp;
    if (s->bpp == 16) { pf->dwRBitMask = 0xF800; pf->dwGBitMask = 0x07E0; pf->dwBBitMask = 0x001F; }
    return DD_OK;
}
static HRESULT WINAPI surf_GetDC(void *self, HDC *dc)
{
    FakeSurf *s = (FakeSurf *)self;
    HWND hwnd = s->dd ? s->dd->hwnd : NULL;
    pp("Surface::GetDC() hwnd=%p", (void *)hwnd);
    if (!hwnd || !dc) return DDERR_GENERIC;
    *dc = GetDC(hwnd);
    s->dc_hwnd = hwnd;
    return *dc ? DD_OK : DDERR_GENERIC;
}
static HRESULT WINAPI surf_ReleaseDC(void *self, HDC dc)
{
    FakeSurf *s = (FakeSurf *)self;
    pp("Surface::ReleaseDC(%p)", (void *)dc);
    if (s->dc_hwnd && dc) ReleaseDC(s->dc_hwnd, dc);
    s->dc_hwnd = NULL;
    return DD_OK;
}
static HRESULT WINAPI surf_IsLost(void *self)
{
    (void)self;
    return DD_OK;
}
static HRESULT WINAPI surf_Restore(void *self)
{
    (void)self;
    pp("Surface::Restore() -> DD_OK");
    return DD_OK;
}

/* 把 src 的矩形复制到 dst 的矩形（支持 16bpp/32bpp；bpp 不同时做简单转换） */
static void blit_copy(FakeSurf *dst, RECT *dest_rect, FakeSurf *src, RECT *src_rect)
{
    int sx = src_rect ? (int)src_rect->left : 0;
    int sy = src_rect ? (int)src_rect->top : 0;
    int sw = src_rect ? (int)(src_rect->right - src_rect->left) : (int)src->w;
    int sh = src_rect ? (int)(src_rect->bottom - src_rect->top) : (int)src->h;
    int dx = dest_rect ? (int)dest_rect->left : 0;
    int dy = dest_rect ? (int)dest_rect->top : 0;
    int y;
    if (sw <= 0 || sh <= 0) return;
    if (sx < 0) { sw += sx; dx -= sx; sx = 0; }
    if (sy < 0) { sh += sy; dy -= sy; sy = 0; }
    if (sx + sw > (int)src->w) sw = (int)src->w - sx;
    if (sy + sh > (int)src->h) sh = (int)src->h - sy;
    if (dx < 0) { sw += dx; sx -= dx; dx = 0; }
    if (dy < 0) { sh += dy; sy -= dy; dy = 0; }
    if (dx + sw > (int)dst->w) sw = (int)dst->w - dx;
    if (dy + sh > (int)dst->h) sh = (int)dst->h - dy;
    if (sw <= 0 || sh <= 0) return;

    if (dst->bpp == src->bpp) {
        int bytes = (int)(dst->bpp / 8);
        for (y = 0; y < sh; y++)
            memcpy(dst->buf + (size_t)(dy + y) * dst->pitch + (size_t)dx * bytes,
                   src->buf + (size_t)(sy + y) * src->pitch + (size_t)sx * bytes,
                   (size_t)sw * bytes);
    } else if (dst->bpp == 32 && src->bpp == 16) {
        DWORD *drow;
        WORD *srow;
        int x;
        for (y = 0; y < sh; y++) {
            drow = (DWORD *)(dst->buf + (size_t)(dy + y) * dst->pitch) + dx;
            srow = (WORD *)(src->buf + (size_t)(sy + y) * src->pitch) + sx;
            for (x = 0; x < sw; x++) {
                WORD v = srow[x];
                DWORD r = (v >> 11) & 0x1F, g = (v >> 5) & 0x3F, b = v & 0x1F;
                drow[x] = (r * 255 / 31) | ((g * 255 / 63) << 8) | ((b * 255 / 31) << 16);
            }
        }
    }
}

static HRESULT WINAPI surf_Blt(void *self, RECT *dest, void *src, RECT *srcrect, DWORD flags, void *fx)
{
    FakeSurf *d = (FakeSurf *)self;
    FakeSurf *s = (FakeSurf *)src;
    (void)flags; (void)fx;
    pp("Surface::Blt(dest=%p src=%p srcRect=%p) primary(dst)=%d", (void *)dest, src, (void *)srcrect, d->primary);
    if (s) blit_copy(d, dest, s, srcrect);
    if (d->primary) present_surface(d);
    return DD_OK;
}

static HRESULT WINAPI surf_BltFast(void *self, DWORD dx, DWORD dy, void *src, RECT *srcrect, DWORD flags)
{
    FakeSurf *d = (FakeSurf *)self;
    FakeSurf *s = (FakeSurf *)src;
    RECT dr;
    (void)flags;
    dr.left = (LONG)dx; dr.top = (LONG)dy;
    dr.right = (LONG)dx + (srcrect ? (srcrect->right - srcrect->left) : (LONG)(s ? s->w : 0));
    dr.bottom = (LONG)dy + (srcrect ? (srcrect->bottom - srcrect->top) : (LONG)(s ? s->h : 0));
    pp("Surface::BltFast(dx=%lu dy=%lu src=%p) primary(dst)=%d", (unsigned long)dx, (unsigned long)dy, src, d->primary);
    if (s) blit_copy(d, &dr, s, srcrect);
    if (d->primary) present_surface(d);
    return DD_OK;
}

static HRESULT WINAPI surf_Flip(void *self, void *dest, DWORD flags)
{
    FakeSurf *d = (FakeSurf *)self;
    (void)dest; (void)flags;
    pp("Surface::Flip(dest=%p) primary=%d", dest, d->primary);
    if (d->primary) present_surface(d);
    return DD_OK;
}

/* ---------------- Clipper ---------------- */
static HRESULT WINAPI clip_QueryInterface(void *self, const GUID *iid, void **out)
{
    FakeClip *c = (FakeClip *)self;
    if (!out) return E_POINTER;
    if (guid_eq(iid, &G_IUnknown) || guid_eq(iid, &G_IDirectDrawClipper)) { c->ref++; *out = self; return DD_OK; }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI clip_AddRef(void *self) { return (ULONG)InterlockedIncrement(&((FakeClip *)self)->ref); }
static ULONG WINAPI clip_Release(void *self)
{
    FakeClip *c = (FakeClip *)self;
    LONG r = InterlockedDecrement(&c->ref);
    if (r == 0) free(c);
    return (ULONG)r;
}
static HRESULT WINAPI clip_SetHWnd(void *self, DWORD flags, HWND hwnd)
{
    (void)self;
    pp("Clipper::SetHWnd(flags=0x%lX hwnd=%p)", (unsigned long)flags, (void *)hwnd);
    return DD_OK;
}
static HRESULT WINAPI clip_GetHWnd(void *self, HWND *hwnd)
{
    (void)self;
    if (hwnd) *hwnd = NULL;
    pp("Clipper::GetHWnd()");
    return DD_OK;
}
static HRESULT WINAPI clip_SetClipList(void *self, RGNDATA *rgndata, DWORD flags)
{
    (void)self;
    pp("Clipper::SetClipList(rgndata=%p flags=0x%lX)", (void *)rgndata, (unsigned long)flags);
    return DD_OK;
}
static HRESULT WINAPI clip_GetClipList(void *self, RECT *rect, RGNDATA *rgndata, DWORD *size)
{
    (void)self;
    pp("Clipper::GetClipList()");
    if (size) *size = 0;
    return DD_OK;
}

/* ---------------- Palette ---------------- */
static HRESULT WINAPI pal_QueryInterface(void *self, const GUID *iid, void **out)
{
    FakePal *p = (FakePal *)self;
    if (!out) return E_POINTER;
    if (guid_eq(iid, &G_IUnknown) || guid_eq(iid, &G_IDirectDrawPalette)) { p->ref++; *out = self; return DD_OK; }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI pal_AddRef(void *self) { return (ULONG)InterlockedIncrement(&((FakePal *)self)->ref); }
static ULONG WINAPI pal_Release(void *self)
{
    FakePal *p = (FakePal *)self;
    LONG r = InterlockedDecrement(&p->ref);
    if (r == 0) free(p);
    return (ULONG)r;
}
static HRESULT WINAPI pal_GetCaps(void *self, DWORD *caps)
{
    (void)self;
    if (caps) *caps = DDPCAPS_8BIT | DDPCAPS_ALLOW256;
    return DD_OK;
}
static HRESULT WINAPI pal_GetEntries(void *self, DWORD flags, DWORD start, DWORD count, PALETTEENTRY *entries)
{
    FakePal *p = (FakePal *)self;
    DWORD i;
    (void)flags;
    if (!entries) return DDERR_INVALIDPARAMS;
    for (i = 0; i < count && start + i < 256; i++) entries[i] = p->entries[start + i];
    return DD_OK;
}
static HRESULT WINAPI pal_SetEntries(void *self, DWORD flags, DWORD start, DWORD count, PALETTEENTRY *entries)
{
    FakePal *p = (FakePal *)self;
    DWORD i;
    (void)flags;
    pp("Palette::SetEntries(start=%lu count=%lu)", (unsigned long)start, (unsigned long)count);
    if (!entries) return DDERR_INVALIDPARAMS;
    for (i = 0; i < count && start + i < 256; i++) p->entries[start + i] = entries[i];
    p->nentries = 256;
    return DD_OK;
}
static HRESULT WINAPI pal_Initialize(void *self, void *dd, DWORD flags, PALETTEENTRY *entries)
{
    FakePal *p = (FakePal *)self;
    (void)dd; (void)flags;
    if (entries) { memcpy(p->entries, entries, 256 * sizeof(PALETTEENTRY)); p->nentries = 256; }
    return DD_OK;
}

/* ---------------- 导出 ---------------- */
/*
 * 只把 Tgs.exe 自己的 DirectDrawCreate 换成假对象；进程内其它模块（MCI/AVI 的
 * msvfw32/quartz 等）仍转发给系统 ddraw —— 否则 AVI 播放器拿不到真 DirectDraw 会卡住。
 */
static HMODULE g_real = NULL;
static void *g_real_create = NULL;
static void *g_real_create_ex = NULL;
static void *g_real_create_clipper = NULL;
static void *g_real_enum_a = NULL;
static void *g_real_enum_w = NULL;
static void *g_real_enum_ex_a = NULL;
static void *g_real_enum_ex_w = NULL;

static void real_load(void)
{
    if (g_real) return;
    g_real = LoadLibraryW(L"C:\\Windows\\SysWOW64\\ddraw.dll");
    if (!g_real) g_real = LoadLibraryW(L"ddraw.dll");
    if (g_real) {
        g_real_create = (void *)GetProcAddress(g_real, "DirectDrawCreate");
        g_real_create_ex = (void *)GetProcAddress(g_real, "DirectDrawCreateEx");
        g_real_create_clipper = (void *)GetProcAddress(g_real, "DirectDrawCreateClipper");
        g_real_enum_a = (void *)GetProcAddress(g_real, "DirectDrawEnumerateA");
        g_real_enum_w = (void *)GetProcAddress(g_real, "DirectDrawEnumerateW");
        g_real_enum_ex_a = (void *)GetProcAddress(g_real, "DirectDrawEnumerateExA");
        g_real_enum_ex_w = (void *)GetProcAddress(g_real, "DirectDrawEnumerateExW");
    }
}

static void log_stack(const char *tag)
{
    typedef USHORT (WINAPI *PFN_CAP)(ULONG, ULONG, void **, PULONG);
    static PFN_CAP cap = NULL;
    void *frames[8];
    USHORT n = 0, i;
    if (!cap) cap = (PFN_CAP)GetProcAddress(GetModuleHandleA("kernel32.dll"), "RtlCaptureStackBackTrace");
    pp("  [stack] %s:", tag);
    if (!cap) { pp("    (no RtlCaptureStackBackTrace)"); return; }
    n = cap(1, 8, frames, NULL);
    for (i = 0; i < n; i++) {
        MEMORY_BASIC_INFORMATION mbi;
        char path[MAX_PATH] = "";
        if (VirtualQuery(frames[i], &mbi, sizeof(mbi)) != 0)
            GetModuleFileNameA((HMODULE)mbi.AllocationBase, path, MAX_PATH);
        pp("    #%u %p %s+0x%lX", (unsigned)i, frames[i], path,
           (unsigned long)((DWORD_PTR)frames[i] - (DWORD_PTR)mbi.AllocationBase));
    }
}

static int call_from_game(void *return_address)
{
    MEMORY_BASIC_INFORMATION mbi;
    char path[MAX_PATH];
    int game = 0;
    path[0] = 0;
    if (!return_address) return 1;
    if (VirtualQuery(return_address, &mbi, sizeof(mbi)) != 0)
        GetModuleFileNameA((HMODULE)mbi.AllocationBase, path, MAX_PATH);
    if (strstr(path, "Tgs.exe") || strstr(path, "Tgs.EXE") || strstr(path, "tgs.exe")) game = 1;
    /* DWM8And16BitMitigation 的 shim 会把游戏的 DirectDrawCreate 转到 apphelp.dll 的 thunk：
     * 实测调用栈/行为证明它就是游戏那次调用，必须同样返回假对象，否则游戏拿到真 ddraw 又失败。 */
    if (strstr(path, "apphelp.dll") || strstr(path, "APPHELP.DLL")) game = 1;
    pp("  caller ret=%p module='%s' -> %s", return_address, path, game ? "GAME/SHIM(fake)" : "非游戏(转发真 ddraw)");
    if (!game) log_stack("非游戏调用");
    return game;
}

static HRESULT fake_create(GUID *lpGUID, LPDIRECTDRAW *lplpDD, IUnknown *pUnkOuter)
{
    FakeDD *d;
    (void)lpGUID; (void)pUnkOuter;
    if (!lplpDD) return DDERR_INVALIDPARAMS;
    d = (FakeDD *)calloc(1, sizeof(FakeDD));
    if (!d) return DDERR_OUTOFMEMORY;
    d->vt = g_dd_vt;
    d->ref = 1;
    d->mode_w = 640; d->mode_h = 480; d->mode_bpp = 16;
    *lplpDD = (LPDIRECTDRAW)d;
    pp("DirectDrawCreate -> fake IDirectDraw4 %p", (void *)d);
    return DD_OK;
}

__declspec(dllexport) HRESULT WINAPI DirectDrawCreate(GUID *lpGUID, LPDIRECTDRAW *lplpDD, IUnknown *pUnkOuter)
{
    void *ret = __builtin_return_address(0);
    int game;
    if (InterlockedCompareExchange(&g_inited, 1, 0) == 0) { log_open(); vts_init(); }
    game = call_from_game(ret);
    if (game) return fake_create(lpGUID, lplpDD, pUnkOuter);
    {
        typedef HRESULT (WINAPI *F)(GUID *, LPDIRECTDRAW *, IUnknown *);
        real_load();
        pp("DirectDrawCreate -> 转发给系统 ddraw");
        if (!g_real_create) return E_FAIL;
        return ((F)g_real_create)(lpGUID, lplpDD, pUnkOuter);
    }
}

__declspec(dllexport) HRESULT WINAPI DirectDrawCreateEx(GUID *lpGUID, LPVOID *lplpDD, REFIID iid, IUnknown *pUnkOuter)
{
    void *ret = __builtin_return_address(0);
    if (InterlockedCompareExchange(&g_inited, 1, 0) == 0) { log_open(); vts_init(); }
    if (call_from_game(ret)) return fake_create(lpGUID, (LPDIRECTDRAW *)lplpDD, pUnkOuter);
    {
        typedef HRESULT (WINAPI *F)(GUID *, LPVOID *, REFIID, IUnknown *);
        real_load();
        pp("DirectDrawCreateEx -> 转发给系统 ddraw");
        if (!g_real_create_ex) return E_FAIL;
        return ((F)g_real_create_ex)(lpGUID, lplpDD, iid, pUnkOuter);
    }
}

__declspec(dllexport) HRESULT WINAPI DirectDrawCreateClipper(DWORD flags, LPDIRECTDRAWCLIPPER *out, IUnknown *outer)
{
    typedef HRESULT (WINAPI *F)(DWORD, LPDIRECTDRAWCLIPPER *, IUnknown *);
    real_load();
    pp("DirectDrawCreateClipper -> 转发给系统 ddraw");
    if (!g_real_create_clipper) return E_FAIL;
    return ((F)g_real_create_clipper)(flags, out, outer);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateA(LPDDENUMCALLBACKA cb, LPVOID ctx)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKA, LPVOID);
    real_load();
    if (!g_real_enum_a) return E_FAIL;
    return ((F)g_real_enum_a)(cb, ctx);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateW(LPDDENUMCALLBACKW cb, LPVOID ctx)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKW, LPVOID);
    real_load();
    if (!g_real_enum_w) return E_FAIL;
    return ((F)g_real_enum_w)(cb, ctx);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateExA(LPDDENUMCALLBACKEXA cb, LPVOID ctx, DWORD flags)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKEXA, LPVOID, DWORD);
    real_load();
    if (!g_real_enum_ex_a) return E_FAIL;
    return ((F)g_real_enum_ex_a)(cb, ctx, flags);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateExW(LPDDENUMCALLBACKEXW cb, LPVOID ctx, DWORD flags)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKEXW, LPVOID, DWORD);
    real_load();
    if (!g_real_enum_ex_w) return E_FAIL;
    return ((F)g_real_enum_ex_w)(cb, ctx, flags);
}
