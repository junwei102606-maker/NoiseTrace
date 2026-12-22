package io.github.noisetrace.probe.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** The colour tokens of docs/DESIGN.md. */
@Immutable
class Palette(
    val window: Color, val surface: Color, val raised: Color, val sunken: Color, val control: Color, val border: Color, val borderStrong: Color,
    val gridLine: Color, val text: Color, val textSecondary: Color, val textMuted: Color, val accent: Color, val accentSubtle: Color, val onAccent: Color,
    val violet: Color, val violetSubtle: Color, val attention: Color, val attentionSubtle: Color, val critical: Color, val criticalSubtle: Color,
)

private val dark = Palette(
    window = Color(0xFF0E1114), surface = Color(0xFF14181C), raised = Color(0xFF1A1F24), sunken = Color(0xFF0B0D10), control = Color(0xFF222930),
    border = Color(0xFF262E35), borderStrong = Color(0xFF38424B), gridLine = Color(0xFF1E252B), text = Color(0xFFE7EBEE), textSecondary = Color(0xFFA5AFB8),
    textMuted = Color(0xFF8A949D), // one step lighter than on the desktop: small text on a phone needs 4.5 : 1
    accent = Color(0xFF3FD9C1), accentSubtle = Color(0xFF143B37), onAccent = Color(0xFF06201C),
    violet = Color(0xFF9D8CFF), violetSubtle = Color(0xFF272447), attention = Color(0xFFF2A65A), attentionSubtle = Color(0xFF3A2A19),
    critical = Color(0xFFF0616D), criticalSubtle = Color(0xFF3D1C21),
)

private val light = Palette(
    window = Color(0xFFF4F5F7), surface = Color(0xFFFFFFFF), raised = Color(0xFFF7F8FA), sunken = Color(0xFFECEEF1), control = Color(0xFFE7EAED),
    border = Color(0xFFDCE0E4), borderStrong = Color(0xFFBEC6CD), gridLine = Color(0xFFDDE1E5), text = Color(0xFF161A1E), textSecondary = Color(0xFF4A545E),
    textMuted = Color(0xFF616C76), // one step darker, as above
    accent = Color(0xFF087567), // AccentPressed of the desktop: white text on it, and it as text on white, reach 4.5 : 1
    accentSubtle = Color(0xFFD8F3EE), onAccent = Color(0xFFFFFFFF),
    violet = Color(0xFF6A55E0), violetSubtle = Color(0xFFE7E3FB), attention = Color(0xFF9A560A), attentionSubtle = Color(0xFFFAEBD9),
    critical = Color(0xFFCC3344), criticalSubtle = Color(0xFFFADDE0),
)

private val LocalPalette = staticCompositionLocalOf { dark }

val colors: Palette
    @Composable get() = LocalPalette.current

private fun Palette.scheme(isDark: Boolean): ColorScheme = (if (isDark) darkColorScheme() else lightColorScheme()).copy(
    primary = accent, onPrimary = onAccent, primaryContainer = accentSubtle, onPrimaryContainer = text, secondaryContainer = accentSubtle, onSecondaryContainer = accent,
    background = window, onBackground = text, surface = surface, onSurface = text, surfaceVariant = raised, onSurfaceVariant = textSecondary,
    surfaceContainer = surface, surfaceContainerLow = surface, surfaceContainerHigh = raised, surfaceContainerHighest = control,
    outline = borderStrong, outlineVariant = border, error = critical, onError = Color.White, surfaceTint = Color.Transparent,
)

/** Digits of equal width, so that running numbers do not dance. */
val TextStyle.tabular get() = copy(fontFeatureSettings = "tnum")

private val type = Typography(
    displaySmall = TextStyle(fontSize = 34.sp, lineHeight = 40.sp, fontWeight = FontWeight.SemiBold),
    titleLarge = TextStyle(fontSize = 20.sp, lineHeight = 27.sp, fontWeight = FontWeight.SemiBold),
    titleMedium = TextStyle(fontSize = 16.sp, lineHeight = 22.sp, fontWeight = FontWeight.SemiBold),
    bodyLarge = TextStyle(fontSize = 16.sp, lineHeight = 22.sp),
    bodyMedium = TextStyle(fontSize = 14.sp, lineHeight = 20.sp),
    bodySmall = TextStyle(fontSize = 12.sp, lineHeight = 17.sp),
    labelLarge = TextStyle(fontSize = 15.sp, lineHeight = 20.sp, fontWeight = FontWeight.Medium),
    labelMedium = TextStyle(fontSize = 12.sp, lineHeight = 16.sp, fontWeight = FontWeight.Medium),
    labelSmall = TextStyle(fontSize = 11.sp, lineHeight = 14.sp),
)

private val shapes = Shapes(
    extraSmall = RoundedCornerShape(4.dp), small = RoundedCornerShape(6.dp), medium = RoundedCornerShape(8.dp),
    large = RoundedCornerShape(10.dp), extraLarge = RoundedCornerShape(12.dp),
)

@Composable
fun ProbeTheme(isDark: Boolean = isSystemInDarkTheme(), content: @Composable () -> Unit) {
    val palette = if (isDark) dark else light
    CompositionLocalProvider(LocalPalette provides palette) {
        MaterialTheme(palette.scheme(isDark), shapes = shapes, typography = type, content = content)
    }
}
