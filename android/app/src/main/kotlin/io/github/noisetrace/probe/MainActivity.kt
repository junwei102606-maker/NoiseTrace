package io.github.noisetrace.probe

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.LocalActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import io.github.noisetrace.probe.core.CheckStep
import io.github.noisetrace.probe.core.PcCheck
import io.github.noisetrace.probe.ui.CheckScreen
import io.github.noisetrace.probe.ui.InfoScreen
import io.github.noisetrace.probe.ui.MeasureScreen
import io.github.noisetrace.probe.ui.MeasurementBar
import io.github.noisetrace.probe.ui.Permission
import io.github.noisetrace.probe.ui.PositionScreen
import io.github.noisetrace.probe.ui.PrimaryButton
import io.github.noisetrace.probe.ui.ProbeTheme
import io.github.noisetrace.probe.ui.RecordingsScreen
import io.github.noisetrace.probe.ui.ScanScreen
import io.github.noisetrace.probe.ui.SecondaryButton
import io.github.noisetrace.probe.ui.colors
import io.github.noisetrace.probe.ui.formatDuration
import io.github.noisetrace.probe.ui.rememberPermission

class MainActivity : ComponentActivity() {
    private val engine get() = (application as ProbeApp).engine

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        setContent { ProbeTheme { App(engine) } }
    }

    override fun onStart() {
        super.onStart()
        engine.onVisible()
    }

    override fun onStop() {
        super.onStop()
        if (!isChangingConfigurations) engine.onHidden()
    }
}

private enum class Page(val title: Int, val icon: Int?) {
    Measure(R.string.tab_measure, R.drawable.ic_activity),
    Position(R.string.tab_position, R.drawable.ic_map),
    Recordings(R.string.tab_recordings, R.drawable.ic_recordings),
    Scan(R.string.scan_title, null),
    Info(R.string.info, null),
    Check(R.string.check_title, null),
}

@Composable
private fun App(engine: Engine) {
    var page by rememberSaveable { mutableStateOf(Page.Measure) }
    val activity = LocalActivity.current!!
    LaunchedEffect(Unit) { if (Permission.LocalNetwork.isGranted(activity)) engine.connectOnce() }
    BackHandler(page != Page.Measure) { page = Page.Measure }

    val view = LocalView.current
    // The live picture ends when the screen goes off, so the screen stays on. Recording and sending do not need it.
    // During a validation it stays on as well, because the next step appears on it; except when switching it off is the step.
    val step = (engine.check as? PcCheck.Running)?.step
    val watching = engine.mic is MicState.On && !engine.needsService || step != null && step != CheckStep.ScreenOff && step != CheckStep.Background
    LaunchedEffect(step != null) { if (step != null) page = Page.Check }
    DisposableEffect(watching) {
        view.keepScreenOn = watching
        onDispose { view.keepScreenOn = false }
    }

    Column(Modifier.fillMaxSize().background(colors.window).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal))) {
        TopBar(page, onBack = { page = Page.Measure }, onInfo = { page = Page.Info })
        val tabs = page.icon != null
        Box(Modifier.weight(1f).fillMaxWidth().imePadding(), contentAlignment = Alignment.TopCenter) {
            key(page) {
                Column(
                    Modifier.widthIn(max = 640.dp).fillMaxWidth().verticalScroll(rememberScrollState()).then(if (tabs) Modifier else Modifier.navigationBarsPadding())
                        .padding(horizontal = 12.dp).padding(bottom = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    when (page) {
                        Page.Measure -> MeasureScreen(engine, onScan = { page = Page.Scan }, onPosition = { page = Page.Position }, onCheck = { page = Page.Check })
                        Page.Position -> PositionScreen(engine)
                        Page.Recordings -> RecordingsScreen(engine)
                        Page.Scan -> ScanScreen { page = Page.Measure; engine.connect(it) }
                        Page.Info -> InfoScreen(engine)
                        Page.Check -> CheckScreen(engine) { page = Page.Measure }
                    }
                }
            }
        }
        if (tabs) {
            if (page == Page.Position) MeasurementBar(engine)
            if (page != Page.Recordings || engine.recording != null) Controls(engine)
            Tabs(page) { page = it }
        }
    }
}

@Composable
private fun TopBar(page: Page, onBack: () -> Unit, onInfo: () -> Unit) = Row(
    Modifier.fillMaxWidth().heightIn(min = 56.dp).padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically,
) {
    if (page.icon == null) {
        IconButton(onBack) { Icon(painterResource(R.drawable.ic_back), stringResource(R.string.back), tint = colors.text) }
        Text(stringResource(page.title), Modifier.semantics { heading() }, style = MaterialTheme.typography.titleLarge, color = colors.text)
    } else {
        Icon(painterResource(R.drawable.ic_mark), null, Modifier.padding(start = 10.dp, end = 6.dp).size(26.dp), tint = colors.accent)
        val brand = buildAnnotatedString {
            append("Noise")
            withStyle(SpanStyle(color = colors.accent)) { append("Trace") }
        }
        Text(brand, Modifier.weight(1f).semantics { heading() }, style = MaterialTheme.typography.titleLarge, color = colors.text)
        IconButton(onInfo) { Icon(painterResource(R.drawable.ic_info), stringResource(R.string.info), tint = colors.textSecondary) }
    }
}

/** Microphone and recording, always in reach of the thumb. */
@Composable
private fun Controls(engine: Engine) {
    val microphone = rememberPermission(Permission.Microphone)
    val notifications = rememberPermission(Permission.Notifications, optional = true)
    HorizontalDivider(color = colors.border)
    Row(
        Modifier.fillMaxWidth().background(colors.surface).padding(horizontal = 12.dp, vertical = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        val button = Modifier.weight(1f).widthIn(max = 316.dp)
        when (engine.mic) {
            MicState.Off -> PrimaryButton(stringResource(R.string.mic_start), button) {
                microphone { if (engine.isLinked) notifications(engine::startMicrophone) else engine.startMicrophone() }
            }
            MicState.Starting -> PrimaryButton(stringResource(R.string.mic_starting), button, enabled = false) { }
            is MicState.On -> SecondaryButton(stringResource(R.string.mic_stop), button, onClick = engine::stopMicrophone)
        }
        if (engine.recording != null) {
            Column(button, horizontalAlignment = Alignment.CenterHorizontally) {
                PrimaryButton(stringResource(R.string.record_stop) + "  " + formatDuration(engine.recordedSeconds), Modifier.fillMaxWidth(), onClick = engine::stopRecording)
            }
        } else {
            SecondaryButton(stringResource(R.string.record), button) { microphone { notifications(engine::record) } }
        }
    }
}

@Composable
private fun Tabs(page: Page, onSelect: (Page) -> Unit) {
    HorizontalDivider(color = colors.border)
    Box(Modifier.background(colors.surface).navigationBarsPadding()) {
        NavigationBar(containerColor = colors.surface, windowInsets = WindowInsets(0)) {
            for (p in Page.entries.filter { it.icon != null }) {
                NavigationBarItem(
                    p == page, { onSelect(p) }, icon = { Icon(painterResource(p.icon!!), null) }, label = { Text(stringResource(p.title), style = MaterialTheme.typography.labelMedium) },
                    colors = NavigationBarItemDefaults.colors(
                        selectedIconColor = colors.accent, selectedTextColor = colors.accent, indicatorColor = colors.accentSubtle,
                        unselectedIconColor = colors.textSecondary, unselectedTextColor = colors.textSecondary,
                    ),
                )
            }
        }
    }
}
