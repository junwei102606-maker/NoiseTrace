pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode = RepositoriesMode.FAIL_ON_PROJECT_REPOS
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "noisetrace-probe-android"
include(":core")
// The protocol and signal code can be built and tested without an Android SDK: gradlew :core:test -PcoreOnly
if (!providers.gradleProperty("coreOnly").isPresent) include(":app")
