package com.virgo.android;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * Java 25 Android bootstrap bridge: validates base and DLC .pak archives and tracks native library loading.
 */
public final class VirgoAndroidBridge {
    public static final String ENGINE_VERSION = "1.1.0";
    public static final int JAVA_TARGET_VERSION = 25;

    private final VirgoAndroidPortConfig config;
    private final List<String> mountedDlcIds = new ArrayList<>();

    public VirgoAndroidBridge(VirgoAndroidPortConfig config) {
        this.config = config;
    }

    public List<String> verifyAndMountPaks(Path dataDir, String passphrase) throws IOException {
        mountedDlcIds.clear();
        Path basePak = dataDir.resolve("Resource").resolve("resources.pak");
        if (Files.isRegularFile(basePak)) {
            VirgoPakArchive base = VirgoPakArchive.open(basePak, passphrase);
            base.verifyAll();
        }

        Path dlcDir = dataDir.resolve("DLC");
        if (Files.isDirectory(dlcDir)) {
            try (var stream = Files.list(dlcDir)) {
                List<Path> paks = stream
                    .filter(p -> {
                        String n = p.getFileName().toString().toLowerCase();
                        return n.endsWith(".pak") || n.endsWith(".vgpk");
                    })
                    .sorted()
                    .toList();
                for (Path pak : paks) {
                    VirgoPakArchive dlc = VirgoPakArchive.open(pak, passphrase);
                    dlc.verifyAll();
                    mountedDlcIds.add(pak.getFileName().toString());
                }
            }
        }
        return Collections.unmodifiableList(mountedDlcIds);
    }

    public List<String> loadNativeLibraries() {
        List<String> loaded = new ArrayList<>();
        for (String lib : config.requiredNativeLibraries()) {
            try {
                System.loadLibrary(lib);
                loaded.add(lib);
            } catch (UnsatisfiedLinkError ignored) {
                // Handled gracefully when running desktop verification without Android jniLibs
            }
        }
        return loaded;
    }

    public VirgoAndroidPortConfig config() {
        return config;
    }
}
