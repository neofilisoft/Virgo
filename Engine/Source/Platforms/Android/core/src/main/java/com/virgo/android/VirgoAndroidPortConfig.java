package com.virgo.android;

import java.util.List;

/**
 * Android packaging configuration matching Virgo game manifest.json fields.
 */
public record VirgoAndroidPortConfig(
    String applicationId,
    String appName,
    String versionName,
    int versionCode,
    int minSdk,
    int targetSdk,
    int javaVersion,
    boolean enablePhysics3D,
    List<String> dlcPakNames
) {
    public static VirgoAndroidPortConfig defaults(String appName, String codename) {
        String sanitized = codename.toLowerCase().replaceAll("[^a-z0-9]", "");
        return new VirgoAndroidPortConfig(
            "com.virgo.game." + (sanitized.isEmpty() ? "app" : sanitized),
            appName,
            "1.1.0",
            1,
            26,
            35,
            25,
            false,
            List.of()
        );
    }

    public List<String> requiredNativeLibraries() {
        return enablePhysics3D
            ? List.of("SDL2", "openal", "VirgoJolt")
            : List.of("SDL2", "openal");
    }
}
