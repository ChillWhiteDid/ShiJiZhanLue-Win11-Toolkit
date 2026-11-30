/*
 * ddraw-proxy.c — 世纪战略（Tgs.exe）的 app-local DDRAW 假实现（P2 原型）
 *
 * 路线（已实测确认）：
 *   Tgs.exe 的 DDRAW.dll 导入表只有 DirectDrawCreate（直接导入，非 COM CoCreateInstance），
 *   所以 COM 层 HKCU CLSID\DirectDraw\InprocServer32 劫持对本作无效（本作直接导入 DirectDrawCreate）；
 *   把本 DLL 命名为 ddraw.dll 放到游戏目录（app-local）即可被优先加载（阶段 1 已验证）。
 *
 * 本文件（阶段 3）：不转发系统 ddraw，直接返回自造的 IDirectDraw4 / 表面 / clipper / palette。
 * 目的：先让游戏通过 SetDisplayMode / CreateSurface / Lock 等初始化，观察它真正要求什么；
 * 用 16bpp RGB565 内存主表面 + Unlock 时 StretchDIBits 呈现到游戏窗口。
 * 所有 vtable 方法都实现（未实现的行为打日志 + 返回 DD_OK），据此迭代。
 *
 * 构建：build\build-proxy.bat → bin\ddraw.dll（MinGW i686，导出名不带 @N）
 * 测试：复制 bin\ddraw.dll 到 out\game\ddraw.dll 运行原版，读 <TGS_ARTIFACT_DIR>\logs\ddraw-proxy.log
 *       （tools\start-game.ps1 默认把产物目录设为仓库 tmp\；未设置时日志落在 DLL 同目录）
 */

#define _WIN32_WINNT 0x0601
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

/* 应用版本（与 tgs-hook 的 TGS_HOOK_VERSION、git tag、GitHub Release 标题三处一致） */
#define TGS_PROXY_VERSION "1.0"
#include <unknwn.h>
#include <ddraw.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <stdlib.h>

/* ---------------- 日志（UTF-8，带 BOM） ---------------- */
static HINSTANCE g_self = NULL;
static FILE     *g_log = NULL;
static LONG      g_inited = 0;

/* 诊断总开关（工程债 #8）：只有 TGS_DEBUG=1 时，下面各细粒度诊断开关才生效。
 * 这样正式运行完全不产生诊断日志/不装硬件断点，调试时一个变量全开。 */
static int debug_enabled(void)
{
    static int v = -1;
    if (v < 0) {
        char b[8];
        DWORD n = GetEnvironmentVariableA("TGS_DEBUG", b, (DWORD)sizeof(b));
        v = (n == 1 && b[0] == '1') ? 1 : 0;
    }
    return v;
}

/* 工程债 #9：游戏侧路径/模块名来自 ANSI API（系统代码页），日志统一写 UTF-8；
 * 这里把 ANSI 转成 UTF-8 再交给 pp()。环形缓冲够 pp() 单行内多次 %s 使用。 */
static const char *ansi_to_utf8(const char *ansi)
{
    static char bufs[4][1024];
    static int idx = 0;
    char *out;
    WCHAR wbuf[512];
    int wlen;
    out = bufs[idx = (idx + 1) & 3];
    if (!ansi) return "";
    wlen = MultiByteToWideChar(CP_ACP, 0, ansi, -1, wbuf, 512);
    if (wlen <= 0 ||
        WideCharToMultiByte(CP_UTF8, 0, wbuf, -1, out, 1023, NULL, NULL) <= 0) {
        strncpy(out, ansi, 1023);
        out[1023] = 0;
    }
    return out;
}

static void log_open(void)
{
    char path[MAX_PATH];
    DWORD n;
    const char *ad;
    if (g_log) return;
    ad = getenv("TGS_ARTIFACT_DIR");   /* 统一产物目录：<TGS_ARTIFACT_DIR>\logs\ddraw-proxy.log */
    if (ad && ad[0]) {
        char dir[MAX_PATH];
        CreateDirectoryA(ad, NULL);
        sprintf(dir, "%s\\logs", ad);
        CreateDirectoryA(dir, NULL);
        sprintf(path, "%s\\ddraw-proxy.log", dir);
    } else {
        n = GetModuleFileNameA(g_self, path, MAX_PATH);
        if (!n || n >= MAX_PATH) return;
        {
            char *p = strrchr(path, '\\');
            if (!p) return;
            strcpy(p + 1, "ddraw-proxy.log");
        }
    }
    g_log = fopen(path, "ab");
    if (g_log) {
        long sz;
        fseek(g_log, 0, SEEK_END);
        sz = ftell(g_log);
        if (sz == 0) fwrite("\xEF\xBB\xBF", 1, 3, g_log);   /* UTF-8 BOM，便于记事本/PowerShell 正确识别 */
        fprintf(g_log, "=== ddraw-proxy(fake) attach pid=%lu ===\n", (unsigned long)GetCurrentProcessId());
        fprintf(g_log, "=== ShiJiZhanLue Win11 Toolkit v%s (ddraw proxy) ===\n", TGS_PROXY_VERSION);
        fflush(g_log);
    }
}

static void pp(const char *fmt, ...)
{
    va_list ap;
    if (!g_log) return;
    fprintf(g_log, "[%llu] ", (unsigned long long)GetTickCount64());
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

/* ---------------- 分辨率/放大（GetSystemMetrics/GetCursorPos 钩子） ---------------- */
typedef int (WINAPI *PFN_GetSystemMetrics)(int);
static PFN_GetSystemMetrics g_real_gsm = NULL;
static int g_force_screen_w = 0;
static int g_force_screen_h = 0;
static int g_gsm_logged = 0;

/* 画面放大：游戏逻辑固定 640x480，代理把窗口放大 N 倍并把鼠标坐标反向换算，
   这样 UI 布局保持 640x480 设计、显示时按整数倍放大。 */
typedef BOOL (WINAPI *PFN_GetCursorPos)(LPPOINT);
static PFN_GetCursorPos g_real_gcp = NULL;
static int  g_scale = 1;
static HWND g_game_hwnd = NULL;
static int  g_border = 0;   /* 是否给游戏窗口加标题栏/边框 */
static int  g_center = 1;   /* 是否居中显示 */
static int  g_clip = 1;     /* 是否把系统鼠标限制在游戏客户区内 */
static int  g_debug_blit = 0; /* 调试：记录每次 Blt/BltFast 的矩形 */
static int  g_dpi_aware = 0;  /* 实验：让游戏进程 DPI-aware（窗口不走 125% 合成缩放） */

static void apply_dpi_awareness(void)
{
    HMODULE u = GetModuleHandleA("user32.dll");
    typedef BOOL (WINAPI *PFN_SetCtx)(HANDLE);
    typedef BOOL (WINAPI *PFN_SetAware)(void);
    PFN_SetCtx setctx;
    PFN_SetAware setaware;
    if (!g_dpi_aware || !u) return;
    setctx = (PFN_SetCtx)GetProcAddress(u, "SetProcessDpiAwarenessContext");
    if (setctx && setctx((HANDLE)-4)) return;      /* PER_MONITOR_AWARE_V2 */
    if (setctx && setctx((HANDLE)-3)) return;      /* PER_MONITOR_AWARE */
    setaware = (PFN_SetAware)GetProcAddress(u, "SetProcessDPIAware");
    if (setaware) setaware();
}
static int  g_mode_w = 0;   /* 最近一次 SetDisplayMode 的逻辑宽高（用于识别视频/标题的低分辨率阶段） */
static int  g_mode_h = 0;

/* 视频/标题等 GDI 全屏绘制：游戏用 SetDIBitsToDevice 直接画到窗口 DC，
   在放大后的窗口里会停在左上角；这里按客户区大小整体拉伸。 */
typedef int (WINAPI *PFN_SetDIBitsToDevice)(HDC, int, int, DWORD, DWORD, int, int, UINT, UINT, const void *, const BITMAPINFO *, UINT);
typedef int (WINAPI *PFN_StretchDIBits)(HDC, int, int, int, int, int, int, int, int, const void *, const BITMAPINFO *, UINT, DWORD);
typedef HWND (WINAPI *PFN_GetWindowFromDC)(HDC);
static PFN_SetDIBitsToDevice g_real_setdibits = NULL;
static PFN_StretchDIBits g_stretchdibits = NULL;
static PFN_GetWindowFromDC g_gwdc = NULL;
static int g_dib_scaled_logged = 0;

/* 诊断（M3 定位选中框绘制路径）：TGS_DEBUG=1 且 TGS_TRACE_OPS=1 时记录 surface 操作的
   调用点，用来确认选中框是走 Lock 直写 / Blt / BltFast / GetDC 哪条路径、由哪段游戏代码发起。 */
static int g_trace_ops = 0;
static int g_trace_ops_read = 0;
static long g_trace_ops_n = 0;
#define TRACE_OPS_MAX 200000
static int trace_ops_on(void)
{
    if (!debug_enabled()) return 0;          /* 工程债 #8：总开关关闭时零开销 */
    if (!g_trace_ops_read) {
        char b[8];
        DWORD n = GetEnvironmentVariableA("TGS_TRACE_OPS", b, (DWORD)sizeof(b));
        g_trace_ops = (n == 1 && b[0] == '1') ? 1 : 0;
        g_trace_ops_read = 1;
    }
    return g_trace_ops;
}

/* ---------------- 诊断（M3）：硬件写断点定位选中框绘制代码 ----------------
 * TGS_WATCH_MARKER=1 时：进入关卡后扫描 1024x768 表面里的红色标记像素；找到疑似选中框
 * 标记后，在刚被写入的那个像素地址装硬件写断点（Dr0，写触发）。下一帧同一地址再被写时
 * 触发 #DB，记录写入指令 EIP 与栈，用于静态定位游戏绘制选中框的函数。
 * 只用于诊断，默认关闭；命中后自动拆除断点。 */
static int g_watch_marker = 0;
static int g_watch_marker_read = 0;
static int g_watch_installed = 0;
static LONG g_watch_hits = 0;
static void *g_watch_veh = NULL;
static DWORD g_watch_start_tick = 0;
static int g_watch_arm_mode = 0;          /* 2 = 预先武装模式 */
static int g_watch_px = 725, g_watch_py = 115;   /* 预武装监控的表面像素（TGS_WATCH_PIXEL 覆盖） */
static int g_watch_armed_n = 0;
static void *g_watch_armed_surf[4];
static DWORD g_watch_armed_addr[4];
static void log_stack(const char *tag);

static LONG CALLBACK watch_veh(EXCEPTION_POINTERS *ep)
{
    CONTEXT *ctx;
    DWORD *sp;
    int i;
    static DWORD seen_eip[24];
    static int seen_n = 0;
    int is_new = 0;
    if (!ep || !ep->ExceptionRecord || !ep->ContextRecord) return EXCEPTION_CONTINUE_SEARCH;
    if (ep->ExceptionRecord->ExceptionCode != (DWORD)EXCEPTION_SINGLE_STEP) return EXCEPTION_CONTINUE_SEARCH;
    ctx = ep->ContextRecord;
    if (!g_log) log_open();
    if (g_watch_hits < 50000) {
        DWORD eax = (DWORD)ctx->Eax, edx = (DWORD)ctx->Edx, ecx = (DWORD)ctx->Ecx;
        DWORD ebx = (DWORD)ctx->Ebx, esi = (DWORD)ctx->Esi, edi = (DWORD)ctx->Edi;
        unsigned word = (unsigned)(ebx & 0xFFFF);
        int color_hit = (word == 0x7C00 || word == 0x7FE0 || word == 0xF800 || word == 0xFFE0);
        g_watch_hits++;
        for (i = 0; i < seen_n; i++) if (seen_eip[i] == (DWORD)(DWORD_PTR)ctx->Eip) break;
        if (i == seen_n && seen_n < 24) { seen_eip[seen_n++] = (DWORD)(DWORD_PTR)ctx->Eip; is_new = 1; }
        pp("WATCH hit#%ld eip=%p wx=%04lX edx=%08lX ecx=%08lX ebx=%08lX eax=%08lX esi=%08lX edi=%08lX ebp=%08lX%s%s",
           (long)g_watch_hits, (void *)ctx->Eip, (unsigned long)word, (unsigned long)edx,
           (unsigned long)ecx, (unsigned long)ebx, (unsigned long)eax,
           (unsigned long)ctx->Esi, (unsigned long)ctx->Edi, (unsigned long)ctx->Ebp,
           is_new ? " (new)" : "", color_hit ? " (COLOR)" : "");
        if (is_new || color_hit) {
            int dump = color_hit ? 24 : 24;
            sp = (DWORD *)(DWORD_PTR)ctx->Esp;
            for (i = 0; i < dump; i++) pp("  WATCH stack[%d] = %08lX", i, (unsigned long)sp[i]);
            if (color_hit) {
                unsigned short *src = (unsigned short *)(DWORD_PTR)(ecx - 24);
                int k;
                pp("  WATCH COLOR src words @%p:", (void *)(DWORD_PTR)(ecx - 24));
                for (k = 0; k < 64; k++) pp("    src[%d] = %04X", k, (unsigned)src[k]);
                /* 精灵对象：函数入口处 MOV [ESP+0x10], ECX -> 当前栈 sp[4] */
                {
                    DWORD obj = sp[4];
                    pp("  WATCH SPRITE obj=%08lX", (unsigned long)obj);
                    if (obj > 0x00400000 && obj < 0x80000000) {
                        DWORD *o = (DWORD *)(DWORD_PTR)obj;
                        DWORD rt = o[6];
                        pp("    obj[0]=%08lX obj[1]=%08lX obj[2]=%08lX obj[3]=%08lX",
                           (unsigned long)o[0], (unsigned long)o[1], (unsigned long)o[2], (unsigned long)o[3]);
                        pp("    obj[4]=%08lX obj[5]=%08lX rowTable=%08lX obj[7]=%08lX",
                           (unsigned long)o[4], (unsigned long)o[5], (unsigned long)rt, (unsigned long)o[7]);
                        if (rt > 0x00400000 && rt < 0x80000000) {
                            DWORD *t = (DWORD *)(DWORD_PTR)rt;
                            pp("    rowtab[0]=%08lX rowtab[1]=%08lX rowtab[2]=%08lX rowtab[3]=%08lX",
                               (unsigned long)t[0], (unsigned long)t[1], (unsigned long)t[2], (unsigned long)t[3]);
                        }
                    }
                }
            }
            log_stack("WATCH hit");
        }
        if (g_watch_arm_mode) {
            ctx->Dr6 = 0;
            return EXCEPTION_CONTINUE_EXECUTION;   /* 保留断点，继续抓后续命中 */
        }
    }
    ctx->Dr0 = 0;
    ctx->Dr1 = 0;
    ctx->Dr2 = 0;
    ctx->Dr3 = 0;
    ctx->Dr6 = 0;
    ctx->Dr7 = 0;
    return EXCEPTION_CONTINUE_EXECUTION;
}

static int watch_marker_on(void);

static void watch_install(void *addr, void *buf, long pitch, int x, int y)
{
    CONTEXT ctx;
    if (!g_watch_veh) {
        g_watch_veh = (void *)AddVectoredExceptionHandler(1, watch_veh);
    }
    memset(&ctx, 0, sizeof(ctx));
    ctx.ContextFlags = CONTEXT_DEBUG_REGISTERS;
    if (!GetThreadContext(GetCurrentThread(), &ctx)) {
        pp("WATCH install: GetThreadContext failed err=%lu", (unsigned long)GetLastError());
        return;
    }
    ctx.Dr0 = (DWORD)(DWORD_PTR)addr;
    ctx.Dr6 = 0;
    ctx.Dr7 = (ctx.Dr7 & ~(DWORD)0x000F0003UL) | 0x00000001UL | (0x1UL << 16) | (0x1UL << 18);
    if (!SetThreadContext(GetCurrentThread(), &ctx)) {
        pp("WATCH install: SetThreadContext failed err=%lu", (unsigned long)GetLastError());
        return;
    }
    g_watch_installed = 1;
    pp("WATCH 已安装写断点 @%p（surface=%p pitch=%ld pixel=%d,%d，等待下一帧写入）",
       addr, buf, pitch, x, y);
}

static int g_watch_next_slot = 0;

static void watch_set_slot_ctx(CONTEXT *ctx, int slot, DWORD addr)
{
    DWORD dr7 = ctx->Dr7 & ~(DWORD)0x000F0003UL;
    if (slot == 0) ctx->Dr0 = addr;
    else if (slot == 1) ctx->Dr1 = addr;
    else if (slot == 2) ctx->Dr2 = addr;
    else ctx->Dr3 = addr;
    dr7 = (dr7 & ~(DWORD)(0x3UL << (16 + slot * 2))) | (0x1UL << (16 + slot * 2));
    dr7 = (dr7 & ~(DWORD)(0x3UL << (18 + slot * 2))) | (0x1UL << (18 + slot * 2));
    dr7 |= (0x1UL << (slot * 2));
    ctx->Dr7 = dr7;
}

/* 预先武装（滚动）：TGS_WATCH_MARKER=2 时，每次 1024x768 表面 Lock 都检查是否已武装；
   未武装则占一个空槽（四槽满时轮换最旧的槽），把该表面固定像素(725,115)设为写断点。
   关卡加载会重建表面，滚动武装保证“最新的场景/局部层表面”在选中动作前处于监控中。 */
static void watch_arm_surface(void *buf, long pitch, unsigned long w, unsigned long h, int bpp)
{
    CONTEXT ctx;
    int slot, i;
    DWORD addr;
    if (!watch_marker_on() || g_watch_marker != 2) return;
    if (!buf || bpp != 16 || w < 900 || h < 700) return;
    for (i = 0; i < 4; i++) if (g_watch_armed_surf[i] == buf) return;
    addr = (DWORD)(DWORD_PTR)((BYTE *)buf + (long)g_watch_py * pitch + (long)g_watch_px * 2);
    for (i = 0; i < 4; i++) if (g_watch_armed_addr[i] == addr) return;
    if (!g_watch_veh) {
        g_watch_veh = (void *)AddVectoredExceptionHandler(1, watch_veh);
    }
    slot = -1;
    for (i = 0; i < 4; i++) if (!g_watch_armed_surf[i]) { slot = i; break; }
    if (slot < 0) {
        slot = g_watch_next_slot;
        g_watch_next_slot = (g_watch_next_slot + 1) % 4;
    }
    memset(&ctx, 0, sizeof(ctx));
    ctx.ContextFlags = CONTEXT_DEBUG_REGISTERS;
    if (!GetThreadContext(GetCurrentThread(), &ctx)) {
        pp("WATCH arm: GetThreadContext failed err=%lu", (unsigned long)GetLastError());
        return;
    }
    watch_set_slot_ctx(&ctx, slot, addr);
    ctx.Dr6 = 0;
    if (!SetThreadContext(GetCurrentThread(), &ctx)) {
        pp("WATCH arm: SetThreadContext failed err=%lu", (unsigned long)GetLastError());
        return;
    }
    g_watch_armed_surf[slot] = buf;
    g_watch_armed_addr[slot] = addr;
    g_watch_armed_n++;
    pp("WATCH 预武装#%d(共%d) @%p surface=%p %lux%lu pixel=%d,%d",
       slot, g_watch_armed_n, (void *)(DWORD_PTR)addr, buf, w, h, g_watch_px, g_watch_py);
}

static int watch_marker_on(void)
{
    if (!debug_enabled()) return 0;          /* 工程债 #8：总开关关闭时不装任何硬件断点 */
    if (!g_watch_marker_read) {
        char b[8];
        char pxy[24];
        DWORD n = GetEnvironmentVariableA("TGS_WATCH_MARKER", b, (DWORD)sizeof(b));
        g_watch_marker = 0;
        if (n == 1 && (b[0] == '1' || b[0] == '2' || b[0] == '3')) g_watch_marker = b[0] - '0';
        g_watch_arm_mode = (g_watch_marker == 2) ? 1 : 0;
        /* 诊断扩展：TGS_WATCH_PIXEL=x,y 指定预武装(mode=2)监控的表面像素，缺省 725,115 */
        n = GetEnvironmentVariableA("TGS_WATCH_PIXEL", pxy, (DWORD)sizeof(pxy));
        if (n > 0 && n < (DWORD)sizeof(pxy)) {
            int px = 0, py = 0, i = 0, ok = 0;
            while (pxy[i] >= '0' && pxy[i] <= '9') { px = px * 10 + (pxy[i] - '0'); i++; }
            if (pxy[i] == ',') {
                i++;
                while (pxy[i] >= '0' && pxy[i] <= '9') { py = py * 10 + (pxy[i] - '0'); i++; ok = 1; }
            }
            if (ok && px > 0 && py > 0) { g_watch_px = px; g_watch_py = py; }
        }
        g_watch_marker_read = 1;
        g_watch_start_tick = GetTickCount();
    }
    return g_watch_marker != 0;
}

static void watch_scan_surface(void *buf, long pitch, unsigned long w, unsigned long h, int bpp)
{
    unsigned short *p;
    int x, y, run;
    static long scan_cnt = 0;
    if (!watch_marker_on() || g_watch_marker != 1 || g_watch_installed || !buf || bpp != 16) return;
    if (w < 900 || h < 700) return;
    if (GetTickCount() - g_watch_start_tick < 15000) return;
    if ((scan_cnt++ % 5) != 0) return;   /* 每 5 次 Unlock 扫描一次，避免拖慢渲染 */
    /* 选中框虚线的特征：一行里出现 >=20 个连续红色像素（血条/图标是短块）。 */
    for (y = 90; y < 200; y++) {
        p = (unsigned short *)((BYTE *)buf + y * pitch);
        run = 0;
        for (x = 680; x < 820; x++) {
            if (p[x] == 0x7C00) {
                if (++run >= 20) {
                    watch_install((void *)((BYTE *)buf + y * pitch + (x - 10) * 2), buf, pitch, x - 10, y);
                    return;
                }
            } else {
                run = 0;
            }
        }
    }
}

static void load_window_opts(void)
{
    char buf[16];
    DWORD n;
    n = GetEnvironmentVariableA("TGS_BORDER", buf, (DWORD)sizeof(buf));
    if (n && n < (DWORD)sizeof(buf)) g_border = (buf[0] == '1') ? 1 : 0;
    n = GetEnvironmentVariableA("TGS_CENTER", buf, (DWORD)sizeof(buf));
    if (n && n < (DWORD)sizeof(buf)) g_center = (buf[0] == '1') ? 1 : 0;
    n = GetEnvironmentVariableA("TGS_CLIP", buf, (DWORD)sizeof(buf));
    if (n && n < (DWORD)sizeof(buf)) g_clip = (buf[0] == '1') ? 1 : 0;
    n = GetEnvironmentVariableA("TGS_DEBUG_BLIT", buf, (DWORD)sizeof(buf));
    if (n && n < (DWORD)sizeof(buf)) g_debug_blit = (buf[0] == '1') ? 1 : 0;
    if (!debug_enabled()) g_debug_blit = 0;   /* 工程债 #8：BLIT 明细也归 TGS_DEBUG 总开关 */
    n = GetEnvironmentVariableA("TGS_DPI_AWARE", buf, (DWORD)sizeof(buf));
    if (n && n < (DWORD)sizeof(buf)) g_dpi_aware = (buf[0] == '1') ? 1 : 0;
    if (g_dpi_aware) apply_dpi_awareness();
}

static void load_scale(void)
{
    char buf[32];
    DWORD n = GetEnvironmentVariableA("TGS_SCALE", buf, (DWORD)sizeof(buf));
    int v = 0, i = 0;
    if (!n || n >= (DWORD)sizeof(buf)) return;
    while (buf[i] >= '0' && buf[i] <= '9') { v = v * 10 + (buf[i] - '0'); i++; }
    if (v >= 1 && v <= 8) g_scale = v;
}

static void load_force_screen(void)
{
    char buf[64];
    DWORD n;
    /* TGS_RES 是逻辑层（tgs-hook）的分辨率策略变量；TGS_SCREEN 是呈现层旧变量。
       两个都读，TGS_RES 优先，保证逻辑层/呈现层使用同一分辨率。 */
    n = GetEnvironmentVariableA("TGS_RES", buf, (DWORD)sizeof(buf));
    if (!n || n >= (DWORD)sizeof(buf))
        n = GetEnvironmentVariableA("TGS_SCREEN", buf, (DWORD)sizeof(buf));
    {
        int w = 0, h = 0, i = 0;
        if (!n || n >= (DWORD)sizeof(buf)) return;
        while (buf[i] >= '0' && buf[i] <= '9') { w = w * 10 + (buf[i] - '0'); i++; }
        if (buf[i] != 'x' && buf[i] != 'X') return;
        i++;
        while (buf[i] >= '0' && buf[i] <= '9') { h = h * 10 + (buf[i] - '0'); i++; }
        if (w >= 320 && h >= 240 && w <= 4096 && h <= 4096) {
            g_force_screen_w = w;
            g_force_screen_h = h;
        }
    }
}

/* 让游戏按指定分辨率布局：WinMain 里用 GetSystemMetrics 决定主表面尺寸，
   在 3070x1536 下 UI 按超大屏幕布置会错位，这里可强制成游戏设计时的分辨率。 */
static int WINAPI hook_GetSystemMetrics(int index)
{
    int v = g_real_gsm ? g_real_gsm(index) : 0;
    if (g_force_screen_w > 0 && g_force_screen_h > 0) {
        switch (index) {
        case 0:  case 16: case 78: case 61:   /* CXSCREEN/CXFULLSCREEN/CXVIRTUALSCREEN */
            if (!g_gsm_logged) { g_gsm_logged = 1; if (!g_log) log_open(); pp("forced screen %dx%d (GetSystemMetrics idx=%d)", g_force_screen_w, g_force_screen_h, index); }
            return g_force_screen_w;
        case 1:  case 17: case 79: case 62:   /* CYSCREEN/CYFULLSCREEN/CYVIRTUALSCREEN */
            if (!g_gsm_logged) { g_gsm_logged = 1; if (!g_log) log_open(); pp("forced screen %dx%d (GetSystemMetrics idx=%d)", g_force_screen_w, g_force_screen_h, index); }
            return g_force_screen_h;
        default: break;
        }
    }
    return v;
}

static BOOL WINAPI hook_GetCursorPos(LPPOINT pt)
{
    BOOL r = g_real_gcp ? g_real_gcp(pt) : FALSE;
    if (r && pt && g_game_hwnd && g_force_screen_w > 0) {
        /* 游戏把 GetCursorPos 的屏幕坐标当作 640/1280 画布坐标用；
           窗口不再位于 (0,0)，必须减去客户区原点并按放大倍数换算，否则游戏光标与实际鼠标错位。 */
        RECT cr;
        POINT o;
        o.x = 0; o.y = 0;
        if (GetClientRect(g_game_hwnd, &cr) && ClientToScreen(g_game_hwnd, &o)) {
            int cw = (int)cr.right, ch = (int)cr.bottom;
            if (cw > 0 && ch > 0) {
                int nx = (pt->x - o.x) * g_force_screen_w / cw;
                int ny = (pt->y - o.y) * g_force_screen_h / ch;
                if (nx < 0) nx = 0;
                if (ny < 0) ny = 0;
                if (nx > g_force_screen_w - 1) nx = g_force_screen_w - 1;
                if (ny > g_force_screen_h - 1) ny = g_force_screen_h - 1;
                pt->x = nx;
                pt->y = ny;
            }
        }
    }
    return r;
}

/* 把系统鼠标限制在游戏客户区内（窗口化全屏游戏通常这样做），避免鼠标移出窗口点到别的程序 */
static void clip_game_cursor(void)
{
    RECT rc;
    POINT o;
    if (!g_game_hwnd || !g_force_screen_w) return;
    if (!GetClientRect(g_game_hwnd, &rc)) return;
    o.x = 0; o.y = 0;
    if (!ClientToScreen(g_game_hwnd, &o)) return;
    rc.left = o.x; rc.top = o.y;
    rc.right = o.x + rc.right; rc.bottom = o.y + rc.bottom;
    ClipCursor(&rc);
}

static void unclip_game_cursor(void)
{
    ClipCursor(NULL);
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
    HWND   dc_hwnd;       /* GetDC 出去的窗口（后备） */
    HDC    memdc;         /* DIB-backed DC：真实 surface DC 语义 */
    HBITMAP membmp;
    HGDIOBJ oldbm;
    int    dump_once;
    DDCOLORKEY ckey;      /* 源色键（SetColorKey）：光标/精灵透明抠图 */
    int    ckey_valid;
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

/* 通用 stub 宏：仅用于「确实无事可做」的接口（返回 DD_OK）。
 * 工程债 #11：有输出参数或语义上不支持的方法不再一律返回 DD_OK —— 见下方单独实现；
 * 工程债 #8：stub 日志只在 TGS_DEBUG=1 时打印，正式运行不刷屏。 */
#define A1 void*p1
#define A2 A1,void*p2
#define A3 A2,void*p3
#define A4 A3,void*p4
#define A5 A4,void*p5
#define A6 A5,void*p6
#define STUB(name,n) static HRESULT WINAPI name(A##n) { if (debug_enabled()) pp("  " #name " [stub->DD_OK]"); return DD_OK; }

/* 无事可做、返回 DD_OK 即可的接口 */
STUB(dd_Compact,1)
STUB(dd_FlipToGDISurface,1)
STUB(dd_RestoreAllSurfaces,1)
STUB(dd_WaitForVerticalBlank,3)

/* 有输出参数：给出合理默认值，避免调用方拿到未初始化内存 */
static HRESULT WINAPI dd_GetFourCCCodes(void *p1, DWORD *num_codes, DWORD *codes)
{
    (void)p1; (void)codes;
    if (debug_enabled()) pp("  dd_GetFourCCCodes -> 0 codes");
    if (num_codes) *num_codes = 0;
    return DD_OK;
}
static HRESULT WINAPI dd_GetMonitorFrequency(void *p1, DWORD *freq)
{
    (void)p1;
    if (debug_enabled()) pp("  dd_GetMonitorFrequency -> 60 Hz");
    if (freq) *freq = 60;                     /* 游戏只用来估算帧率/等待节奏 */
    return DD_OK;
}
static HRESULT WINAPI dd_GetScanLine(void *p1, DWORD *line)
{
    (void)p1;
    if (debug_enabled()) pp("  dd_GetScanLine -> 0");
    if (line) *line = 0;
    return DD_OK;
}
static HRESULT WINAPI dd_GetVerticalBlankStatus(void *p1, BOOL *in_vb)
{
    (void)p1;
    if (debug_enabled()) pp("  dd_GetVerticalBlankStatus -> FALSE");
    if (in_vb) *in_vb = FALSE;
    return DD_OK;
}

/* 语义上不支持：如实返回 DDERR_UNSUPPORTED / DDERR_NOTFOUND，避免调用方误判 */
static HRESULT WINAPI dd_DuplicateSurface(void *p1, void *p2, void *p3)
{
    (void)p1; (void)p2; (void)p3;
    if (debug_enabled()) pp("  dd_DuplicateSurface -> DDERR_UNSUPPORTED");
    return DDERR_UNSUPPORTED;
}
static HRESULT WINAPI dd_EnumSurfaces(void *p1, DWORD p2, void *p3, void *p4, void *p5)
{
    (void)p1; (void)p2; (void)p3; (void)p4; (void)p5;
    if (debug_enabled()) pp("  dd_EnumSurfaces -> DDERR_UNSUPPORTED");
    return DDERR_UNSUPPORTED;
}
static HRESULT WINAPI dd_GetSurfaceFromDC(void *p1, HDC p2, void *p3)
{
    (void)p1; (void)p2; (void)p3;
    if (debug_enabled()) pp("  dd_GetSurfaceFromDC -> DDERR_NOTFOUND");
    return DDERR_NOTFOUND;
}
static HRESULT WINAPI dd_GetDeviceIdentifier(void *p1, void *p2, DWORD p3)
{
    (void)p1; (void)p2; (void)p3;
    if (debug_enabled()) pp("  dd_GetDeviceIdentifier -> DDERR_UNSUPPORTED");
    return DDERR_UNSUPPORTED;                 /* 不知道结构体大小，宁可不写，避免踩内存 */
}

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
STUB(surf_GetFlipStatus,2)
STUB(surf_GetOverlayPosition,3)
STUB(surf_Initialize,3)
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

/* 源色键：游戏用 SetColorKey + Blt/BltFast(SRCCOLORKEY) 画光标和精灵；
   之前是 stub，导致源图里的"黑底"被整块拷贝形成黑框。 */
static HRESULT WINAPI surf_SetColorKey(void *self, DWORD flags, DDCOLORKEY *key)
{
    FakeSurf *s = (FakeSurf *)self;
    if (!key) { s->ckey_valid = 0; pp("Surface::SetColorKey(clear)"); return DD_OK; }
    s->ckey = *key;
    s->ckey_valid = 1;
    pp("Surface::SetColorKey(flags=0x%lX low=0x%lX high=0x%lX)", (unsigned long)flags,
       (unsigned long)key->dwColorSpaceLowValue, (unsigned long)key->dwColorSpaceHighValue);
    return DD_OK;
}
static HRESULT WINAPI surf_GetColorKey(void *self, DWORD flags, DDCOLORKEY *key)
{
    FakeSurf *s = (FakeSurf *)self;
    (void)flags;
    if (!key) return E_POINTER;
    if (!s->ckey_valid) return DDERR_NOCOLORKEY;
    *key = s->ckey;
    return DD_OK;
}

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
static FakeSurf *g_surfs[128];
static int g_surfn = 0;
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
        d->ddpfPixelFormat.dwRBitMask = 0x7C00;
        d->ddpfPixelFormat.dwGBitMask = 0x03E0;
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

static int convert_surface_bgra(FakeSurf *s)
{
    unsigned long i, n;
    if (!s->buf) return 0;
    n = s->w * s->h;
    if (!s->conv) s->conv = (BYTE *)malloc(n * 4);
    if (!s->conv) return 0;
    if (s->bpp == 16) {
        WORD *src = (WORD *)s->buf;
        DWORD *dst = (DWORD *)s->conv;
        for (i = 0; i < n; i++) {
            WORD v = src[i];
            DWORD r = (v >> 10) & 0x1F, g = (v >> 5) & 0x1F, b = v & 0x1F;
            dst[i] = ((r * 255 / 31) << 16) | ((g * 255 / 31) << 8) | (b * 255 / 31);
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
            dst[i] = ((DWORD)r << 16) | ((DWORD)g << 8) | (DWORD)b;
        }
    } else {
        memset(s->conv, 0, n * 4);
    }
    return 1;
}

static void dump_surface_bmp(FakeSurf *s, const char *tag)
{
    static char dllpath[MAX_PATH];
    char path[MAX_PATH];
    char outdir[MAX_PATH];
    BITMAPFILEHEADER fh;
    BITMAPINFOHEADER ih;
    FILE *f;
    unsigned long y, x, row;
    unsigned char *rowbuf;
    if (!s->conv && !convert_surface_bgra(s)) return;
    GetModuleFileNameA(g_self, dllpath, MAX_PATH);
    {
        char *p = strrchr(dllpath, '\\');
        if (!p) return;
        *p = 0;
    }
    {
        const char *ad = getenv("TGS_ARTIFACT_DIR");   /* 统一产物目录：<TGS_ARTIFACT_DIR>\dumps */
        if (ad && ad[0]) {
            CreateDirectoryA(ad, NULL);
            sprintf(outdir, "%s\\dumps", ad);
            CreateDirectoryA(outdir, NULL);
        } else {
            strcpy(outdir, dllpath);
        }
    }
    sprintf(path, "%s\\%s-%lu-%lux%lu-%p.bmp", outdir, tag, s->frames, (unsigned long)s->w, (unsigned long)s->h, (void *)s);
    if (s->bpp == 16 && getenv("TGS_DUMP_RAW16")) {
        char rawpath[MAX_PATH];
        sprintf(rawpath, "%s\\raw16-%s-%lu-%lux%lu-%p.bmp", outdir, tag, s->frames, (unsigned long)s->w, (unsigned long)s->h, (void *)s);
        f = fopen(rawpath, "wb");
        if (f) {
            unsigned long rw = (unsigned long)s->w * 2;
            ZeroMemory(&fh, sizeof(fh)); ZeroMemory(&ih, sizeof(ih));
            fh.bfType = 0x4D42; fh.bfOffBits = sizeof(fh) + sizeof(ih); fh.bfSize = fh.bfOffBits + rw * s->h;
            ih.biSize = sizeof(ih); ih.biWidth = (LONG)s->w; ih.biHeight = (LONG)s->h;
            ih.biPlanes = 1; ih.biBitCount = 16; ih.biSizeImage = rw * s->h;
            fwrite(&fh, 1, sizeof(fh), f);
            fwrite(&ih, 1, sizeof(ih), f);
            for (y = s->h; y > 0; y--) fwrite(s->buf + (size_t)(y - 1) * s->pitch, 1, rw, f);
            fclose(f);
            pp("  [dump] raw16 %s -> %s", tag, ansi_to_utf8(rawpath));
        }
    }
    row = (unsigned long)s->w * 3;
    if (row & 3) row += 4 - (row & 3);
    rowbuf = (unsigned char *)calloc(1, row);
    if (!rowbuf) return;
    f = fopen(path, "wb");
    if (!f) { free(rowbuf); return; }
    ZeroMemory(&fh, sizeof(fh));
    ZeroMemory(&ih, sizeof(ih));
    fh.bfType = 0x4D42;
    fh.bfOffBits = sizeof(fh) + sizeof(ih);
    fh.bfSize = fh.bfOffBits + row * s->h;
    ih.biSize = sizeof(ih);
    ih.biWidth = (LONG)s->w;
    ih.biHeight = (LONG)s->h;
    ih.biPlanes = 1;
    ih.biBitCount = 24;
    ih.biSizeImage = row * s->h;
    fwrite(&fh, 1, sizeof(fh), f);
    fwrite(&ih, 1, sizeof(ih), f);
    for (y = s->h; y > 0; y--) {
        unsigned char *src = s->conv + (size_t)(y - 1) * s->w * 4;
        memset(rowbuf, 0, row);
        for (x = 0; x < s->w; x++) {
            rowbuf[x * 3 + 0] = src[x * 4 + 0];
            rowbuf[x * 3 + 1] = src[x * 4 + 1];
            rowbuf[x * 3 + 2] = src[x * 4 + 2];
        }
        fwrite(rowbuf, 1, row, f);
    }
    fclose(f);
    free(rowbuf);
    pp("  [dump] %s frame=%lu -> %s", tag, s->frames, ansi_to_utf8(path));
}

static void dump_frame_bmp(FakeSurf *s)
{
    static int every = -2;
    static int maxdump = 10;
    static int dumped = 0;
    if (every == -2) {
        const char *e = getenv("TGS_DUMP_EVERY");
        const char *m = getenv("TGS_DUMP_MAX");
        every = e ? atoi(e) : 0;
        if (m) maxdump = atoi(m);
        if (maxdump <= 0) maxdump = 10;
    }
    if (every <= 0 || dumped >= maxdump) return;
    if (s->frames == 0 || (s->frames % (unsigned long)every) != 0) return;
    dump_surface_bmp(s, "primary");
    dumped++;
    {
        int i;
        for (i = 0; i < g_surfn; i++) {
            FakeSurf *t = g_surfs[i];
            if (!t || t->primary || t->dump_once) continue;
            if (t->w < 640) continue;
            t->dump_once = 1;
            dump_surface_bmp(t, "bigsurf");
        }
    }
}

static void maybe_dump_offscreen(FakeSurf *s)
{
    static int enabled = -1;
    static int dumped = 0;
    if (enabled < 0) enabled = getenv("TGS_DUMP_SURF") ? 1 : 0;
    if (!enabled || s->primary || s->w < 1000 || s->dump_once || dumped >= 6) return;
    s->dump_once = 1;
    dumped++;
    dump_surface_bmp(s, "surf");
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
            DWORD r = (v >> 10) & 0x1F, g = (v >> 5) & 0x1F, b = v & 0x1F;
            /* 32bpp BI_RGB 内存布局是 B,G,R,X：DWORD = 0x00RRGGBB */
            dst[i] = ((r * 255 / 31) << 16) | ((g * 255 / 31) << 8) | (b * 255 / 31);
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
            dst[i] = ((DWORD)r << 16) | ((DWORD)g << 8) | (DWORD)b;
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
    dump_frame_bmp(s);
}

/* ---------------- 窗口消息探针（子类化游戏窗口，只记录不改变行为） ---------------- */
static WNDPROC g_orig_wndproc = NULL;
static HWND    g_subclass_hwnd = NULL;

static LPARAM scale_mouse_lp(LPARAM lp)
{
    RECT rc;
    int x, y;
    if (g_scale <= 1 || !g_subclass_hwnd || g_force_screen_w <= 0) return lp;
    if (!GetClientRect(g_subclass_hwnd, &rc)) return lp;
    if (rc.right <= 0 || rc.bottom <= 0) return lp;
    x = (int)(short)LOWORD(lp);
    y = (int)(short)HIWORD(lp);
    x = x * g_force_screen_w / (int)rc.right;
    y = y * g_force_screen_h / (int)rc.bottom;
    return MAKELPARAM((WORD)x, (WORD)y);
}

static LRESULT CALLBACK my_wndproc(HWND h, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case 0x0020: /* WM_SETCURSOR：窗口化运行时隐藏系统白色鼠标箭头，游戏自己画光标 */
        SetCursor(NULL);
        return TRUE;
    case 0x0010: pp("WNDPROC WM_CLOSE"); break;
    case 0x0002: pp("WNDPROC WM_DESTROY"); break;
    case 0x001C: pp("WNDPROC WM_ACTIVATEAPP active=%u", (unsigned)wp); break;
    case 0x0006: pp("WNDPROC WM_ACTIVATE state=%u", (unsigned)LOWORD(wp)); break;
    case 0x0008: pp("WNDPROC WM_KILLFOCUS"); break;
    case 0x0007: pp("WNDPROC WM_SETFOCUS"); break;
    case 0x0100: pp("WNDPROC WM_KEYDOWN vk=0x%X", (unsigned)wp); break;
    case 0x0101: pp("WNDPROC WM_KEYUP vk=0x%X", (unsigned)wp); break;
    case 0x0102: pp("WNDPROC WM_CHAR ch=0x%X", (unsigned)wp); break;
    case 0x0200: SetCursor(NULL); pp("WNDPROC WM_MOUSEMOVE x=%d y=%d", (int)(short)LOWORD(lp), (int)(short)HIWORD(lp)); break;
    case 0x0201: pp("WNDPROC WM_LBUTTONDOWN x=%d y=%d", (int)(short)LOWORD(lp), (int)(short)HIWORD(lp)); break;
    case 0x0202: pp("WNDPROC WM_LBUTTONUP x=%d y=%d", (int)(short)LOWORD(lp), (int)(short)HIWORD(lp)); break;
    case 0x0204: pp("WNDPROC WM_RBUTTONDOWN x=%d y=%d", (int)(short)LOWORD(lp), (int)(short)HIWORD(lp)); break;
    case 0x0205: pp("WNDPROC WM_RBUTTONUP x=%d y=%d", (int)(short)LOWORD(lp), (int)(short)HIWORD(lp)); break;
    case 0x0113: pp("WNDPROC WM_TIMER id=%u", (unsigned)wp); break;
    case 0x0024: pp("WNDPROC WM_GETMINMAXINFO"); break;
    case 0x0053: pp("WNDPROC WM_CONTEXTMENU"); break;
    default: break;
    }
    if (!g_orig_wndproc) return DefWindowProcA(h, msg, wp, lp);
    if (g_clip) {
        switch (msg) {
        case 0x0007: /* WM_SETFOCUS */
            clip_game_cursor();
            break;
        case 0x0008: /* WM_KILLFOCUS */
            unclip_game_cursor();
            break;
        case 0x0006: /* WM_ACTIVATE */
            if (LOWORD(wp) == 0) unclip_game_cursor(); else clip_game_cursor();
            break;
        case 0x001C: /* WM_ACTIVATEAPP */
            if (!wp) unclip_game_cursor(); else clip_game_cursor();
            break;
        default: break;
        }
    }
    {
        LPARAM out_lp = lp;
        switch (msg) {
        case 0x0200: case 0x0201: case 0x0202: case 0x0203:
        case 0x0204: case 0x0205:
            out_lp = scale_mouse_lp(lp);
            break;
        default: break;
        }
        {
            /* 游戏自己的 WndProc 也可能会 SetCursor(箭头)；转发后再强制隐藏一次 */
            LRESULT rv = CallWindowProcA(g_orig_wndproc, h, msg, wp, out_lp);
            switch (msg) {
            case 0x0020: case 0x0200: case 0x0201: case 0x0202:
            case 0x0204: case 0x0205:
                SetCursor(NULL);
                break;
            default: break;
            }
            return rv;
        }
    }
}
static void subclass_game_window(HWND hwnd)
{
    if (!hwnd || g_subclass_hwnd) return;
    g_orig_wndproc = (WNDPROC)SetWindowLongPtrA(hwnd, GWLP_WNDPROC, (LONG_PTR)my_wndproc);
    g_subclass_hwnd = hwnd;
    pp("subclass game window hwnd=%p orig_wndproc=%p", (void *)hwnd, (void *)g_orig_wndproc);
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

static void place_game_window(HWND hwnd, int cw, int ch)
{
    LONG style;
    RECT r;
    int ww, wh, x = 0, y = 0;
    if (!hwnd || cw <= 0 || ch <= 0) return;
    style = GetWindowLongA(hwnd, GWL_STYLE);
    r.left = 0; r.top = 0; r.right = cw; r.bottom = ch;
    AdjustWindowRect(&r, style, FALSE);
    ww = (int)(r.right - r.left);
    wh = (int)(r.bottom - r.top);
    if (g_center) {
        RECT wa;
        if (SystemParametersInfoA(SPI_GETWORKAREA, 0, &wa, 0)) {
            x = (int)wa.left + ((int)(wa.right - wa.left) - ww) / 2;
            y = (int)wa.top + ((int)(wa.bottom - wa.top) - wh) / 2;
        }
    }
    SetWindowPos(hwnd, NULL, x, y, ww, wh, SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    pp("窗口尺寸: 客户区 %dx%d -> 窗口 %dx%d @%d,%d (border=%d center=%d clip=%d)", cw, ch, ww, wh, x, y, g_border, g_center, g_clip);
    if (g_clip && GetForegroundWindow() == hwnd) clip_game_cursor();
}

static void setup_game_window(HWND hwnd)
{
    LONG style;
    if (!hwnd || g_force_screen_w <= 0 || g_force_screen_h <= 0) return;
    style = GetWindowLongA(hwnd, GWL_STYLE);
    if (g_border) {
        style &= ~WS_POPUP;
        style |= WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    }
    SetWindowLongA(hwnd, GWL_STYLE, style);
    place_game_window(hwnd, g_force_screen_w * g_scale, g_force_screen_h * g_scale);
}

static HRESULT WINAPI dd_SetCooperativeLevel(void *self, HWND hwnd, DWORD flags)
{
    FakeDD *d = (FakeDD *)self;
    d->hwnd = hwnd;
    pp("IDirectDraw4::SetCooperativeLevel(hwnd=%p flags=0x%lX) -> DD_OK", (void *)hwnd, (unsigned long)flags);
    subclass_game_window(hwnd);
    g_game_hwnd = hwnd;
    setup_game_window(hwnd);
    return DD_OK;
}

static HRESULT WINAPI dd_SetDisplayMode(void *self, DWORD w, DWORD h, DWORD bpp, DWORD refresh, DWORD flags)
{
    FakeDD *d = (FakeDD *)self;
    d->mode_w = w; d->mode_h = h; d->mode_bpp = bpp; d->mode_set = 1;
    g_mode_w = (int)w; g_mode_h = (int)h;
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
        desc->ddpfPixelFormat.dwRBitMask = 0x7C00;
        desc->ddpfPixelFormat.dwGBitMask = 0x03E0;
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
    s->pitch = (LONG)(((w * (bpp / 8)) + 3) & ~3u);
    /* 用 DIB section 承载 surface 像素，这样 GetDC 返回的是真正的 surface DC：
       游戏常把软件渲染结果通过 surface->GetDC() + GDI 画上来，旧实现返回窗口 DC
       会导致像素既不在 surface 里、又被 present 的零缓冲覆盖（黑屏）。 */
    {
        BITMAPINFO bi;
        void *bits = NULL;
        HDC screen = GetDC(NULL);
        ZeroMemory(&bi, sizeof(bi));
        bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        bi.bmiHeader.biWidth = (LONG)w;
        bi.bmiHeader.biHeight = -(LONG)h;
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = (WORD)((bpp == 16 || bpp == 24 || bpp == 32) ? bpp : 32);
        bi.bmiHeader.biCompression = BI_RGB;
        bi.bmiHeader.biSizeImage = s->pitch * h;
        s->memdc = CreateCompatibleDC(screen);
        s->membmp = CreateDIBSection(screen, &bi, DIB_RGB_COLORS, &bits, NULL, 0);
        ReleaseDC(NULL, screen);
        if (s->memdc && s->membmp && bits) {
            s->oldbm = SelectObject(s->memdc, s->membmp);
            s->buf = (BYTE *)bits;
            if (bpp != 16 && bpp != 24 && bpp != 32) s->bpp = 32;
        }
    }
    if (!s->buf) s->buf = (BYTE *)calloc(1, (size_t)s->pitch * h + 16);
    if (!s->buf) { free(s); return NULL; }
    s->present_budget = primary ? 8 : 0;
    g_surface_count++;
    if (g_surfn < 128) g_surfs[g_surfn++] = s;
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
            md.ddpfPixelFormat.dwRBitMask = 0x7C00;
            md.ddpfPixelFormat.dwGBitMask = 0x03E0;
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
    if (r == 0) {
        if (s->memdc) {
            if (s->oldbm) SelectObject(s->memdc, s->oldbm);
            if (s->membmp) DeleteObject(s->membmp);
            DeleteDC(s->memdc);
        } else {
            free(s->buf);
        }
        free(s->conv);
        free(s);
    }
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
    watch_arm_surface(s->buf, s->pitch, s->w, s->h, (int)s->bpp);
    pp("Surface::Lock(flags=0x%lX) -> %lux%lu bpp=%lu pitch=%ld lpSurface=%p",
       (unsigned long)flags, (unsigned long)s->w, (unsigned long)s->h, (unsigned long)s->bpp,
       (long)s->pitch, (void *)s->buf);
    if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
        g_trace_ops_n++;
        pp("TRACE Lock(%s %lux%lu flags=0x%lX) caller=%p",
           s->primary ? "PRIMARY" : "offscreen", (unsigned long)s->w, (unsigned long)s->h,
           (unsigned long)flags, __builtin_return_address(0));
    }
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
    if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
        g_trace_ops_n++;
        pp("TRACE Unlock(%s %lux%lu) caller=%p", s->primary ? "PRIMARY" : "offscreen",
           (unsigned long)s->w, (unsigned long)s->h, __builtin_return_address(0));
    }
    watch_scan_surface(s->buf, s->pitch, s->w, s->h, (int)s->bpp);
    if (s->primary) present_surface(s);
    else maybe_dump_offscreen(s);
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
    if (s->bpp == 16) { pf->dwRBitMask = 0x7C00; pf->dwGBitMask = 0x03E0; pf->dwBBitMask = 0x001F; }
    return DD_OK;
}
static HRESULT WINAPI surf_GetDC(void *self, HDC *dc)
{
    FakeSurf *s = (FakeSurf *)self;
    HWND hwnd = s->dd ? s->dd->hwnd : NULL;
    void *ret = __builtin_return_address(0);
    if (!dc) return DDERR_GENERIC;
    if (s->memdc) {
        *dc = s->memdc;
        pp("Surface::GetDC() -> surface DC %p (%lux%lu bpp=%lu)", (void *)s->memdc,
           (unsigned long)s->w, (unsigned long)s->h, (unsigned long)s->bpp);
        if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
            g_trace_ops_n++;
            pp("TRACE GetDC(%s %lux%lu) caller=%p", s->primary ? "PRIMARY" : "offscreen",
               (unsigned long)s->w, (unsigned long)s->h, ret);
        }
        return DD_OK;
    }
    if (!hwnd) return DDERR_GENERIC;
    *dc = GetDC(hwnd);
    s->dc_hwnd = hwnd;
    pp("Surface::GetDC() -> window DC %p", (void *)*dc);
    return *dc ? DD_OK : DDERR_GENERIC;
}
static HRESULT WINAPI surf_ReleaseDC(void *self, HDC dc)
{
    FakeSurf *s = (FakeSurf *)self;
    void *ret = __builtin_return_address(0);
    if (s->memdc) {
        pp("Surface::ReleaseDC(surface DC) -> DD_OK");
        if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
            g_trace_ops_n++;
            pp("TRACE ReleaseDC(%s) caller=%p", s->primary ? "PRIMARY" : "offscreen", ret);
        }
        return DD_OK;
    }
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

/* 把 src 的矩形复制到 dst 的矩形（支持 16bpp/32bpp；bpp 不同时做简单转换）
   keyed=1 时按 src 的源色键跳过像素（透明，不写 dst） */
static void blit_copy(FakeSurf *dst, RECT *dest_rect, FakeSurf *src, RECT *src_rect, int keyed)
{
    int sx = src_rect ? (int)src_rect->left : 0;
    int sy = src_rect ? (int)src_rect->top : 0;
    int sw = src_rect ? (int)(src_rect->right - src_rect->left) : (int)src->w;
    int sh = src_rect ? (int)(src_rect->bottom - src_rect->top) : (int)src->h;
    int dx = dest_rect ? (int)dest_rect->left : 0;
    int dy = dest_rect ? (int)dest_rect->top : 0;
    int dw = dest_rect ? (int)(dest_rect->right - dest_rect->left) : sw;
    int dh = dest_rect ? (int)(dest_rect->bottom - dest_rect->top) : sh;
    int use_key = keyed && src->ckey_valid;
    unsigned long klo = src->ckey.dwColorSpaceLowValue;
    unsigned long khi = src->ckey.dwColorSpaceHighValue;
    int x0, y0, x1, y1, y;
    int osx, osy, osw, osh, odw, odh;
    if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) return;
    if ((src->bpp != 16 && src->bpp != 32) || (dst->bpp != 16 && dst->bpp != 32)) return;
    osx = sx; osy = sy; osw = sw; osh = sh; odw = dw; odh = dh;
    /* 源矩形越出源表面时，必须同步按比例裁掉目标矩形对应部分，
       否则会被当成“缩放”把整幅图压进目标区域（滚动时表现为竖条状花屏）。 */
    if (sx < 0) {
        int cut = -sx;
        sw -= cut; sx = 0;
        dx += (int)((long long)cut * odw / osw);
        dw = (int)((long long)sw * odw / osw);
    }
    if (sy < 0) {
        int cut = -sy;
        sh -= cut; sy = 0;
        dy += (int)((long long)cut * odh / osh);
        dh = (int)((long long)sh * odh / osh);
    }
    if (osx + osw > (int)src->w) {
        int ex = osx + osw - (int)src->w;
        if (ex > sw) ex = sw;
        sw -= ex;
        dw = (int)((long long)sw * odw / osw);
    }
    if (osy + osh > (int)src->h) {
        int ex = osy + osh - (int)src->h;
        if (ex > sh) ex = sh;
        sh -= ex;
        dh = (int)((long long)sh * odh / osh);
    }
    if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) return;
    x0 = dx; y0 = dy; x1 = dx + dw; y1 = dy + dh;
    if (x0 < 0) x0 = 0;
    if (y0 < 0) y0 = 0;
    if (x1 > (int)dst->w) x1 = (int)dst->w;
    if (y1 > (int)dst->h) y1 = (int)dst->h;
    if (x1 <= x0 || y1 <= y0) return;

    /* 诊断（M3，TGS_WATCH_MARKER=3）：很多帧里游戏先把场景表面整体 Blt 到另一个表面；
       若源表面某行已含选中框的红色长串，说明“画选中框”的写入发生在源表面。就在源表面
       该像素上装硬件写断点，下一帧游戏再画到这里时即可捕获绘制指令。 */
    if (watch_marker_on() && g_watch_marker == 3 && !g_watch_installed &&
        src->bpp == 16 && src->buf && src->w >= 900 && src->h >= 700) {
        int yy;
        for (yy = 100; yy < 200; yy++) {
            int src_y = sy + yy;
            unsigned short *row;
            int xx, run = 0;
            if (src_y < 0 || src_y >= (int)src->h) continue;
            row = (unsigned short *)((BYTE *)src->buf + (long)src_y * src->pitch);
            for (xx = 700; xx < 790; xx++) {
                if (row[xx] == 0x7C00) {
                    if (++run >= 20) {
                        void *addr = (void *)((BYTE *)src->buf + (long)src_y * src->pitch + (xx - 10) * 2);
                        if (!g_log) log_open();
                        pp("WATCH3 源表面含红色长串: src=%p %lux%lu srcrect=%d,%d %dx%d pixel=%d",
                           (void *)src->buf, (unsigned long)src->w, (unsigned long)src->h,
                           sx, sy, sw, sh, xx - 10);
                        watch_install(addr, src->buf, src->pitch, xx - 10, src_y);
                        break;
                    }
                } else {
                    run = 0;
                }
            }
            if (g_watch_installed) break;
        }
    }

    /* 同一表面内的滚动优化 Blt（游戏把画面整体上/下/左/右挪 30 像素）：
       源和目标重叠时，必须按方向复制，否则会读到刚被覆盖的像素，产生重复条带（花屏）。
       真实 DirectDraw 的 Blt 保证这种重叠复制等价于 memmove。 */
    if (dst == src && dw == sw && dh == sh && dst->bpp == src->bpp) {
        int overlap = 0, step_x = 1, step_y = 1;
        if (dx != sx) {
            if (dx > sx) { if (dx < sx + sw) { step_x = -1; overlap = 1; } }
            else { if (sx < dx + dw) { overlap = 1; } }
        }
        if (dy != sy) {
            if (dy > sy) { if (dy < sy + sh) { step_y = -1; overlap = 1; } }
            else { if (sy < dy + dh) { overlap = 1; } }
        }
        if (overlap) {
            int bytes = (int)(dst->bpp / 8);
            int yy;
            static int overlap_logged = 0;
            if (!overlap_logged) {
                overlap_logged = 1;
                if (!g_log) log_open();
                pp("自表面重叠 Blt 已按方向复制: dest=%ld,%ld src=%ld,%ld %dx%d step=(%d,%d)",
                   (long)dx, (long)dy, (long)sx, (long)sy, sw, sh, step_x, step_y);
            }
            for (yy = 0; yy < sh; yy++) {
                int row = (step_y > 0) ? yy : (sh - 1 - yy);
                int yd = dy + row, ys = sy + row;
                int xx;
                if (yd < 0 || ys < 0 || yd >= (int)dst->h || ys >= (int)src->h) continue;
                if (!use_key) {
                    memmove(dst->buf + (size_t)yd * dst->pitch + (size_t)dx * bytes,
                            src->buf + (size_t)ys * src->pitch + (size_t)sx * bytes,
                            (size_t)sw * bytes);
                } else if (bytes == 2) {
                    WORD *drow = (WORD *)(dst->buf + (size_t)yd * dst->pitch) + dx;
                    WORD *srow = (WORD *)(src->buf + (size_t)ys * src->pitch) + sx;
                    for (xx = 0; xx < sw; xx++) {
                        int col = (step_x > 0) ? xx : (sw - 1 - xx);
                        WORD v = srow[col];
                        if ((unsigned long)v < klo || (unsigned long)v > khi) drow[col] = v;
                    }
                } else if (bytes == 4) {
                    DWORD *drow = (DWORD *)(dst->buf + (size_t)yd * dst->pitch) + dx;
                    DWORD *srow = (DWORD *)(src->buf + (size_t)ys * src->pitch) + sx;
                    for (xx = 0; xx < sw; xx++) {
                        int col = (step_x > 0) ? xx : (sw - 1 - xx);
                        DWORD v = srow[col];
                        if ((unsigned long)v < klo || (unsigned long)v > khi) drow[col] = v;
                    }
                }
            }
            return;
        }
    }

    /* 快路径：无缩放且完整落在目标内 */
    if (dw == sw && dh == sh && x0 == dx && y0 == dy &&
        x1 == dx + dw && y1 == dy + dh) {
        if (dst->bpp == src->bpp) {
            int bytes = (int)(dst->bpp / 8);
            if (!use_key) {
                for (y = 0; y < sh; y++)
                    memcpy(dst->buf + (size_t)(dy + y) * dst->pitch + (size_t)dx * bytes,
                           src->buf + (size_t)(sy + y) * src->pitch + (size_t)sx * bytes,
                           (size_t)sw * bytes);
            } else if (bytes == 2) {
                for (y = 0; y < sh; y++) {
                    WORD *drow = (WORD *)(dst->buf + (size_t)(dy + y) * dst->pitch) + dx;
                    WORD *srow = (WORD *)(src->buf + (size_t)(sy + y) * src->pitch) + sx;
                    int x;
                    for (x = 0; x < sw; x++) {
                        WORD v = srow[x];
                        if ((unsigned long)v < klo || (unsigned long)v > khi) drow[x] = v;
                    }
                }
            } else if (bytes == 4) {
                for (y = 0; y < sh; y++) {
                    DWORD *drow = (DWORD *)(dst->buf + (size_t)(dy + y) * dst->pitch) + dx;
                    DWORD *srow = (DWORD *)(src->buf + (size_t)(sy + y) * src->pitch) + sx;
                    int x;
                    for (x = 0; x < sw; x++) {
                        DWORD v = srow[x];
                        if ((unsigned long)v < klo || (unsigned long)v > khi) drow[x] = v;
                    }
                }
            }
        } else if (dst->bpp == 32 && src->bpp == 16) {
            for (y = 0; y < sh; y++) {
                DWORD *drow = (DWORD *)(dst->buf + (size_t)(dy + y) * dst->pitch) + dx;
                WORD *srow = (WORD *)(src->buf + (size_t)(sy + y) * src->pitch) + sx;
                int x;
                for (x = 0; x < sw; x++) {
                    WORD v = srow[x];
                    DWORD r, g, b;
                    if (use_key && (unsigned long)v >= klo && (unsigned long)v <= khi) continue;
                    r = (v >> 10) & 0x1F; g = (v >> 5) & 0x1F; b = v & 0x1F;
                    drow[x] = ((r * 255 / 31) << 16) | ((g * 255 / 31) << 8) | (b * 255 / 31);
                }
            }
        }
        return;
    }

    /* 缩放路径：最近邻放大/缩小。
       游戏的 UI 在 1024x768 等更高分辨率下会用 Blt 拉伸位图，若不处理会在原图大小之外留黑。 */
    for (y = y0; y < y1; y++) {
        int sry = sy + (int)((long long)(y - dy) * sh / dh);
        BYTE *srow;
        BYTE *drow = dst->buf + (size_t)y * dst->pitch;
        int x;
        if (sry < 0) sry = 0;
        if (sry >= (int)src->h) sry = (int)src->h - 1;
        srow = src->buf + (size_t)sry * src->pitch;
        for (x = x0; x < x1; x++) {
            int srx = sx + (int)((long long)(x - dx) * sw / dw);
            if (srx < 0) srx = 0;
            if (srx >= (int)src->w) srx = (int)src->w - 1;
            if (src->bpp == 16) {
                WORD v = ((WORD *)srow)[srx];
                if (use_key && (unsigned long)v >= klo && (unsigned long)v <= khi) continue;
                if (dst->bpp == 16) ((WORD *)drow)[x] = v;
                else {
                    DWORD r = (v >> 10) & 0x1F, g = (v >> 5) & 0x1F, b = v & 0x1F;
                    ((DWORD *)drow)[x] = ((r * 255 / 31) << 16) | ((g * 255 / 31) << 8) | (b * 255 / 31);
                }
            } else {
                DWORD v = ((DWORD *)srow)[srx];
                if (use_key && v >= klo && v <= khi) continue;
                if (dst->bpp == 32) ((DWORD *)drow)[x] = v;
                else ((WORD *)drow)[x] = (WORD)((((v >> 19) & 0x1F) << 10) | (((v >> 11) & 0x1F) << 5) | ((v >> 3) & 0x1F));
            }
        }
    }
}

static HRESULT WINAPI surf_Blt(void *self, RECT *dest, void *src, RECT *srcrect, DWORD flags, void *fx)
{
    FakeSurf *d = (FakeSurf *)self;
    FakeSurf *s = (FakeSurf *)src;
    (void)fx;
    if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
        g_trace_ops_n++;
        pp("TRACE Blt(dst=%lux%lu src=%lux%lu dest=%ld,%ld,%ld,%ld srcrc=%ld,%ld,%ld,%ld flags=0x%lX) caller=%p",
           (unsigned long)d->w, (unsigned long)d->h,
           s ? (unsigned long)s->w : 0UL, s ? (unsigned long)s->h : 0UL,
           dest ? (long)dest->left : -1L, dest ? (long)dest->top : -1L,
           dest ? (long)dest->right : -1L, dest ? (long)dest->bottom : -1L,
           srcrect ? (long)srcrect->left : -1L, srcrect ? (long)srcrect->top : -1L,
           srcrect ? (long)srcrect->right : -1L, srcrect ? (long)srcrect->bottom : -1L,
           (unsigned long)flags, __builtin_return_address(0));
    }
    if (g_debug_blit) {
        if (!g_log) log_open();
        pp("BLT dst=%lux%lu dest=%ld,%ld,%ld,%ld src=%lux%lu srcrect=%ld,%ld,%ld,%ld flags=0x%lX dsurf=%p ssurf=%p",
           (unsigned long)d->w, (unsigned long)d->h,
           dest ? (long)dest->left : -1L, dest ? (long)dest->top : -1L,
           dest ? (long)dest->right : -1L, dest ? (long)dest->bottom : -1L,
           s ? (unsigned long)s->w : 0UL, s ? (unsigned long)s->h : 0UL,
           srcrect ? (long)srcrect->left : -1L, srcrect ? (long)srcrect->top : -1L,
           srcrect ? (long)srcrect->right : -1L, srcrect ? (long)srcrect->bottom : -1L,
           (unsigned long)flags, (void *)d, (void *)s);
    }
    if (s) blit_copy(d, dest, s, srcrect, (flags & 0x00008000UL) ? 1 : 0);   /* DDBLT_KEYSRC */
    if (d->primary) present_surface(d);
    return DD_OK;
}

static HRESULT WINAPI surf_BltFast(void *self, DWORD dx, DWORD dy, void *src, RECT *srcrect, DWORD flags)
{
    FakeSurf *d = (FakeSurf *)self;
    FakeSurf *s = (FakeSurf *)src;
    RECT dr;
    dr.left = (LONG)dx; dr.top = (LONG)dy;
    dr.right = (LONG)dx + (srcrect ? (srcrect->right - srcrect->left) : (LONG)(s ? s->w : 0));
    dr.bottom = (LONG)dy + (srcrect ? (srcrect->bottom - srcrect->top) : (LONG)(s ? s->h : 0));
    pp("Surface::BltFast(dx=%lu dy=%lu src=%p flags=0x%lX) primary(dst)=%d", (unsigned long)dx, (unsigned long)dy, src, (unsigned long)flags, d->primary);
    if (trace_ops_on() && g_trace_ops_n < TRACE_OPS_MAX) {
        g_trace_ops_n++;
        pp("TRACE BltFast(dx=%lu dy=%lu src=%lux%lu flags=0x%lX) caller=%p",
           (unsigned long)dx, (unsigned long)dy,
           s ? (unsigned long)s->w : 0UL, s ? (unsigned long)s->h : 0UL,
           (unsigned long)flags, __builtin_return_address(0));
    }
    if (g_debug_blit) {
        if (!g_log) log_open();
        pp("BLTFAST dst=%lux%lu dx=%lu dy=%lu src=%lux%lu srcrect=%ld,%ld,%ld,%ld flags=0x%lX",
           (unsigned long)d->w, (unsigned long)d->h, (unsigned long)dx, (unsigned long)dy,
           s ? (unsigned long)s->w : 0UL, s ? (unsigned long)s->h : 0UL,
           srcrect ? (long)srcrect->left : -1L, srcrect ? (long)srcrect->top : -1L,
           srcrect ? (long)srcrect->right : -1L, srcrect ? (long)srcrect->bottom : -1L,
           (unsigned long)flags);
    }
    if (s) blit_copy(d, &dr, s, srcrect, (flags & 0x00000001UL) ? 1 : 0);   /* DDBLTFAST_SRCCOLORKEY */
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

/* ---------------- CreateFileA IAT 修正（Win11 兼容） ----------------
 * 根因：Tgs.exe 的 FUN_00415870（读档/战役 .Tgs/.mis 条目读取）在栈上构造
 * SECURITY_ATTRIBUTES 时只写了 nLength=12，bInheritHandle / lpSecurityDescriptor
 * 保留栈垃圾。Win9x 不校验，Win11 会校验 lpSecurityDescriptor，导致 CreateFileA
 * 返回 INVALID_HANDLE_VALUE → 读档/独立战场列表为空（第一次打开必现）。
 * 处理：把 Tgs.exe 导入表里的 CreateFileA 换成包装函数，统一传 NULL 安全属性。
 */
typedef HANDLE (WINAPI *PFN_CreateFileA)(LPCSTR, DWORD, DWORD, LPSECURITY_ATTRIBUTES, DWORD, DWORD, HANDLE);
static PFN_CreateFileA g_real_cfa = NULL;

/* MCI 视频调试：记录 mciSendCommandA 调用（之后用于缩放视频目标矩形） */
typedef DWORD (WINAPI *PFN_mciSendCommandA)(UINT, UINT, DWORD_PTR, DWORD_PTR);
static PFN_mciSendCommandA g_real_mci = NULL;
static int g_mci_logged = 0;
static DWORD WINAPI hook_mciSendCommandA(UINT dev, UINT msg, DWORD_PTR flags, DWORD_PTR parms)
{
    /* MCI_PUT + MCI_DGV_RECT：把视频目标矩形按“强制分辨率/当前低分辨率模式”放大，
       否则动画会缩在放大窗口的左上角。字段布局实测为 RECT{x,y,w,h}（parms+4 起）。 */
    if (msg == 0x0842 && (flags & 0x00040000) && parms && g_force_screen_w > 0) {
        int target_w = g_force_screen_w * (g_scale > 0 ? g_scale : 1);
        int target_h = g_force_screen_h * (g_scale > 0 ? g_scale : 1);
        if (g_mode_w > 0 && g_mode_h > 0 && (target_w > g_mode_w || target_h > g_mode_h)) {
            DWORD *p = (DWORD *)parms;
            p[1] = p[1] * (DWORD)target_w / (DWORD)g_mode_w;
            p[2] = p[2] * (DWORD)target_h / (DWORD)g_mode_h;
            p[3] = p[3] * (DWORD)target_w / (DWORD)g_mode_w;
            p[4] = p[4] * (DWORD)target_h / (DWORD)g_mode_h;
            if (!g_dib_scaled_logged) {
                g_dib_scaled_logged = 1;
                if (!g_log) log_open();
                pp("MCI_PUT 视频矩形放大: mode=%dx%d target=%dx%d -> %lu,%lu %lux%lu",
                   g_mode_w, g_mode_h, target_w, target_h,
                   (unsigned long)p[1], (unsigned long)p[2],
                   (unsigned long)p[3], (unsigned long)p[4]);
            }
        }
    }
    if (g_mci_logged < 24) {
        g_mci_logged++;
        if (!g_log) log_open();
        if (parms) {
            DWORD *p = (DWORD *)parms;
            pp("mciSendCommand(dev=%u msg=0x%X flags=0x%lX p0=%08lX p1=%08lX p2=%08lX p3=%08lX p4=%08lX p5=%08lX)",
               (unsigned)dev, (unsigned)msg, (unsigned long)flags,
               (unsigned long)p[0], (unsigned long)p[1], (unsigned long)p[2],
               (unsigned long)p[3], (unsigned long)p[4], (unsigned long)p[5]);
        } else {
            pp("mciSendCommand(dev=%u msg=0x%X flags=0x%lX parms=NULL)", (unsigned)dev, (unsigned)msg, (unsigned long)flags);
        }
    }
    return g_real_mci ? g_real_mci(dev, msg, flags, parms) : 0;
}

/* 游戏会 SetCursor 成系统箭头；统一改成 NULL，避免窗口化时出现白色系统光标 */
typedef HCURSOR (WINAPI *PFN_SetCursor)(HCURSOR);
static PFN_SetCursor g_real_setcursor = NULL;
static int g_setcursor_logged = 0;
static HCURSOR WINAPI hook_SetCursor(HCURSOR cur)
{
    if (!g_setcursor_logged) {
        g_setcursor_logged = 1;
        if (!g_log) log_open();
        pp("SetCursor(%p) -> 强制隐藏系统光标", (void *)cur);
    }
    return g_real_setcursor ? g_real_setcursor(NULL) : NULL;
}

static int WINAPI hook_SetDIBitsToDevice(HDC hdc, int xd, int yd, DWORD w, DWORD hh,
                                         int xs, int ys, UINT start, UINT lines,
                                         const void *bits, const BITMAPINFO *bmi, UINT cu)
{
    static int dib_dbg = 0;
    if (dib_dbg < 12 && g_game_hwnd) {
        HWND dwnd = g_gwdc ? g_gwdc(hdc) : NULL;
        if (dwnd == g_game_hwnd || g_mode_w <= 640) {
            dib_dbg++;
            if (!g_log) log_open();
            pp("SetDIBitsToDevice(dc=%p wnd=%p w=%lu h=%lu dest=%d,%d src=%d,%d mode=%dx%d)",
               (void *)hdc, (void *)dwnd, (unsigned long)w, (unsigned long)hh,
               xd, yd, xs, ys, g_mode_w, g_mode_h);
        }
    }
    /* 只处理“整帧画到游戏窗口”的情况：视频/标题/过场 */
    if (g_game_hwnd && g_mode_w > 0 && w >= 320 && hh >= 200) {
        HWND wnd = g_gwdc ? g_gwdc(hdc) : NULL;
        if (wnd == g_game_hwnd && g_stretchdibits) {
            RECT cr;
            if (GetClientRect(g_game_hwnd, &cr) && cr.right > 0 && cr.bottom > 0) {
                int cw = (int)cr.right, ch = (int)cr.bottom;
                if (cw != (int)w || ch != (int)hh) {
                    int r = g_stretchdibits(hdc, 0, 0, cw, ch, xs, ys, (int)w, (int)hh,
                                            bits, bmi, DIB_RGB_COLORS, SRCCOPY);
                    if (!g_dib_scaled_logged) {
                        g_dib_scaled_logged = 1;
                        if (!g_log) log_open();
                        pp("SetDIBitsToDevice 缩放: %lux%lu -> 客户区 %dx%d", (unsigned long)w, (unsigned long)hh, cw, ch);
                    }
                    return r;
                }
            }
        }
    }
    return g_real_setdibits ? g_real_setdibits(hdc, xd, yd, w, hh, xs, ys, start, lines, bits, bmi, cu) : 0;
}

static HANDLE WINAPI hook_CreateFileA(LPCSTR name, DWORD access, DWORD share,
                                      LPSECURITY_ATTRIBUTES sa, DWORD disp,
                                      DWORD flags, HANDLE tmpl)
{
    if (!g_real_cfa) return INVALID_HANDLE_VALUE;
    if (sa) {
        if (!g_log) log_open();
        pp("CreateFileA sanitize SECURITY_ATTRIBUTES: %s (len=%lu inherit=%ld sd=%p -> NULL)",
           name ? name : "?", (unsigned long)sa->nLength, (long)sa->bInheritHandle,
           (void *)sa->lpSecurityDescriptor);
        sa = NULL;
    }
    return g_real_cfa(name, access, share, sa, disp, flags, tmpl);
}

static void patch_iat_one(const char *funcname, void *hookfn, void **orig)
{
    HMODULE exe = GetModuleHandleA(NULL);
    IMAGE_DOS_HEADER *dos;
    IMAGE_NT_HEADERS *nt;
    IMAGE_IMPORT_DESCRIPTOR *imp;
    DWORD imp_rva;
    if (!exe) return;
    dos = (IMAGE_DOS_HEADER *)exe;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return;
    nt = (IMAGE_NT_HEADERS *)((BYTE *)exe + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return;
    imp_rva = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    if (!imp_rva) return;
    imp = (IMAGE_IMPORT_DESCRIPTOR *)((BYTE *)exe + imp_rva);
    for (; imp->Name; imp++) {
        IMAGE_THUNK_DATA *orig_thunk, *first;
        int i;
        if (!imp->OriginalFirstThunk || !imp->FirstThunk) continue;
        orig_thunk = (IMAGE_THUNK_DATA *)((BYTE *)exe + imp->OriginalFirstThunk);
        first = (IMAGE_THUNK_DATA *)((BYTE *)exe + imp->FirstThunk);
        for (i = 0; orig_thunk[i].u1.AddressOfData; i++) {
            IMAGE_IMPORT_BY_NAME *ibn;
            DWORD old;
            if (IMAGE_SNAP_BY_ORDINAL(orig_thunk[i].u1.Ordinal)) continue;
            ibn = (IMAGE_IMPORT_BY_NAME *)((BYTE *)exe + orig_thunk[i].u1.AddressOfData);
            if (strcmp((const char *)ibn->Name, funcname) != 0) continue;
            if (!*orig) *orig = (void *)first[i].u1.Function;
            if (VirtualProtect(&first[i].u1.Function, sizeof(void *), PAGE_READWRITE, &old)) {
                first[i].u1.Function = (ULONG_PTR)hookfn;
                VirtualProtect(&first[i].u1.Function, sizeof(void *), old, &old);
                if (!g_log) log_open();
                pp("IAT patched %s at %p (orig=%p)", funcname, (void *)&first[i].u1.Function, *orig);
            }
            return;
        }
    }
}

static void patch_iat_createfilea(void)
{
    patch_iat_one("CreateFileA", (void *)hook_CreateFileA, (void **)&g_real_cfa);
    patch_iat_one("GetSystemMetrics", (void *)hook_GetSystemMetrics, (void **)&g_real_gsm);
    patch_iat_one("GetCursorPos", (void *)hook_GetCursorPos, (void **)&g_real_gcp);
    patch_iat_one("SetDIBitsToDevice", (void *)hook_SetDIBitsToDevice, (void **)&g_real_setdibits);
    patch_iat_one("mciSendCommandA", (void *)hook_mciSendCommandA, (void **)&g_real_mci);
    patch_iat_one("SetCursor", (void *)hook_SetCursor, (void **)&g_real_setcursor);
    if (!g_stretchdibits) g_stretchdibits = (PFN_StretchDIBits)GetProcAddress(GetModuleHandleA("gdi32.dll"), "StretchDIBits");
    if (!g_gwdc) g_gwdc = (PFN_GetWindowFromDC)GetProcAddress(GetModuleHandleA("user32.dll"), "GetWindowFromDC");
}

/* ---------------- 逻辑层 hook 模块（M1：注入/hook 架构骨架） ----------------
 * 分工：ddraw.dll 代理只做“呈现层”（假 DirectDraw / 表面 / GDI 输出）；
 *       需要进到游戏代码里做的修复（分辨率、选中框、输入/DPI）放到独立的
 *       tgs-hook.dll，由本代理在进程初始化时加载，入口 TgsHook_Init()。
 *       将来若改用“启动器 + 注入”，注入器复用同一个 tgs-hook.dll / 同一入口，
 *       代理这一层不用改。
 * 加载时机：DllMain(PROCESS_ATTACH) —— 进程刚起、游戏代码还没执行，能覆盖全
 *       部调用；此处是从 ddraw.dll 的 DllMain 里嵌套 LoadLibrary 同目录简单 DLL，
 *       该 DLL 的 DllMain 只登记句柄，不做 LoadLibrary/等线程等危险操作。
 * 开关：TGS_HOOK=0 关闭（不加载）；TGS_HOOK_DLL=<绝对路径> 指定模块（调试用）。
 * 失败策略：模块缺失/加载失败/初始化失败都只写日志，游戏照常运行（保持稳定版行为）。
 */
static HMODULE g_hookmod = NULL;

/* ---------------- M3 补丁表（工程债 #12）：按目标指纹选站点 ----------------
 * 补丁 = 对 Tgs.exe 代码段的定点字节替换；不同版本/发行版地址不同，所以补丁不硬编码在
 * 函数体里，而是「目标指纹 → 站点表」，加新版本只加一条 profile，不改应用逻辑。
 * 指纹 = PE TimeDateStamp + SizeOfImage（启动时从主模块头读取，不需要读文件）：
 *   已知唯一版本：Tgs.exe 1999-05-08，368,640 B，SHA-256 79A76037…B309F
 * 未命中任何指纹时只记日志、不写任何字节（安全失败）。
 *
 * M3 修复内容：SystemPak 的 SelfFrame/CellFrame/RouteRed 是双变体 PAKB（565 数据在前半、
 * 555 数据在后半，加载器按显示模式二选一）。实测 SelfFrame 的 555 变体解出来是整行红色横条
 * （0x7C00），565 变体是完整的黄/红六边形；本机中间层是 555 呈现管线，游戏因此选中坏掉的
 * 555 变体。补丁把 SelfFrame / CellFrame 加载调用点传给 loader 的 mode 参数改成 0（= 选 565 变体），
 * 不改全局 555/565 模式标志、不改 Tgs.exe 文件；565 的黄/红位型（0xFFE0/0xF800）在 555
 * 呈现管线下正好显示为黄/红。TGS_SELF_565=0 可关闭本修复用于对比。
 *
 * M3b 地图栅格（2026-11-30）：地图栅格是把 CellFrame.pa1 平铺到所有六角格上；它同样选中
 * 了损坏的 555 半（整行 0x7C00 红条），地图上表现为满屏红/黄条带。第 2 个站点把 CellFrame
 * 加载点的 mode 也改成 0（0x3CF33: 8B 15 C4 82 45 00 -> 31 D2 90 90 90 90，6 字节）。 */
typedef struct {
    unsigned long  rva;        /* 相对主模块基址的偏移（文件 RVA；VA = ImageBase + RVA） */
    unsigned char  orig[8];    /* 写前核对的原始字节 */
    unsigned char  pat[8];     /* 目标字节 */
    int            len;
    const char    *note;
} patch_site;

typedef struct {
    const char       *label;
    unsigned long     time_date_stamp;
    unsigned long     size_of_image;
    const patch_site *sites;
    int               count;
} target_profile;

static const patch_site k_self565_sites[] = {
    { 0x3CF56UL,
      { 0xA1, 0xC4, 0x82, 0x45, 0x00, 0x90 },
      { 0x31, 0xC0, 0x90, 0x90, 0x90, 0x90 },
      5, "SelfFrame.pa1 加载 mode -> 0（选 PAKB 565 半）" },
    /* 地图栅格：FUN_0043cd70 里 CellFrame 的加载点同样按全局模式取 555 半；
       555 半解出来是整行红色横条（0x7C00），地图上平铺后即“红/黄条带”bug。
       把该点传给 loader 的 mode 也改为 0（565 半），不改全局模式标志。 */
    { 0x3CF33UL,
      { 0x8B, 0x15, 0xC4, 0x82, 0x45, 0x00 },
      { 0x31, 0xD2, 0x90, 0x90, 0x90, 0x90 },
      6, "CellFrame.pa1 加载 mode -> 0（地图栅格，选 PAKB 565 半）" }
};

static const target_profile k_targets[] = {
    { "Tgs.exe 1999-05-08 / 368,640 B", 0x37340BEBUL, 0x206000UL,
      k_self565_sites, (int)(sizeof(k_self565_sites) / sizeof(k_self565_sites[0])) }
};

/* 读主模块 PE 头里的 TimeDateStamp / SizeOfImage（用于选补丁 profile） */
static int read_module_pe_id(unsigned long *ts, unsigned long *img)
{
    unsigned char *b = (unsigned char *)GetModuleHandleA(NULL);
    unsigned long pe;
    if (!b || b[0] != 'M' || b[1] != 'Z') return 0;
    pe = *(unsigned long *)(b + 0x3C);
    if (pe > 0x1000) return 0;
    if (b[pe] != 'P' || b[pe + 1] != 'E' || b[pe + 2] != 0 || b[pe + 3] != 0) return 0;
    *ts = *(unsigned long *)(b + pe + 8);
    *img = *(unsigned long *)(b + pe + 24 + 56);
    return 1;
}

static void patch_systempak_565(void)
{
    char env[8];
    DWORD n;
    unsigned long ts = 0, img = 0;
    const target_profile *tp = NULL;
    int i, done = 0;

    if (!g_log) log_open();
    n = GetEnvironmentVariableA("TGS_SELF_565", env, (DWORD)sizeof(env));
    if (n == 1 && env[0] == '0') {
        pp("M3: SystemPak 565 变体补丁被 TGS_SELF_565=0 关闭");
        return;
    }
    if (!read_module_pe_id(&ts, &img)) {
        pp("M3: 无法读取主模块 PE 头，跳过补丁（安全失败）");
        return;
    }
    for (i = 0; i < (int)(sizeof(k_targets) / sizeof(k_targets[0])); i++) {
        if (k_targets[i].time_date_stamp == ts && k_targets[i].size_of_image == img) {
            tp = &k_targets[i];
            break;
        }
    }
    if (!tp) {
        pp("M3: 补丁表无匹配目标（TimeDateStamp=0x%lX SizeOfImage=0x%lX），跳过",
           (unsigned long)ts, (unsigned long)img);
        return;
    }
    pp("M3: 目标识别 %s（TimeDateStamp=0x%lX SizeOfImage=0x%lX）",
       tp->label, (unsigned long)ts, (unsigned long)img);
    for (i = 0; i < tp->count; i++) {
        unsigned char *p = (unsigned char *)((DWORD_PTR)GetModuleHandleA(NULL) + tp->sites[i].rva);
        DWORD old;
        if (memcmp(p, tp->sites[i].orig, tp->sites[i].len) != 0) {
            pp("M3: 补丁点 RVA 0x%lX 原字节不符，跳过（%s）",
               (unsigned long)tp->sites[i].rva, tp->sites[i].note);
            continue;
        }
        if (!VirtualProtect(p, tp->sites[i].len, PAGE_EXECUTE_READWRITE, &old)) {
            pp("M3: 补丁点 RVA 0x%lX VirtualProtect 失败 err=%lu",
               (unsigned long)tp->sites[i].rva, (unsigned long)GetLastError());
            continue;
        }
        memcpy(p, tp->sites[i].pat, tp->sites[i].len);
        VirtualProtect(p, tp->sites[i].len, old, &old);
        FlushInstructionCache(GetCurrentProcess(), p, tp->sites[i].len);
        done++;
    }
    pp("M3: SystemPak 565 变体补丁已应用 %d/%d 处（SelfFrame/CellFrame）", done, tp->count);
}

static void hookmod_load(void)
{
    char path[MAX_PATH];
    char env[MAX_PATH];
    DWORD n;
    HMODULE m;
    typedef int (__cdecl *PFN_INIT)(void);
    PFN_INIT init;

    if (g_hookmod) return;
    if (!g_log) log_open();
    n = GetEnvironmentVariableA("TGS_HOOK", env, (DWORD)sizeof(env));
    if (n == 1 && env[0] == '0') {
        pp("hook module: disabled by TGS_HOOK=0");
        return;
    }
    n = GetEnvironmentVariableA("TGS_HOOK_DLL", path, MAX_PATH);
    if (!n || n >= MAX_PATH) {
        char *p;
        n = GetModuleFileNameA(g_self, path, MAX_PATH);
        if (!n || n >= MAX_PATH) {
            pp("hook module: failed to resolve ddraw.dll path");
            return;
        }
        p = strrchr(path, '\\');
        if (!p) {
            pp("hook module: bad ddraw.dll path '%s'", ansi_to_utf8(path));
            return;
        }
        strcpy(p + 1, "tgs-hook.dll");
    }
    m = LoadLibraryA(path);
    if (!m) {
        pp("hook module: LoadLibrary failed '%s' err=%lu", ansi_to_utf8(path), (unsigned long)GetLastError());
        return;
    }
    g_hookmod = m;
    init = (PFN_INIT)GetProcAddress(m, "TgsHook_Init");
    if (!init) {
        pp("hook module: '%s' has no TgsHook_Init export", ansi_to_utf8(path));
        return;
    }
    pp("hook module: loaded '%s' (%p), TgsHook_Init -> %d", ansi_to_utf8(path), (void *)m, init());
}

/* 工程债 #10：逻辑层加载时机（已评估，含逃生门）。
 * 约束（实测，2026-11-30）：游戏在 DirectDraw 初始化**之前**就调用 GetSystemMetrics
 *   （日志：t=2087718 forced screen；t=2091796 DirectDrawCreate），所以若把逻辑层推迟到
 *   「首次 DDraw 导出调用」再加载，M2 的 GetSystemMetrics 链式 hook 会漏掉启动期调用
 *   （hook-smoke 实测：拦截 0 次，4 条断言 FAIL）。
 * 因此默认仍在 DllMain 里加载（早于任何游戏代码），风险用以下事实控制：
 *   - 被加载的 tgs-hook.dll 的 DllMain 只保存 hInstance，不做 LoadLibrary/建线程/等待；
 *   - TgsHook_Init 只调用 GetModuleHandle/GetProcAddress/VirtualProtect 等，不触发新 DLL 加载；
 *   - 加载/初始化失败一律只写日志，游戏照常运行。
 * 逃生门 TGS_HOOK_LAZY=1：改为「首次 DDraw 导出调用时加载」。适合排查 DllMain 加载问题时使用，
 *   代价是启动早期的 GetSystemMetrics 不经过逻辑层（呈现层自己的解析仍生效）。 */
static void init_once(void)
{
    if (InterlockedCompareExchange(&g_inited, 1, 0) != 0) return;
    log_open();
    vts_init();
    hookmod_load();
}

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        char early[8];
        DWORD n;
        g_self = inst;
        DisableThreadLibraryCalls(inst);
        load_scale();
        load_force_screen();
        load_window_opts();
        patch_iat_createfilea();
        /* 纯内存操作（PE 头读取 + VirtualProtect + 写字节），不涉及 LoadLibrary，DllMain 里安全 */
        patch_systempak_565();
        n = GetEnvironmentVariableA("TGS_HOOK_LAZY", early, (DWORD)sizeof(early));
        if (n == 1 && early[0] == '1') {
            if (!g_log) log_open();
            pp("hook module: TGS_HOOK_LAZY=1，延迟到首次 DDraw 调用（启动早期 GetSystemMetrics 不经过逻辑层）");
        } else {
            hookmod_load();
        }
    }
    return TRUE;
}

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
        pp("    #%u %p %s+0x%lX", (unsigned)i, frames[i], ansi_to_utf8(path),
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
    pp("  caller ret=%p module='%s' -> %s", return_address, ansi_to_utf8(path), game ? "GAME/SHIM(fake)" : "非游戏(转发真 ddraw)");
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
    init_once();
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
    init_once();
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
    init_once();
    real_load();
    pp("DirectDrawCreateClipper -> 转发给系统 ddraw");
    if (!g_real_create_clipper) return E_FAIL;
    return ((F)g_real_create_clipper)(flags, out, outer);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateA(LPDDENUMCALLBACKA cb, LPVOID ctx)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKA, LPVOID);
    init_once();
    real_load();
    if (!g_real_enum_a) return E_FAIL;
    return ((F)g_real_enum_a)(cb, ctx);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateW(LPDDENUMCALLBACKW cb, LPVOID ctx)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKW, LPVOID);
    init_once();
    real_load();
    if (!g_real_enum_w) return E_FAIL;
    return ((F)g_real_enum_w)(cb, ctx);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateExA(LPDDENUMCALLBACKEXA cb, LPVOID ctx, DWORD flags)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKEXA, LPVOID, DWORD);
    init_once();
    real_load();
    if (!g_real_enum_ex_a) return E_FAIL;
    return ((F)g_real_enum_ex_a)(cb, ctx, flags);
}

__declspec(dllexport) HRESULT WINAPI DirectDrawEnumerateExW(LPDDENUMCALLBACKEXW cb, LPVOID ctx, DWORD flags)
{
    typedef HRESULT (WINAPI *F)(LPDDENUMCALLBACKEXW, LPVOID, DWORD);
    init_once();
    real_load();
    if (!g_real_enum_ex_w) return E_FAIL;
    return ((F)g_real_enum_ex_w)(cb, ctx, flags);
}
