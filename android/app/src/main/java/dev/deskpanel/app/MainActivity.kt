package dev.deskpanel.app

import android.content.Intent
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.unit.dp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.viewmodel.compose.viewModel
import dev.deskpanel.app.model.MetricsViewModel
import dev.deskpanel.app.net.ConnState
import dev.deskpanel.app.ui.CpuScreen
import dev.deskpanel.app.ui.Dashboard
import dev.deskpanel.app.ui.GpuEnginesScreen
import dev.deskpanel.app.ui.GpuScreen
import dev.deskpanel.app.ui.PanelShift
import kotlinx.coroutines.delay

class MainActivity : ComponentActivity() {

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        goImmersive()

        setContent {
            val model: MetricsViewModel = viewModel()
            model.start(tokenFrom(intent))

            val state by model.state.collectAsState()
            val snapshot by model.snapshot.collectAsState()
            val cpuLoadDisplay by model.cpuLoadDisplay.collectAsState()
            val revision by model.revision.collectAsState()
            val stale by model.stale.collectAsState()
            val coreClocks by model.coreClockDisplay.collectAsState()
            val coreLoads by model.coreLoadDisplay.collectAsState()
            val gpu by model.gpuView.collectAsState()

            KeepScreenOn(enabled = state is ConnState.Live)
            Dim(dimmed = stale)

            // Survives rotation, so turning the phone while looking at the cores does not
            // throw you back to the dashboard. An Int rather than an enum because that is
            // what rememberSaveable can store without a custom Saver.
            var screen by rememberSaveable { mutableIntStateOf(SCREEN_DASHBOARD) }

            val live = state as? ConnState.Live
            val currentSnap = snapshot

            // A detail screen needs both a hello and a snapshot to draw anything, so losing
            // the connection falls back to the dashboard, which knows how to explain itself.
            val detail = if (live != null && currentSnap != null) screen else SCREEN_DASHBOARD

            when (detail) {
                SCREEN_CPU -> CpuScreen(
                    hello = live!!.hello,
                    snap = currentSnap!!,
                    coreLoads = coreLoads,
                    coreClocks = coreClocks,
                    onBack = { screen = SCREEN_DASHBOARD },
                )

                SCREEN_GPU -> GpuScreen(
                    hello = live!!.hello,
                    snap = currentSnap!!,
                    gpu = gpu,
                    onBack = { screen = SCREEN_DASHBOARD },
                    onSeeEngines = { screen = SCREEN_GPU_ENGINES },
                )

                // Back goes to the GPU screen, not the dashboard: this was reached from
                // there, and skipping a level on the way out loses your place.
                SCREEN_GPU_ENGINES -> GpuEnginesScreen(
                    snap = currentSnap!!,
                    histories = model.histories,
                    revision = revision,
                    onBack = { screen = SCREEN_GPU },
                )

                else -> Dashboard(
                    state = state,
                    snapshot = snapshot,
                    histories = model.histories,
                    revision = revision,
                    cpuLoadDisplay = cpuLoadDisplay,
                    shift = rememberBurnInShift(),
                    onCpuClick = { screen = SCREEN_CPU },
                    onGpuClick = { screen = SCREEN_GPU },
                )
            }
        }
    }

    /**
     * Hides the status and navigation bars and keeps them hidden. A panel that is never
     * touched should show only the panel; a swipe still reveals the bars temporarily.
     */
    private fun goImmersive() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            // Android restores the bars after a notification shade or a dialog; put them back.
            goImmersive()
        }
    }

    /**
     * The agent relaunches this activity with a fresh token after a replug. singleTask means
     * that arrives here rather than in a new instance, so the token has to be picked up.
     */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
    }

    /** Only while data is actually arriving: a dead connection should let the screen sleep. */
    @androidx.compose.runtime.Composable
    private fun KeepScreenOn(enabled: Boolean) {
        DisposableEffect(enabled) {
            if (enabled) {
                window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            } else {
                window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            }
            onDispose { window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
        }
    }

    /**
     * Turns the backlight down when no data has arrived for a while, rather than leaving a
     * bright panel of stale numbers burning on the desk all night.
     */
    @androidx.compose.runtime.Composable
    private fun Dim(dimmed: Boolean) {
        DisposableEffect(dimmed) {
            window.attributes = window.attributes.apply {
                screenBrightness = if (dimmed) DIM_BRIGHTNESS else BRIGHTNESS_FOLLOW_SYSTEM
            }
            onDispose { }
        }
    }

    /**
     * Nudges the whole panel by a pixel or two every few minutes.
     *
     * Static bright edges are what burn an OLED, and a desk panel shows the same layout for
     * hours. Saved across configuration changes so a rotation does not restart the cycle.
     */
    @androidx.compose.runtime.Composable
    private fun rememberBurnInShift(): PanelShift {
        var step by rememberSaveable { mutableIntStateOf(0) }

        LaunchedEffect(Unit) {
            while (true) {
                delay(BURN_IN_INTERVAL_MS)
                step = (step + 1) % BURN_IN_POSITIONS.size
            }
        }

        val (x, y) = remember(step) { BURN_IN_POSITIONS[step] }
        return PanelShift(x.dp, y.dp)
    }

    private fun tokenFrom(intent: Intent?): String? =
        intent?.getStringExtra(EXTRA_TOKEN)

    private companion object {
        /** Matches the `--es token` extra the agent passes over adb. */
        const val EXTRA_TOKEN = "token"

        const val SCREEN_DASHBOARD = 0
        const val SCREEN_CPU = 1
        const val SCREEN_GPU = 2
        const val SCREEN_GPU_ENGINES = 3

        const val DIM_BRIGHTNESS = 0.05f
        const val BRIGHTNESS_FOLLOW_SYSTEM = WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE

        const val BURN_IN_INTERVAL_MS = 3 * 60 * 1000L

        /** A small cycle, never more than two pixels from where it started. */
        val BURN_IN_POSITIONS = listOf(0 to 0, 1 to 1, 2 to 0, 1 to 2, 0 to 1, 2 to 2)
    }
}
