package com.virgo.android;

import java.nio.file.Path;
import java.util.List;

/**
 * Desktop-runnable Java 25 CLI harness for verifying VGPK (.pak / DLC) archives for Android exports.
 */
public final class VirgoAndroidVerifier {
    public static void main(String[] args) throws Exception {
        if (args.length == 0 || "--self-test".equalsIgnoreCase(args[0])) {
            VirgoAndroidPortConfig cfg = VirgoAndroidPortConfig.defaults("Virgo Mobile Test", "VirgoTest");
            if (cfg.javaVersion() != 25 || Runtime.version().feature() < 25) {
                throw new IllegalStateException("Expected Java 25 runtime, got " + Runtime.version());
            }
            System.out.println("Virgo Android Java " + Runtime.version().feature() + " bridge self-test passed (Engine " + VirgoAndroidBridge.ENGINE_VERSION + ").");
            return;
        }

        Path target = Path.of(args[0]);
        String passphrase = args.length >= 2 ? args[1] : null;
        if (target.toFile().isDirectory()) {
            VirgoAndroidBridge bridge = new VirgoAndroidBridge(VirgoAndroidPortConfig.defaults("VirgoApp", "VirgoApp"));
            List<String> dlcs = bridge.verifyAndMountPaks(target, passphrase);
            System.out.println("Verified Data directory & " + dlcs.size() + " DLC pak(s): " + dlcs);
        } else {
            VirgoPakArchive pak = VirgoPakArchive.open(target, passphrase);
            int verified = pak.verifyAll();
            System.out.println("Verified " + verified + " entries in VGPK archive: " + target.getFileName());
        }
    }
}
