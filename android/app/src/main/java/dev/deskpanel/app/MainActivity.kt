package dev.deskpanel.app

import android.content.Intent
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.lifecycle.viewmodel.compose.viewModel
import dev.deskpanel.app.model.MetricsViewModel
import dev.deskpanel.app.ui.Dashboard

class MainActivity : ComponentActivity() {

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        // A desk panel is meant to stay readable. Full kiosk behaviour — immersive mode and
        // the burn-in shift — is milestone 5; keeping the screen on while connected is the
        // part that makes the app usable at all.
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        setContent {
            val model: MetricsViewModel = viewModel()
            model.start(tokenFrom(intent))

            val state by model.state.collectAsState()
            val snapshot by model.snapshot.collectAsState()
            val cpuLoadDisplay by model.cpuLoadDisplay.collectAsState()

            Dashboard(
                state = state,
                snapshot = snapshot,
                cpuLoadDisplay = cpuLoadDisplay,
            )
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

    private fun tokenFrom(intent: Intent?): String? =
        intent?.getStringExtra(EXTRA_TOKEN)

    private companion object {
        /** Matches the `--es token` extra the agent passes over adb. */
        const val EXTRA_TOKEN = "token"
    }
}
