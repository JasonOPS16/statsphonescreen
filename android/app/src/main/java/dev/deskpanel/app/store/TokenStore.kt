package dev.deskpanel.app.store

import android.content.Context
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.first

private val Context.tokenDataStore by preferencesDataStore(name = "deskpanel")

/**
 * Remembers the token the agent handed over.
 *
 * The agent passes it as an intent extra when it launches the app, so the user never types it.
 * It is kept so that opening the app from the launcher, with no extra, still connects — and so
 * a replug does not depend on the agent winning a race to relaunch.
 */
class TokenStore(private val context: Context) {

    suspend fun save(token: String) {
        context.tokenDataStore.edit { it[KEY] = token }
    }

    suspend fun load(): String? =
        context.tokenDataStore.data.first()[KEY]

    private companion object {
        val KEY = stringPreferencesKey("token")
    }
}
