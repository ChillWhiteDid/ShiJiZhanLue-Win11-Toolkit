/*
 * tgs-hook.h — 《世纪战略》(Tgs.exe) 游戏逻辑层 hook 模块（M1 骨架）
 *
 * 分层定位：
 *   - ddraw.dll 代理（shim/proxy/ddraw-proxy.c）= 呈现层：假 DirectDraw、表面、GDI 输出；
 *   - 本模块（bin/tgs-hook.dll）= 逻辑层：需要进到游戏代码/内存里才能做的修复，
 *     例如分辨率改造（GetSystemMetrics）、选中框画法、输入/DPI 等。
 *
 * 加载方式：ddraw.dll 代理在进程初始化时 LoadLibrary 并调用 TgsHook_Init()；
 *           将来启动器注入也复用同一入口，模块本身不关心“谁加载我”。
 *
 * 构建：build\build-hook.bat → bin\tgs-hook.dll
 * 日志：默认 <tgs-hook.dll 所在目录>\tgs-hook.log，TGS_HOOK_LOG 可覆盖
 * 开关：TGS_HOOK=0 关闭；TGS_HOOK_DEBUG=1 详细日志
 *
 * 返回值约定：0 = 成功；1 = 已初始化（幂等）；负数 = 失败。
 */
#ifndef TGS_HOOK_H
#define TGS_HOOK_H

#include <windows.h>
#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

#define TGS_HOOK_VERSION "0.1.0-M1"

#define TGS_HOOK_OK            0
#define TGS_HOOK_ALREADY       1
#define TGS_HOOK_ERR_ENV     (-1)
#define TGS_HOOK_ERR_TARGET  (-2)
#define TGS_HOOK_ERR_LOG     (-3)
#define TGS_HOOK_ERR_PATCH   (-4)

#ifndef TGS_HOOK_API
#define TGS_HOOK_API __declspec(dllexport)
#endif

/* 由宿主在 LoadLibrary 之后调用一次；可重复调用（幂等）。 */
TGS_HOOK_API int  __cdecl TgsHook_Init(void);
TGS_HOOK_API void __cdecl TgsHook_Shutdown(void);

/*
 * 通用 IAT hook：在 target 模块的导入表里找到 dll!func，替换成 hook，
 * 原函数指针写入 *orig（因此可与已有 hook 链式叠加，例如 ddraw 代理自己的 hook）。
 *   - dll 大小写不敏感，通常传 "USER32.dll" / "DDRAW.dll"；
 *   - func 支持按名称（"GetSystemMetrics"）或按序号（"#1"）；
 *   - 返回 0 成功，负数失败（LastError 风格见返回值定义）。
 */
TGS_HOOK_API int __cdecl TgsIatHook(HMODULE target, const char *dll, const char *func,
                                    void *hook, void **orig);
TGS_HOOK_API int __cdecl TgsIatUnhook(HMODULE target, const char *dll, const char *func);

/*
 * 游戏代码内联补丁：写前核对 expect 字节（版本不符就拒绝写入，防止改错位置），
 * 写后恢复页保护并刷新指令缓存。expect 传 NULL 表示跳过核对（不推荐）。
 * 用于 M3 选中框这类“游戏自己画错”的修复，M1 只提供引擎，不用于游戏代码。
 */
TGS_HOOK_API int __cdecl TgsInlinePatch(void *va, const void *expect, size_t expect_len,
                                        const void *write, size_t write_len);

/* vtable 指针替换（index 从 0 计；COM 对象 index 0 是 QueryInterface）。 */
TGS_HOOK_API int __cdecl TgsVtableHook(void **vtable, unsigned index, void *hook, void **orig);

/* 日志（宿主也可调用；模块未初始化时为空操作）。 */
TGS_HOOK_API void __cdecl TgsLog(const char *fmt, ...);

#ifdef __cplusplus
}
#endif

#endif /* TGS_HOOK_H */
