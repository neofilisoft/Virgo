plugins {
    id("com.android.application")
}

android {
    namespace = "com.virgo.android.app"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.virgo.game.virgoapp"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "1.1.0"
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_25
        targetCompatibility = JavaVersion.VERSION_25
    }
}

dependencies {
    implementation(project(":core"))
}
