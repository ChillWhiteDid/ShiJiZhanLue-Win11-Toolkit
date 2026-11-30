/*
 * tgs-hook.c — 《世纪战略》(Tgs.exe) 游戏逻辑层 hook 模块（M1 骨架）
 *
 * M1 范围（只搭骨架，不改变游戏行为）：
 *   1. 目标校验：不是分析过的 Tgs.exe（368,640 B / TimeDateStamp 0x37340BEB /
 *      3 段代码签名）就只写日志、绝不安装 hook 或写游戏内存；
 *   2. 通用引擎：IAT hook（保存原指针，可链式叠加）、inline patch（写前核对
 *      期望字节）、vtable hook；
 *   3. 引擎自检：在私有内存上做“写入 → 执行 → 还原”自检，不碰游戏代码；
 *   4. 示范 hook：链式接住游戏导入的 GetSystemMetrics（透传不改行为），
 *      用来验证 M2 分辨率改造要用的机制确实成立。
 *
 * 加载：ddraw.dll 代理 DllMain → LoadLibrary("tgs-hook.dll") → TgsHook_Init()。
 * 构建：build\build-hook.bat → bin\tgs-hook.dll
 * 日志：默认 <tgs-hook.dll 所在目录>\tgs-hook.log；TGS_HOOK_LOG 覆盖；设了 TGS_ARTIFACT_DIR
 *       时写到 <TGS_ARTIFACT_DIR>\logs\tgs-hook.log（start-game/hook-smoke 默认仓库 tmp\）。
 * 开关：TGS_HOOK=0 关闭全部 hook；TGS_HOOK_DEBUG=1 详细日志。
 *
 * 安全约定：
 *   - 目标校验/自检任一不过，模块只写日志，不安装 hook、不写游戏内存；
 *   - TgsInlinePatch 写前必须核对 expect 字节，版本不符就拒绝写入；
 *   - 所有 hook 都保存原函数指针，天然支持与已有 hook 链式叠加。
 */

#define _WIN32_WINNT 0x0601
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <stdlib.h>

#include "tgs-hook.h"

/* ---------------- 内部接口（同 DLL 内另一个编译单元） ---------------- */
int  TgsHooks_InstallAll(void);
long TgsHooks_GetSystemMetricsCalls(void);

/* ---------------- 全局状态 ---------------- */
static HINSTANCE g_self = NULL;
static FILE     *g_log = NULL;
static HMODULE   g_game = NULL;
static int       g_enabled = 1;
static int       g_debug = 0;
static LONG      g_init_state = 0;

/* ---------------- 日志 ---------------- */
static void log_open(void)
{
    char path[MAX_PATH];
    DWORD n;
    if (g_log) return;
    n = GetEnvironmentVariableA("TGS_HOOK_LOG", path, (DWORD)sizeof(path));
    if (!n || n >= (DWORD)sizeof(path)) {
        const char *ad = getenv("TGS_ARTIFACT_DIR");   /* 统一产物目录：<TGS_ARTIFACT_DIR>\logs\tgs-hook.log */
        if (ad && ad[0]) {
            char dir[MAX_PATH];
            CreateDirectoryA(ad, NULL);
            sprintf(dir, "%s\\logs", ad);
            CreateDirectoryA(dir, NULL);
            sprintf(path, "%s\\tgs-hook.log", dir);
        } else {
            n = GetModuleFileNameA(g_self, path, MAX_PATH);
            if (!n || n >= MAX_PATH) return;
            {
                char *p = strrchr(path, '\\');
                if (!p) return;
                strcpy(p + 1, "tgs-hook.log");
            }
        }
    }
    g_log = fopen(path, "a");
    if (g_log) {
        fprintf(g_log, "=== tgs-hook %s attach pid=%lu t=%lu ===\n",
                TGS_HOOK_VERSION, (unsigned long)GetCurrentProcessId(),
                (unsigned long)GetTickCount());
        fflush(g_log);
    }
}

void __cdecl TgsLog(const char *fmt, ...)
{
    va_list ap;
    if (!g_log || !fmt) return;
    fprintf(g_log, "[%lu] [tid=%lu] ", (unsigned long)GetTickCount(),
            (unsigned long)GetCurrentThreadId());
    va_start(ap, fmt);
    vfprintf(g_log, fmt, ap);
    va_end(ap);
    fputc('\n', g_log);
    fflush(g_log);
}

static int env_flag(const char *name, int defval)
{
    char buf[16];
    DWORD n = GetEnvironmentVariableA(name, buf, (DWORD)sizeof(buf));
    if (!n || n >= (DWORD)sizeof(buf)) return defval;
    if (buf[0] == '0' && buf[1] == 0) return 0;
    if (buf[0] == '1' && buf[1] == 0) return 1;
    return defval;
}

/* Win32 ANSI 字符串（GetModuleFileNameA 等，本机为 GBK）转 UTF-8。
 * 日志里其他文字来自 UTF-8 源码字符串，不转换就会一半 UTF-8 一半 GBK。 */
static const char *ansi_to_utf8(const char *ansi, char *buf, size_t bufsz)
{
    WCHAR w[MAX_PATH * 2];
    int n;
    if (!buf || bufsz == 0) return ansi;
    if (!ansi) { buf[0] = 0; return buf; }
    n = MultiByteToWideChar(CP_ACP, 0, ansi, -1, w, (int)(sizeof(w) / sizeof(w[0])));
    if (n <= 0 ||
        !WideCharToMultiByte(CP_UTF8, 0, w, -1, buf, (int)bufsz, NULL, NULL)) {
        strncpy(buf, ansi, bufsz - 1);
        buf[bufsz - 1] = 0;
    }
    return buf;
}

/* ---------------- 目标校验 ----------------
 * 指针对应 Tgs.exe SHA-256 79A76037…B309F（368,640 B）。以下 3 段字节由 REA
 * （Ghidra 12.1.4 read_bytes）取得，见 doc/shim/P2.1-hook模块.md：
 *   0x43C9D0  FUN_0043C9D0 入口：全程序唯一 GetSystemMetrics 调用点所在函数（M2）
 *   0x417830  FUN_00417830 入口：555/565 色彩分支的绘制函数（M3 候选 patch 点）
 *   0x43C4A0  SetDisplayMode 调用点之前的代码窗口（M2 分辨率改造候选点）
 * 换目标版本时必须同时更新这里，否则模块拒绝工作。
 */
#define TGS_IMAGE_BASE  0x00400000u
#define TGS_TIMESTAMP   0x37340BEbu
#define TGS_SIZE_IMAGE  0x00206000u
#define TGS_ENTRY_RVA   0x00042C4Bu

typedef struct {
    unsigned va;
    unsigned char expect[16];
} SigWindow;

static const SigWindow g_sigs[] = {
    { 0x0043C9D0u, { 0x83,0xEC,0x1C,0x56,0x8B,0x35,0xE0,0xA1,0x44,0x00,0x6A,0x00,0xFF,0xD6,0x6A,0x01 } },
    { 0x00417830u, { 0x55,0x8B,0xEC,0x83,0xEC,0x50,0x57,0x57,0x56,0x53,0xB8,0x40,0x00,0x00,0x00,0x8B } },
    { 0x0043C4A0u, { 0x50,0xFF,0x51,0x50,0x85,0xC0,0x74,0x12,0xE8,0xD3,0xF9,0xFF,0xFF,0x53,0x68,0x78 } },
};

static int verify_target(void)
{
    char path[MAX_PATH];
    char upath[MAX_PATH * 3];
    char *leaf;
    DWORD n;
    IMAGE_DOS_HEADER *dos;
    IMAGE_NT_HEADERS *nt;
    int i, ok = 1;

    g_game = GetModuleHandleA(NULL);
    if (!g_game) {
        TgsLog("[FAIL] 目标校验: 取不到主模块句柄");
        return TGS_HOOK_ERR_TARGET;
    }
    n = GetModuleFileNameA(g_game, path, MAX_PATH);
    if (!n || n >= MAX_PATH) {
        TgsLog("[FAIL] 目标校验: 取不到主模块路径");
        return TGS_HOOK_ERR_TARGET;
    }
    leaf = strrchr(path, '\\');
    leaf = leaf ? leaf + 1 : path;
    TgsLog("目标进程: %s (pid=%lu, base=%p)", ansi_to_utf8(path, upath, sizeof(upath)),
           (unsigned long)GetCurrentProcessId(), (void *)g_game);
    if (_stricmp(leaf, "Tgs.exe") != 0) {
        TgsLog("[FAIL] 目标校验: 主模块='%s'，不是 Tgs.exe", leaf);
        return TGS_HOOK_ERR_TARGET;
    }
    if ((DWORD_PTR)g_game != (DWORD_PTR)TGS_IMAGE_BASE) {
        TgsLog("[FAIL] 目标校验: 模块基址=%p，期望 0x%08X", (void *)g_game, (unsigned)TGS_IMAGE_BASE);
        ok = 0;
    }
    dos = (IMAGE_DOS_HEADER *)g_game;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || dos->e_lfanew != 0xD8) {
        TgsLog("[FAIL] 目标校验: DOS 头不符 (magic=0x%04X e_lfanew=0x%X)",
               (unsigned)dos->e_magic, (unsigned)dos->e_lfanew);
        return TGS_HOOK_ERR_TARGET;
    }
    nt = (IMAGE_NT_HEADERS *)((BYTE *)g_game + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) {
        TgsLog("[FAIL] 目标校验: PE 签名不符");
        return TGS_HOOK_ERR_TARGET;
    }
    if (nt->FileHeader.Machine != IMAGE_FILE_MACHINE_I386) {
        TgsLog("[FAIL] 目标校验: 不是 i386 (machine=0x%04X)", (unsigned)nt->FileHeader.Machine);
        ok = 0;
    }
    if (nt->FileHeader.TimeDateStamp != TGS_TIMESTAMP) {
        TgsLog("[FAIL] 目标校验: TimeDateStamp=0x%08lX，期望 0x%08lX",
               (unsigned long)nt->FileHeader.TimeDateStamp, (unsigned long)TGS_TIMESTAMP);
        ok = 0;
    }
    if (nt->OptionalHeader.Magic != 0x10B) {
        TgsLog("[FAIL] 目标校验: 不是 PE32 (magic=0x%04X)", (unsigned)nt->OptionalHeader.Magic);
        ok = 0;
    }
    if (nt->OptionalHeader.ImageBase != TGS_IMAGE_BASE) {
        TgsLog("[FAIL] 目标校验: ImageBase=0x%08lX，期望 0x%08lX",
               (unsigned long)nt->OptionalHeader.ImageBase, (unsigned long)TGS_IMAGE_BASE);
        ok = 0;
    }
    if (nt->OptionalHeader.SizeOfImage != TGS_SIZE_IMAGE) {
        TgsLog("[FAIL] 目标校验: SizeOfImage=0x%08lX，期望 0x%08lX",
               (unsigned long)nt->OptionalHeader.SizeOfImage, (unsigned long)TGS_SIZE_IMAGE);
        ok = 0;
    }
    if (nt->OptionalHeader.AddressOfEntryPoint != TGS_ENTRY_RVA) {
        TgsLog("[FAIL] 目标校验: EntryPoint=0x%08lX，期望 0x%08lX",
               (unsigned long)nt->OptionalHeader.AddressOfEntryPoint, (unsigned long)TGS_ENTRY_RVA);
        ok = 0;
    }
    for (i = 0; i < (int)(sizeof(g_sigs) / sizeof(g_sigs[0])); i++) {
        const unsigned char *p = (const unsigned char *)g_game + (g_sigs[i].va - TGS_IMAGE_BASE);
        if (memcmp(p, g_sigs[i].expect, sizeof(g_sigs[i].expect)) != 0) {
            TgsLog("[FAIL] 目标校验: 代码签名 #%d @0x%08X 不符", i, g_sigs[i].va);
            ok = 0;
        }
    }
    if (!ok) return TGS_HOOK_ERR_TARGET;
    TgsLog("目标校验 PASS: Tgs.exe 368,640 B / TimeDateStamp 0x37340BEB / 3 段代码签名一致");
    return 0;
}

/* ---------------- IAT hook 引擎 ---------------- */
#define TGS_MAX_IAT_PATCH 24

typedef struct {
    HMODULE target;
    IMAGE_THUNK_DATA *slot;
    void *orig;
    char tag[96];
} IatPatch;

static IatPatch g_iat_patches[TGS_MAX_IAT_PATCH];
static int g_iat_count = 0;

static IMAGE_IMPORT_DESCRIPTOR *find_import_desc(HMODULE target, const char *dll)
{
    BYTE *base = (BYTE *)target;
    IMAGE_DOS_HEADER *dos;
    IMAGE_NT_HEADERS *nt;
    DWORD rva;
    IMAGE_IMPORT_DESCRIPTOR *imp;
    if (!target) return NULL;
    dos = (IMAGE_DOS_HEADER *)base;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return NULL;
    nt = (IMAGE_NT_HEADERS *)(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return NULL;
    rva = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    if (!rva) return NULL;
    imp = (IMAGE_IMPORT_DESCRIPTOR *)(base + rva);
    for (; imp->Name; imp++) {
        const char *name = (const char *)(base + imp->Name);
        if (_stricmp(name, dll) == 0) return imp;
    }
    return NULL;
}

static int find_iat_slot(HMODULE target, IMAGE_IMPORT_DESCRIPTOR *imp,
                         const char *func, IMAGE_THUNK_DATA **slot)
{
    BYTE *base = (BYTE *)target;
    IMAGE_THUNK_DATA *ilt, *iat;
    int i;
    if (!imp->OriginalFirstThunk || !imp->FirstThunk) return -1;
    ilt = (IMAGE_THUNK_DATA *)(base + imp->OriginalFirstThunk);
    iat = (IMAGE_THUNK_DATA *)(base + imp->FirstThunk);
    if (func[0] == '#') {
        unsigned ord = 0;
        const char *p = func + 1;
        while (*p >= '0' && *p <= '9') ord = ord * 10 + (unsigned)(*p++ - '0');
        if (!ord) return -1;
        for (i = 0; ilt[i].u1.Ordinal; i++) {
            if (IMAGE_SNAP_BY_ORDINAL(ilt[i].u1.Ordinal) &&
                IMAGE_ORDINAL(ilt[i].u1.Ordinal) == ord) {
                *slot = &iat[i];
                return 0;
            }
        }
        return -1;
    }
    for (i = 0; ilt[i].u1.AddressOfData; i++) {
        IMAGE_IMPORT_BY_NAME *ibn;
        if (IMAGE_SNAP_BY_ORDINAL(ilt[i].u1.Ordinal)) continue;
        ibn = (IMAGE_IMPORT_BY_NAME *)(base + ilt[i].u1.AddressOfData);
        if (strcmp((const char *)ibn->Name, func) == 0) {
            *slot = &iat[i];
            return 0;
        }
    }
    return -1;
}

int __cdecl TgsIatHook(HMODULE target, const char *dll, const char *func,
                       void *hook, void **orig)
{
    IMAGE_IMPORT_DESCRIPTOR *imp;
    IMAGE_THUNK_DATA *slot = NULL;
    DWORD old;
    if (!target || !dll || !func || !hook) return -1;
    imp = find_import_desc(target, dll);
    if (!imp) {
        TgsLog("IAT hook %s!%s: 导入表里没有该 DLL", dll, func);
        return -2;
    }
    if (find_iat_slot(target, imp, func, &slot) != 0 || !slot) {
        TgsLog("IAT hook %s!%s: 导入项未找到", dll, func);
        return -3;
    }
    if (orig) *orig = (void *)slot->u1.Function;
    if (!VirtualProtect(&slot->u1.Function, sizeof(void *), PAGE_EXECUTE_READWRITE, &old)) {
        TgsLog("IAT hook %s!%s: VirtualProtect 失败 err=%lu", dll, func, (unsigned long)GetLastError());
        return -4;
    }
    slot->u1.Function = (ULONG_PTR)hook;
    VirtualProtect(&slot->u1.Function, sizeof(void *), old, &old);
    FlushInstructionCache(GetCurrentProcess(), &slot->u1.Function, sizeof(void *));
    TgsLog("IAT hook %s!%s @%p: %p -> %p", dll, func, (void *)slot,
           orig ? *orig : NULL, hook);
    if (g_iat_count < TGS_MAX_IAT_PATCH) {
        IatPatch *p = &g_iat_patches[g_iat_count++];
        p->target = target;
        p->slot = slot;
        p->orig = orig ? *orig : NULL;
        snprintf(p->tag, sizeof(p->tag), "%s!%s", dll, func);
        p->tag[sizeof(p->tag) - 1] = 0;
    }
    return 0;
}

int __cdecl TgsIatUnhook(HMODULE target, const char *dll, const char *func)
{
    char tag[96];
    DWORD old;
    int i;
    if (!target || !dll || !func) return -1;
    snprintf(tag, sizeof(tag), "%s!%s", dll, func);
    tag[sizeof(tag) - 1] = 0;
    for (i = 0; i < g_iat_count; i++) {
        IatPatch *p = &g_iat_patches[i];
        if (p->target != target || strcmp(p->tag, tag) != 0) continue;
        if (!VirtualProtect(&p->slot->u1.Function, sizeof(void *), PAGE_EXECUTE_READWRITE, &old))
            return -2;
        p->slot->u1.Function = (ULONG_PTR)p->orig;
        VirtualProtect(&p->slot->u1.Function, sizeof(void *), old, &old);
        FlushInstructionCache(GetCurrentProcess(), &p->slot->u1.Function, sizeof(void *));
        TgsLog("IAT unhook %s @%p -> %p", tag, (void *)p->slot, p->orig);
        return 0;
    }
    return -3;
}

/* ---------------- inline patch 引擎 ---------------- */
int __cdecl TgsInlinePatch(void *va, const void *expect, size_t expect_len,
                           const void *write, size_t write_len)
{
    DWORD old;
    if (!va || !write || write_len == 0) return -1;
    if (expect && expect_len && memcmp(va, expect, expect_len) != 0) {
        TgsLog("inline patch @%p: 期望字节不符，拒绝写入（版本/地址不匹配）", va);
        return -2;
    }
    if (!VirtualProtect(va, write_len, PAGE_EXECUTE_READWRITE, &old)) {
        TgsLog("inline patch @%p: VirtualProtect 失败 err=%lu", va, (unsigned long)GetLastError());
        return -3;
    }
    memcpy(va, write, write_len);
    VirtualProtect(va, write_len, old, &old);
    FlushInstructionCache(GetCurrentProcess(), va, write_len);
    TgsLog("inline patch @%p: %u 字节已写入", va, (unsigned)write_len);
    return 0;
}

/* ---------------- vtable hook 引擎 ---------------- */
int __cdecl TgsVtableHook(void **vtable, unsigned index, void *hook, void **orig)
{
    void **slot;
    DWORD old;
    if (!vtable || !hook) return -1;
    slot = &vtable[index];
    if (orig) *orig = *slot;
    if (!VirtualProtect(slot, sizeof(void *), PAGE_EXECUTE_READWRITE, &old)) {
        TgsLog("vtable hook [%p+%u]: VirtualProtect 失败 err=%lu",
               (void *)vtable, index, (unsigned long)GetLastError());
        return -2;
    }
    *slot = hook;
    VirtualProtect(slot, sizeof(void *), old, &old);
    TgsLog("vtable hook [%p+%u]: %p -> %p", (void *)vtable, index,
           orig ? *orig : NULL, hook);
    return 0;
}

/* ---------------- 引擎自检（只用自己的内存，不碰游戏代码） ---------------- */
static int WINAPI stub_a(void) { return 11; }
static int WINAPI stub_b(void) { return 22; }

static int selftest_inline(void)
{
    static const unsigned char code_before[6] = { 0xB8, 0x01, 0x00, 0x00, 0x00, 0xC3 };
    static const unsigned char imm_before[4]  = { 0x01, 0x00, 0x00, 0x00 };
    static const unsigned char imm_after[4]   = { 0x02, 0x00, 0x00, 0x00 };
    unsigned char *mem;
    int (*fn)(void);
    int r1, r2, r3, ok;

    mem = (unsigned char *)VirtualAlloc(NULL, 4096, MEM_COMMIT | MEM_RESERVE,
                                        PAGE_EXECUTE_READWRITE);
    if (!mem) {
        TgsLog("自检 inline patch: VirtualAlloc 失败 -> FAIL");
        return -1;
    }
    memcpy(mem, code_before, sizeof(code_before));
    FlushInstructionCache(GetCurrentProcess(), mem, sizeof(code_before));
    fn = (int (*)(void))mem;
    r1 = fn();
    ok = (TgsInlinePatch(mem + 1, imm_before, sizeof(imm_before),
                         imm_after, sizeof(imm_after)) == 0);
    r2 = ok ? fn() : 0;
    ok = ok && (TgsInlinePatch(mem + 1, imm_after, sizeof(imm_after),
                               imm_before, sizeof(imm_before)) == 0);
    r3 = ok ? fn() : 0;
    VirtualFree(mem, 0, MEM_RELEASE);
    TgsLog("自检 inline patch: r1=%d(期望1) r2=%d(期望2) r3=%d(期望1) -> %s",
           r1, r2, r3, (r1 == 1 && r2 == 2 && r3 == 1) ? "PASS" : "FAIL");
    return (r1 == 1 && r2 == 2 && r3 == 1) ? 0 : -2;
}

static int selftest_vtable(void)
{
    typedef int (WINAPI *FN)(void);
    void *vt[2];
    void *orig = NULL;
    int hookrc, r;
    vt[0] = (void *)stub_a;
    vt[1] = NULL;
    hookrc = TgsVtableHook(vt, 0, (void *)stub_b, &orig);
    r = ((FN)vt[0])();
    TgsLog("自检 vtable hook: rc=%d orig=%p(期望%p) call=%d(期望22) -> %s",
           hookrc, orig, (void *)stub_a, r,
           (hookrc == 0 && orig == (void *)stub_a && r == 22) ? "PASS" : "FAIL");
    return (hookrc == 0 && orig == (void *)stub_a && r == 22) ? 0 : -2;
}

/* ---------------- 模块入口 ---------------- */
TGS_HOOK_API int __cdecl TgsHook_Init(void)
{
    int st;
    if (InterlockedCompareExchange(&g_init_state, 1, 0) != 0) return TGS_HOOK_ALREADY;
    g_enabled = env_flag("TGS_HOOK", 1);
    g_debug = env_flag("TGS_HOOK_DEBUG", 0);
    log_open();
    if (!g_log) return TGS_HOOK_ERR_LOG;
    TgsLog("=== tgs-hook %s 初始化开始 (pid=%lu, debug=%d) ===",
           TGS_HOOK_VERSION, (unsigned long)GetCurrentProcessId(), g_debug);
    if (!g_enabled) {
        TgsLog("TGS_HOOK=0：跳过目标校验与全部 hook（模块仅被加载）");
        return TGS_HOOK_OK;
    }
    if (verify_target() != 0) {
        TgsLog("目标校验失败：不安装任何 hook、不写游戏内存");
        return TGS_HOOK_ERR_TARGET;
    }
    st = selftest_inline();
    st = selftest_vtable() | st;
    if (st != 0) {
        TgsLog("引擎自检失败：跳过 hook 安装");
        return TGS_HOOK_ERR_PATCH;
    }
    if (TgsHooks_InstallAll() != 0) {
        TgsLog("[FAIL] M1 示范 hook 安装失败");
        return TGS_HOOK_ERR_PATCH;
    }
    TgsLog("M1 骨架就绪：目标校验 + IAT/inline/vtable 引擎 + 示范链式 hook");
    return TGS_HOOK_OK;
}

TGS_HOOK_API void __cdecl TgsHook_Shutdown(void)
{
    if (!g_log) return;
    TgsLog("=== tgs-hook shutdown: IAT patch=%d, GetSystemMetrics 调用=%ld 次 ===",
           g_iat_count, TgsHooks_GetSystemMetricsCalls());
}

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        g_self = inst;
        DisableThreadLibraryCalls(inst);
    }
    return TRUE;
}
