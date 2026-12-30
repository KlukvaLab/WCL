@file:OptIn(
    kotlin.experimental.ExperimentalNativeApi::class,
    kotlinx.cinterop.ExperimentalForeignApi::class
)

import kotlinx.cinterop.CPointer
import kotlinx.cinterop.pointed
import kotlinx.cinterop.sizeOf
import kotlin.native.CName
import wclabi.WclApplicationCallbacks
import wclabi.WclHostApi

@CName("wcl_app_start")
fun wclAppStart(
    hostApi: CPointer<WclHostApi>?,
    callbacks: CPointer<WclApplicationCallbacks>?
): Int {
    if (hostApi == null || callbacks == null) return 1 // WCL_E_INVALID_ARGUMENT

    val host = hostApi.pointed
    if (host.struct_size < sizeOf<WclHostApi>().toUInt()) return 1
    if (host.abi_major != 0u) return 2 // WCL_E_UNSUPPORTED

    val app = callbacks.pointed
    val callbackCapacity = app.struct_size
    val callbackSize = sizeOf<WclApplicationCallbacks>().toUInt()
    if (callbackCapacity < callbackSize) return 1
    app.struct_size = callbackSize
    app.reserved0 = 0u
    app.application_context = null
    app.on_event = null
    app.on_window_closed = null
    app.on_shutdown = null
    return 0 // WCL_OK
}
