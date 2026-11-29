package dev.deskpanel.app.net

import android.util.Log
import dev.deskpanel.app.model.Hello
import dev.deskpanel.app.model.Message
import dev.deskpanel.app.model.PROTOCOL_VERSION
import dev.deskpanel.app.model.Snap
import dev.deskpanel.app.model.protocolJson
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.util.concurrent.TimeUnit

private const val TAG = "DeskPanel.Ws"

/** What the UI needs to know about the connection, and nothing more. */
sealed interface ConnState {
    /** No token yet: the agent hands it over when it launches the app. */
    data object Waiting : ConnState

    data object Connecting : ConnState

    data class Live(val hello: Hello) : ConnState

    /**
     * The token was refused. Fatal: retrying cannot help, so the app stops and says so rather
     * than hammering the agent. The agent's "Reset token" relaunches the app with a new one.
     */
    data object AuthFailed : ConnState

    /** The agent is not reachable. Normal when the cable is out; retried with backoff. */
    data class Disconnected(val reason: String) : ConnState

    /** The agent speaks a major version this app does not implement. */
    data class VersionMismatch(val theirs: Int) : ConnState
}

/**
 * Keeps a WebSocket to the agent open, and reconnects when it drops.
 *
 * The address is always loopback: `adb reverse` points the phone's localhost:8765 at the PC,
 * so the app never learns or needs the PC's real address. That is also why there is no
 * INTERNET permission in the manifest.
 */
class WsClient(private val scope: CoroutineScope) {

    private val _state = MutableStateFlow<ConnState>(ConnState.Waiting)
    val state: StateFlow<ConnState> = _state.asStateFlow()

    private val _snapshots = MutableStateFlow<Snap?>(null)
    val snapshots: StateFlow<Snap?> = _snapshots.asStateFlow()

    private val http = OkHttpClient.Builder()
        // The agent sends a snapshot every second, so silence for much longer than that means
        // the connection is dead even though the socket still looks open — which is what
        // happens when the cable is pulled.
        .pingInterval(5, TimeUnit.SECONDS)
        .readTimeout(15, TimeUnit.SECONDS)
        .connectTimeout(5, TimeUnit.SECONDS)
        .build()

    private var socket: WebSocket? = null
    private var loop: Job? = null
    private var token: String? = null

    /** Backoff from 0.5 s, doubling to a 3 s cap, as the plan specifies. */
    private var backoffMs = START_BACKOFF_MS

    fun connect(token: String) {
        if (this.token == token && loop?.isActive == true) {
            return
        }

        this.token = token
        loop?.cancel()
        backoffMs = START_BACKOFF_MS
        loop = scope.launch { runLoop(token) }
    }

    fun stop() {
        loop?.cancel()
        loop = null
        socket?.close(NORMAL_CLOSURE, null)
        socket = null
    }

    private suspend fun runLoop(token: String) {
        while (true) {
            _state.value = ConnState.Connecting
            val outcome = openAndWait(token)

            if (outcome is Outcome.Rejected) {
                // 401 means the token is wrong; nothing about waiting makes it right.
                _state.value = ConnState.AuthFailed
                return
            }

            if (outcome is Outcome.VersionMismatch) {
                _state.value = ConnState.VersionMismatch(outcome.theirs)
                return
            }

            _state.value = ConnState.Disconnected((outcome as Outcome.Dropped).reason)
            delay(backoffMs)
            backoffMs = (backoffMs * 2).coerceAtMost(MAX_BACKOFF_MS)
        }
    }

    private sealed interface Outcome {
        data class Dropped(val reason: String) : Outcome
        data object Rejected : Outcome
        data class VersionMismatch(val theirs: Int) : Outcome
    }

    /** Opens a connection and suspends until it ends, returning why. */
    private suspend fun openAndWait(token: String): Outcome {
        val request = Request.Builder()
            .url("ws://127.0.0.1:$AGENT_PORT/ws")
            .header("Authorization", "Bearer $token")
            .build()

        val ended = kotlinx.coroutines.CompletableDeferred<Outcome>()
        var gotHello = false

        val listener = object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) {
                when (val message = parse(text)) {
                    is Hello -> {
                        if (message.v != PROTOCOL_VERSION) {
                            Log.w(TAG, "agent speaks protocol v${message.v}; this app speaks v$PROTOCOL_VERSION")
                            ended.complete(Outcome.VersionMismatch(message.v))
                            webSocket.close(NORMAL_CLOSURE, null)
                            return
                        }

                        // A successful hello is the only proof the token was accepted, so the
                        // backoff resets here rather than on socket open.
                        backoffMs = START_BACKOFF_MS
                        gotHello = true
                        _state.value = ConnState.Live(message)
                    }

                    is Snap -> _snapshots.value = message
                    null -> Log.w(TAG, "ignoring a message that did not parse")
                }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                val code = response?.code
                if (code == HTTP_UNAUTHORIZED) {
                    ended.complete(Outcome.Rejected)
                } else {
                    ended.complete(Outcome.Dropped(code?.let { "HTTP $it" } ?: (t.message ?: "connection failed")))
                }
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                ended.complete(Outcome.Dropped("closed ($code)"))
            }
        }

        socket = http.newWebSocket(request, listener)

        // An open socket that never says hello is a stall, not a connection: the panel would
        // sit on "Connecting" indefinitely. Give up and reconnect instead of waiting forever.
        val watchdog = scope.launch {
            delay(HELLO_TIMEOUT_MS)
            if (!gotHello) {
                ended.complete(Outcome.Dropped("no hello within ${HELLO_TIMEOUT_MS / 1000}s"))
            }
        }

        try {
            return ended.await()
        } finally {
            watchdog.cancel()
            socket?.cancel()
            socket = null
        }
    }

    private fun parse(text: String): Message? =
        try {
            protocolJson.decodeFromString<Message>(text)
        } catch (e: Exception) {
            Log.w(TAG, "could not parse message: ${e.message}")
            null
        }

    private companion object {
        const val AGENT_PORT = 8765
        const val START_BACKOFF_MS = 500L
        const val MAX_BACKOFF_MS = 3_000L
        const val HELLO_TIMEOUT_MS = 10_000L
        const val NORMAL_CLOSURE = 1000
        const val HTTP_UNAUTHORIZED = 401
    }
}
