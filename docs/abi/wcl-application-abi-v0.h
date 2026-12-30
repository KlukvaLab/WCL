#ifndef WCL_APPLICATION_ABI_V0_H
#define WCL_APPLICATION_ABI_V0_H

/*
 * Proposed WCL Application ABI v0.
 * This header is a design artifact, not yet a frozen compatibility promise.
 * All strings and byte buffers are length-delimited; no allocator crosses ABI.
 */
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WCL_ABI_MAJOR 0u
#define WCL_ABI_MINOR 1u

#define WCL_CAP_WINDOW_MANAGEMENT (UINT64_C(1) << 0)

/* Status values are fixed-width integers, not compiler-sized C enums. */
typedef int32_t WclStatus;
#if defined(__cplusplus)
static_assert(sizeof(WclStatus) == 4, "WclStatus must be 32-bit");
#else
_Static_assert(sizeof(WclStatus) == 4, "WclStatus must be 32-bit");
#endif
#define WCL_OK                 ((WclStatus)0)
#define WCL_E_INVALID_ARGUMENT ((WclStatus)1)
#define WCL_E_UNSUPPORTED      ((WclStatus)2)
#define WCL_E_INVALID_HANDLE   ((WclStatus)3)
#define WCL_E_WRONG_THREAD     ((WclStatus)4)
#define WCL_E_INVALID_STATE    ((WclStatus)5)
#define WCL_E_INTERNAL         ((WclStatus)6)

/* Opaque numeric token. Zero is always invalid; never a native pointer. */
typedef uint64_t WclWindowHandle;
#if defined(__cplusplus)
static_assert(sizeof(WclWindowHandle) == 8, "WclWindowHandle must be 64-bit");
#else
_Static_assert(sizeof(WclWindowHandle) == 8, "WclWindowHandle must be 64-bit");
#endif

/* Borrowed UTF-8 / byte span. The callee must not retain data after return. */
typedef struct WclUtf8Span {
    const uint8_t *data;
    uint64_t length;
} WclUtf8Span;

typedef struct WclByteSpan {
    const uint8_t *data;
    uint64_t length;
} WclByteSpan;

typedef struct WclHostApi {
    uint32_t struct_size;
    uint32_t abi_major;
    uint32_t abi_minor;
    uint32_t reserved0;
    uint64_t capabilities;
    void *host_context;

    WclStatus (*window_create)(
        void *host_context,
        WclUtf8Span xaml_utf8,
        WclWindowHandle *out_window);
    WclStatus (*window_set_title)(
        void *host_context,
        WclWindowHandle window,
        WclUtf8Span title_utf8);
    WclStatus (*window_set_icon_png)(
        void *host_context,
        WclWindowHandle window,
        WclByteSpan png_bytes);
    WclStatus (*window_show)(void *host_context, WclWindowHandle window);
    WclStatus (*window_hide)(void *host_context, WclWindowHandle window);
    WclStatus (*window_close)(void *host_context, WclWindowHandle window);
} WclHostApi;

typedef struct WclApplicationCallbacks {
    uint32_t struct_size;
    uint32_t reserved0;
    void *application_context;

    /* payload is borrowed and valid only for the duration of this callback. */
    WclStatus (*on_event)(
        void *application_context,
        WclWindowHandle window,
        uint64_t event_id,
        WclUtf8Span payload_json);
    WclStatus (*on_window_closed)(
        void *application_context,
        WclWindowHandle window);
    WclStatus (*on_shutdown)(void *application_context);
} WclApplicationCallbacks;

/* Exported by the Kotlin/Native application shared library. */
WclStatus wcl_app_start(
    const WclHostApi *host_api,
    WclApplicationCallbacks *out_callbacks);

#ifdef __cplusplus
}
#endif
#endif /* WCL_APPLICATION_ABI_V0_H */
