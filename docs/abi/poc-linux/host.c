#include "../wcl-application-abi-v0.h"

#include <dlfcn.h>
#include <stdio.h>

typedef WclStatus (*WclAppStartFn)(
    const WclHostApi *host_api,
    WclApplicationCallbacks *out_callbacks);

int main(int argc, char **argv) {
    if (argc != 2) {
        fprintf(stderr, "usage: %s /absolute/path/to/application.so\n", argv[0]);
        return 2;
    }

    void *library = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (library == NULL) {
        fprintf(stderr, "dlopen: %s\n", dlerror());
        return 3;
    }

    dlerror();
    WclAppStartFn start = (WclAppStartFn)dlsym(library, "wcl_app_start");
    const char *symbol_error = dlerror();
    if (symbol_error != NULL || start == NULL) {
        fprintf(stderr, "dlsym: %s\n", symbol_error != NULL ? symbol_error : "symbol missing");
        return 4;
    }

    WclHostApi host = {0};
    host.struct_size = (uint32_t)sizeof(host);
    host.abi_major = WCL_ABI_MAJOR;
    host.abi_minor = WCL_ABI_MINOR;

    WclApplicationCallbacks callbacks = {0};
    callbacks.struct_size = (uint32_t)sizeof(callbacks); /* output capacity */
    WclStatus status = start(&host, &callbacks);
    if (status != WCL_OK) {
        fprintf(stderr, "wcl_app_start failed: %d\n", status);
        return 5;
    }

    if (callbacks.struct_size != sizeof(callbacks)) {
        fprintf(stderr, "callback table size mismatch: %u != %zu\n",
                callbacks.struct_size, sizeof(callbacks));
        return 6;
    }

    WclApplicationCallbacks null_host_callbacks = {0};
    null_host_callbacks.struct_size = (uint32_t)sizeof(null_host_callbacks);
    if (start(NULL, &null_host_callbacks) != WCL_E_INVALID_ARGUMENT) {
        fprintf(stderr, "null host table was not rejected\n");
        return 7;
    }

    if (start(&host, NULL) != WCL_E_INVALID_ARGUMENT) {
        fprintf(stderr, "null callback output was not rejected\n");
        return 8;
    }

    WclHostApi short_host = host;
    short_host.struct_size = 1;
    WclApplicationCallbacks short_host_callbacks = {0};
    short_host_callbacks.struct_size = (uint32_t)sizeof(short_host_callbacks);
    if (start(&short_host, &short_host_callbacks) != WCL_E_INVALID_ARGUMENT) {
        fprintf(stderr, "undersized host table was not rejected\n");
        return 9;
    }

    WclHostApi incompatible_host = host;
    incompatible_host.abi_major++;
    WclApplicationCallbacks rejected_callbacks = {0};
    rejected_callbacks.struct_size = (uint32_t)sizeof(rejected_callbacks);
    if (start(&incompatible_host, &rejected_callbacks) != WCL_E_UNSUPPORTED) {
        fprintf(stderr, "major-version mismatch was not rejected\n");
        return 10;
    }

    WclApplicationCallbacks undersized_callbacks = {0};
    undersized_callbacks.struct_size = 1;
    if (start(&host, &undersized_callbacks) != WCL_E_INVALID_ARGUMENT) {
        fprintf(stderr, "undersized callback table was not rejected\n");
        return 11;
    }

    printf("ABI startup OK: host=%zu bytes, callbacks=%zu bytes; rejection checks OK\n",
           sizeof(host), sizeof(callbacks));

    /* Intentionally do not dlclose: runtime unload safety is not established. */
    return 0;
}
