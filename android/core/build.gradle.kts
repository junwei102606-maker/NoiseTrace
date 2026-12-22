plugins {
    alias(libs.plugins.kotlin.jvm)
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
        allWarningsAsErrors = true
    }
}

dependencies {
    testImplementation(libs.junit)
}

tasks.test {
    // Control port of a running android/tools/ProbeBench (build/android.ps1 starts one); without it EndToEndTest is skipped.
    inputs.property("bench", providers.environmentVariable("NOISETRACE_PROBE_BENCH")).optional(true)
    testLogging { events("failed", "skipped") }
}
