/*
 * tgs-hooks.c — M1 示范 hook：链式接住游戏导入的 GetSystemMetrics
 *
 * 为什么选它当 M1 示范：
 *   REA 证据：Tgs.exe 全程序只有一处 GetSystemMetrics 调用点（VA 0x43C9D4，
 *   所在函数 FUN_0043C9D0），而 ddraw.dll 代理已经在自己的 DllMain 里把它替换成
 *   强制分辨率的 hook_GetSystemMetrics。本模块加载较晚（由代理加载），于是会在
 *   “代理 hook”之上再串一层：
 *       游戏代码 -> 本模块(透传/计数) -> ddraw 代理(强制分辨率) -> user32
 *   M1 只做透传 + 计数，用来验证 M2 分辨率改造要用的链式机制成立；
 *   M2 再在这里实现 16:9 / 分辨率策略，不需要再动加载机制。
 *
 * 行为约定（M1）：除了写日志和计数，返回值与调用序完全不变。
 */

#include "tgs-hook.h"
#include <string.h>

/* ---------------- 诊断：GFX 调用追踪（M3 定位选中框绘制路径用） ----------------
 * 工程债 #8：所有细粒度诊断统一受 TGS_DEBUG=1 总开关约束。
 * TGS_DEBUG=1 且 TGS_HOOK_TRACE_GFX=1 时，把游戏对 GDI 线/像素/画笔 API 的调用记进
 * tgs-hook.log，带调用点返回地址（游戏内 VA）与参数。默认关闭（正式运行零开销）。
 * 日志上限 GFX_MAX 行，避免长时间运行爆盘。 */
#define GFX_MAX 120000
static int g_trace_gfx = 0;
static LONG g_gfx_count = 0;

static int global_debug_on(void)
{
    static int v = -1;
    if (v < 0) {
        char b[8];
        DWORD n = GetEnvironmentVariableA("TGS_DEBUG", b, (DWORD)sizeof(b));
        v = (n == 1 && b[0] == '1') ? 1 : 0;
    }
    return v;
}

static int trace_on(void)
{
    char b[16];
    DWORD n;
    if (!global_debug_on()) return 0;        /* 总开关关闭时不看细粒度开关 */
    n = GetEnvironmentVariableA("TGS_HOOK_TRACE_GFX", b, (DWORD)sizeof(b));
    if (!n || n >= (DWORD)sizeof(b)) return 0;
    return (b[0] == '1' && b[1] == 0) ? 1 : 0;
}

#define GFX_HEAD(tag) do { \
    if (g_gfx_count < GFX_MAX) { \
        g_gfx_count++; \
        TgsLog("GFX " tag " ret=%p", __builtin_return_address(0)); \
    } \
} while (0)

typedef HGDIOBJ (WINAPI *PFN_CreatePen)(int, int, COLORREF);
typedef HGDIOBJ (WINAPI *PFN_SelectObject)(HDC, HGDIOBJ);
typedef BOOL (WINAPI *PFN_MoveToEx)(HDC, int, int, LPPOINT);
typedef BOOL (WINAPI *PFN_LineTo)(HDC, int, int);
typedef COLORREF (WINAPI *PFN_SetPixel)(HDC, int, int, COLORREF);
typedef COLORREF (WINAPI *PFN_GetPixel)(HDC, int, int);
typedef int (WINAPI *PFN_SetROP2)(HDC, int);
typedef HDC (WINAPI *PFN_GetDC)(HWND);

static PFN_CreatePen g_real_CreatePen = NULL;
static PFN_SelectObject g_real_SelectObject = NULL;
static PFN_MoveToEx g_real_MoveToEx = NULL;
static PFN_LineTo g_real_LineTo = NULL;
static PFN_SetPixel g_real_SetPixel = NULL;
static PFN_GetPixel g_real_GetPixel = NULL;
static PFN_SetROP2 g_real_SetROP2 = NULL;
static PFN_GetDC g_real_GetDC = NULL;

static HGDIOBJ WINAPI tr_CreatePen(int style, int width, COLORREF color)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreatePen(style=%d w=%d color=%06lX) ret=%p", style, width,
               (unsigned long)color, __builtin_return_address(0));
    }
    return g_real_CreatePen(style, width, color);
}
static HGDIOBJ WINAPI tr_SelectObject(HDC dc, HGDIOBJ obj)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX SelectObject(dc=%p obj=%p) ret=%p", (void *)dc, (void *)obj,
               __builtin_return_address(0));
    }
    return g_real_SelectObject(dc, obj);
}
static BOOL WINAPI tr_MoveToEx(HDC dc, int x, int y, LPPOINT old)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX MoveToEx(dc=%p x=%d y=%d) ret=%p", (void *)dc, x, y,
               __builtin_return_address(0));
    }
    return g_real_MoveToEx(dc, x, y, old);
}
static BOOL WINAPI tr_LineTo(HDC dc, int x, int y)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX LineTo(dc=%p x=%d y=%d) ret=%p", (void *)dc, x, y,
               __builtin_return_address(0));
    }
    return g_real_LineTo(dc, x, y);
}
static COLORREF WINAPI tr_SetPixel(HDC dc, int x, int y, COLORREF c)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX SetPixel(dc=%p x=%d y=%d color=%06lX) ret=%p", (void *)dc, x, y,
               (unsigned long)c, __builtin_return_address(0));
    }
    return g_real_SetPixel(dc, x, y, c);
}
static COLORREF WINAPI tr_GetPixel(HDC dc, int x, int y)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX GetPixel(dc=%p x=%d y=%d) ret=%p", (void *)dc, x, y,
               __builtin_return_address(0));
    }
    return g_real_GetPixel(dc, x, y);
}
static int WINAPI tr_SetROP2(HDC dc, int rop)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX SetROP2(dc=%p rop=%d) ret=%p", (void *)dc, rop,
               __builtin_return_address(0));
    }
    return g_real_SetROP2(dc, rop);
}
static HDC WINAPI tr_GetDC(HWND hwnd)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX GetDC(hwnd=%p) ret=%p", (void *)hwnd, __builtin_return_address(0));
    }
    return g_real_GetDC(hwnd);
}

/* ---- 扩展追踪（M4 地图栅格定位）：覆盖 M3 时没追到的 GDI 图元 ---- */
typedef BOOL  (WINAPI *PFN_Polyline)(HDC, const POINT *, int);
typedef BOOL  (WINAPI *PFN_Polygon)(HDC, const POINT *, int);
typedef BOOL  (WINAPI *PFN_BitBlt)(HDC,int,int,int,int,HDC,int,int,DWORD);
typedef BOOL  (WINAPI *PFN_StretchBlt)(HDC,int,int,int,int,HDC,int,int,int,int,DWORD);
typedef BOOL  (WINAPI *PFN_PatBlt)(HDC,int,int,int,int,DWORD);
typedef int   (WINAPI *PFN_FillRect)(HDC,const RECT*,HBRUSH);
typedef COLORREF (WINAPI *PFN_SetTextColor)(HDC,COLORREF);
typedef COLORREF (WINAPI *PFN_SetBkColor)(HDC,COLORREF);
typedef HGDIOBJ (WINAPI *PFN_CreateSolidBrush)(COLORREF);
typedef HGDIOBJ (WINAPI *PFN_CreateHatchBrush)(int,COLORREF);
typedef HGDIOBJ (WINAPI *PFN_CreatePatternBrush)(HBITMAP);
typedef HBITMAP (WINAPI *PFN_CreateCompatibleBitmap)(HDC,int,int);
typedef HDC   (WINAPI *PFN_CreateCompatibleDC)(HDC);

static PFN_Polyline g_real_Polyline = NULL;
static PFN_Polygon g_real_Polygon = NULL;
static PFN_BitBlt g_real_BitBlt = NULL;
static PFN_StretchBlt g_real_StretchBlt = NULL;
static PFN_PatBlt g_real_PatBlt = NULL;
static PFN_FillRect g_real_FillRect = NULL;
static PFN_SetTextColor g_real_SetTextColor = NULL;
static PFN_SetBkColor g_real_SetBkColor = NULL;
static PFN_CreateSolidBrush g_real_CreateSolidBrush = NULL;
static PFN_CreateHatchBrush g_real_CreateHatchBrush = NULL;
static PFN_CreatePatternBrush g_real_CreatePatternBrush = NULL;
static PFN_CreateCompatibleBitmap g_real_CreateCompatibleBitmap = NULL;
static PFN_CreateCompatibleDC g_real_CreateCompatibleDC = NULL;

static BOOL WINAPI tr_Polyline(HDC dc, const POINT *pts, int n)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX Polyline(dc=%p n=%d p0=%d,%d pN=%d,%d) ret=%p", (void *)dc, n,
               n > 0 ? pts[0].x : 0, n > 0 ? pts[0].y : 0,
               n > 0 ? pts[n-1].x : 0, n > 0 ? pts[n-1].y : 0,
               __builtin_return_address(0));
    }
    return g_real_Polyline(dc, pts, n);
}
static BOOL WINAPI tr_Polygon(HDC dc, const POINT *pts, int n)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX Polygon(dc=%p n=%d p0=%d,%d pN=%d,%d) ret=%p", (void *)dc, n,
               n > 0 ? pts[0].x : 0, n > 0 ? pts[0].y : 0,
               n > 0 ? pts[n-1].x : 0, n > 0 ? pts[n-1].y : 0,
               __builtin_return_address(0));
    }
    return g_real_Polygon(dc, pts, n);
}
static BOOL WINAPI tr_BitBlt(HDC d,int x,int y,int w,int h,HDC s,int sx,int sy,DWORD rop)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX BitBlt(dst=%p %dx%d %d,%d src=%p %d,%d rop=%08lX) ret=%p",
               (void *)d, w, h, x, y, (void *)s, sx, sy, (unsigned long)rop,
               __builtin_return_address(0));
    }
    return g_real_BitBlt(d,x,y,w,h,s,sx,sy,rop);
}
static BOOL WINAPI tr_StretchBlt(HDC d,int x,int y,int w,int h,HDC s,int sx,int sy,int sw,int sh,DWORD rop)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX StretchBlt(dst=%p %dx%d %d,%d src=%p %dx%d %d,%d rop=%08lX) ret=%p",
               (void *)d, w, h, x, y, (void *)s, sw, sh, sx, sy, (unsigned long)rop,
               __builtin_return_address(0));
    }
    return g_real_StretchBlt(d,x,y,w,h,s,sx,sy,sw,sh,rop);
}
static BOOL WINAPI tr_PatBlt(HDC dc,int x,int y,int w,int h,DWORD rop)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX PatBlt(dc=%p %dx%d %d,%d rop=%08lX) ret=%p", (void *)dc, w, h, x, y,
               (unsigned long)rop, __builtin_return_address(0));
    }
    return g_real_PatBlt(dc,x,y,w,h,rop);
}
static int WINAPI tr_FillRect(HDC dc, const RECT *r, HBRUSH br)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX FillRect(dc=%p rect=%d,%d,%d,%d br=%p) ret=%p", (void *)dc,
               r ? r->left : 0, r ? r->top : 0, r ? r->right : 0, r ? r->bottom : 0,
               (void *)br, __builtin_return_address(0));
    }
    return g_real_FillRect(dc,r,br);
}
static COLORREF WINAPI tr_SetTextColor(HDC dc, COLORREF c)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX SetTextColor(dc=%p color=%06lX) ret=%p", (void *)dc, (unsigned long)c,
               __builtin_return_address(0));
    }
    return g_real_SetTextColor(dc,c);
}
static COLORREF WINAPI tr_SetBkColor(HDC dc, COLORREF c)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX SetBkColor(dc=%p color=%06lX) ret=%p", (void *)dc, (unsigned long)c,
               __builtin_return_address(0));
    }
    return g_real_SetBkColor(dc,c);
}
static HGDIOBJ WINAPI tr_CreateSolidBrush(COLORREF c)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreateSolidBrush(color=%06lX) ret=%p", (unsigned long)c,
               __builtin_return_address(0));
    }
    return g_real_CreateSolidBrush(c);
}
static HGDIOBJ WINAPI tr_CreateHatchBrush(int style, COLORREF c)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreateHatchBrush(style=%d color=%06lX) ret=%p", style, (unsigned long)c,
               __builtin_return_address(0));
    }
    return g_real_CreateHatchBrush(style,c);
}
static HGDIOBJ WINAPI tr_CreatePatternBrush(HBITMAP bm)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreatePatternBrush(bmp=%p) ret=%p", (void *)bm, __builtin_return_address(0));
    }
    return g_real_CreatePatternBrush(bm);
}
static HBITMAP WINAPI tr_CreateCompatibleBitmap(HDC dc, int w, int h)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreateCompatibleBitmap(dc=%p %dx%d) ret=%p", (void *)dc, w, h,
               __builtin_return_address(0));
    }
    return g_real_CreateCompatibleBitmap(dc,w,h);
}
static HDC WINAPI tr_CreateCompatibleDC(HDC dc)
{
    if (g_gfx_count < GFX_MAX) {
        g_gfx_count++;
        TgsLog("GFX CreateCompatibleDC(dc=%p) ret=%p", (void *)dc, __builtin_return_address(0));
    }
    return g_real_CreateCompatibleDC(dc);
}

static void install_gfx_trace(HMODULE game)
{
    TgsIatHook(game, "GDI32.dll", "CreatePen", (void *)tr_CreatePen, (void **)&g_real_CreatePen);
    TgsIatHook(game, "GDI32.dll", "SelectObject", (void *)tr_SelectObject, (void **)&g_real_SelectObject);
    TgsIatHook(game, "GDI32.dll", "MoveToEx", (void *)tr_MoveToEx, (void **)&g_real_MoveToEx);
    TgsIatHook(game, "GDI32.dll", "LineTo", (void *)tr_LineTo, (void **)&g_real_LineTo);
    TgsIatHook(game, "GDI32.dll", "SetPixel", (void *)tr_SetPixel, (void **)&g_real_SetPixel);
    TgsIatHook(game, "GDI32.dll", "GetPixel", (void *)tr_GetPixel, (void **)&g_real_GetPixel);
    TgsIatHook(game, "GDI32.dll", "SetROP2", (void *)tr_SetROP2, (void **)&g_real_SetROP2);
    TgsIatHook(game, "USER32.dll", "GetDC", (void *)tr_GetDC, (void **)&g_real_GetDC);
    /* 扩展图元（地图栅格定位用） */
    TgsIatHook(game, "GDI32.dll", "Polyline", (void *)tr_Polyline, (void **)&g_real_Polyline);
    TgsIatHook(game, "GDI32.dll", "Polygon", (void *)tr_Polygon, (void **)&g_real_Polygon);
    TgsIatHook(game, "GDI32.dll", "BitBlt", (void *)tr_BitBlt, (void **)&g_real_BitBlt);
    TgsIatHook(game, "GDI32.dll", "StretchBlt", (void *)tr_StretchBlt, (void **)&g_real_StretchBlt);
    TgsIatHook(game, "GDI32.dll", "PatBlt", (void *)tr_PatBlt, (void **)&g_real_PatBlt);
    TgsIatHook(game, "USER32.dll", "FillRect", (void *)tr_FillRect, (void **)&g_real_FillRect);
    TgsIatHook(game, "GDI32.dll", "SetTextColor", (void *)tr_SetTextColor, (void **)&g_real_SetTextColor);
    TgsIatHook(game, "GDI32.dll", "SetBkColor", (void *)tr_SetBkColor, (void **)&g_real_SetBkColor);
    TgsIatHook(game, "GDI32.dll", "CreateSolidBrush", (void *)tr_CreateSolidBrush, (void **)&g_real_CreateSolidBrush);
    TgsIatHook(game, "GDI32.dll", "CreateHatchBrush", (void *)tr_CreateHatchBrush, (void **)&g_real_CreateHatchBrush);
    TgsIatHook(game, "GDI32.dll", "CreatePatternBrush", (void *)tr_CreatePatternBrush, (void **)&g_real_CreatePatternBrush);
    TgsIatHook(game, "GDI32.dll", "CreateCompatibleBitmap", (void *)tr_CreateCompatibleBitmap, (void **)&g_real_CreateCompatibleBitmap);
    TgsIatHook(game, "GDI32.dll", "CreateCompatibleDC", (void *)tr_CreateCompatibleDC, (void **)&g_real_CreateCompatibleDC);
}

/* 包装宏：把 g_gfx_count 上限检查统一到所有 tr_ 前缀函数（GFX_MAX 行） */

static int (WINAPI *g_gsm_orig)(int) = NULL;
static LONG g_gsm_calls = 0;
static int  g_gsm_chained = 0;
static int  g_debug = 0;

/* ---------------- M2：分辨率策略 ----------------
 * 逻辑层接管 GetSystemMetrics 的屏幕类索引：TGS_RES（WxH，缺省回退 TGS_SCREEN）。
 * 与呈现层（ddraw 代理）使用同一变量，保证“游戏请求的分辨率 / 代理创建的表面 /
 * 窗口与鼠标坐标换算”三者一致。16:9 的分辨率（1280x720/1600x900/1920x1080）由
 * start-game.ps1 -Screen 传入；这里做范围校验与日志。 */
static int g_res_w = 0;
static int g_res_h = 0;
static int g_res_logged = 0;

static void load_resolution(void)
{
    char name[32];
    char buf[64];
    DWORD n;
    int w = 0, h = 0, i = 0;
    strcpy(name, "TGS_RES");
    n = GetEnvironmentVariableA(name, buf, (DWORD)sizeof(buf));
    if (!n || n >= (DWORD)sizeof(buf)) {
        strcpy(name, "TGS_SCREEN");
        n = GetEnvironmentVariableA(name, buf, (DWORD)sizeof(buf));
    }
    if (!n || n >= (DWORD)sizeof(buf)) return;
    while (buf[i] >= '0' && buf[i] <= '9') { w = w * 10 + (buf[i] - '0'); i++; }
    if (buf[i] != 'x' && buf[i] != 'X') return;
    i++;
    while (buf[i] >= '0' && buf[i] <= '9') { h = h * 10 + (buf[i] - '0'); i++; }
    if (w < 320 || h < 240 || w > 4096 || h > 4096) {
        TgsLog("分辨率策略: 忽略非法值 %s=%s（允许 320x240..4096x4096）", name, buf);
        return;
    }
    g_res_w = w;
    g_res_h = h;
    TgsLog("分辨率策略: 采用 %dx%d（来源 %s，宽高比 %.2f）", w, h, name, (double)w / (double)h);
}

static int WINAPI hook_GetSystemMetrics(int index)
{
    int v;
    LONG n;
    int override_val = 0;
    v = g_gsm_orig ? g_gsm_orig(index) : 0;
    if (g_res_w > 0 && g_res_h > 0) {
        switch (index) {
        case 0:  case 16: case 78: case 61:   /* CXSCREEN/CXFULLSCREEN/CXVIRTUALSCREEN */
            override_val = g_res_w;
            break;
        case 1:  case 17: case 79: case 62:   /* CYSCREEN/CYFULLSCREEN/CYVIRTUALSCREEN */
            override_val = g_res_h;
            break;
        default:
            break;
        }
        if (override_val && !g_res_logged) {
            g_res_logged = 1;
            TgsLog("分辨率策略生效: GetSystemMetrics(idx=%d) -> %d（16:9=%s）",
                   index, override_val,
                   (g_res_w * 9 == g_res_h * 16) ? "是" : "否");
        }
    }
    if (override_val) v = override_val;
    n = InterlockedIncrement(&g_gsm_calls);
    if (n <= 16 || g_debug) {
        TgsLog("示范 hook GetSystemMetrics(idx=%d) -> %d  [call #%ld, %s]",
               index, v, (long)n,
               g_gsm_chained ? "链式: 代理 -> user32" : "直接替换 user32");
    }
    return v;
}

static int debug_on(void)
{
    char b[16];
    DWORD n = GetEnvironmentVariableA("TGS_HOOK_DEBUG", b, (DWORD)sizeof(b));
    if (!n || n >= (DWORD)sizeof(b)) return 0;
    return (b[0] == '1' && b[1] == 0) ? 1 : 0;
}

int TgsHooks_InstallAll(void)
{
    HMODULE user32;
    void *real_gsm;
    int rc;

    g_debug = debug_on();
    g_trace_gfx = trace_on();
    load_resolution();
    user32 = GetModuleHandleA("user32.dll");
    real_gsm = user32 ? (void *)GetProcAddress(user32, "GetSystemMetrics") : NULL;
    if (g_trace_gfx) {
        install_gfx_trace(GetModuleHandleA(NULL));
        TgsLog("GFX 追踪已开启（TGS_HOOK_TRACE_GFX=1，上限 %d 行）", GFX_MAX);
    }
    rc = TgsIatHook(GetModuleHandleA(NULL), "USER32.dll", "GetSystemMetrics",
                    (void *)hook_GetSystemMetrics, (void **)&g_gsm_orig);
    if (rc != 0) {
        TgsLog("[FAIL] 示范 hook GetSystemMetrics 安装失败 rc=%d", rc);
        return rc;
    }
    g_gsm_chained = (g_gsm_orig != NULL && (void *)g_gsm_orig != real_gsm);
    TgsLog("示范 hook 已安装: 原地址=%p, user32 原函数=%p, 链式=%s",
           (void *)g_gsm_orig, real_gsm,
           g_gsm_chained ? "是（已叠在 ddraw 代理 hook 之上）" : "否（直接替换 user32）");
    return 0;
}

long TgsHooks_GetSystemMetricsCalls(void)
{
    return (long)g_gsm_calls;
}
