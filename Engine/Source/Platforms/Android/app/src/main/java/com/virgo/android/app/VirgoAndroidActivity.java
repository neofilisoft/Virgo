package com.virgo.android.app;

import android.app.Activity;
import android.os.Bundle;
import android.util.Log;
import com.virgo.android.VirgoAndroidBridge;
import com.virgo.android.VirgoAndroidPortConfig;
import java.io.IOException;
import java.nio.file.Path;
import java.util.List;

/**
 * Android launcher Activity (Java 25) that verifies Data/Resource & DLC .pak bundles before starting Virgo native runtime.
 */
public class VirgoAndroidActivity extends Activity {
    private static final String TAG = "VirgoAndroid";
    private VirgoAndroidBridge bridge;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        VirgoAndroidPortConfig config = VirgoAndroidPortConfig.defaults(
            getApplicationInfo().loadLabel(getPackageManager()).toString(),
            getPackageName()
        );
        bridge = new VirgoAndroidBridge(config);

        List<String> loadedLibs = bridge.loadNativeLibraries();
        Log.i(TAG, "Loaded native libraries: " + loadedLibs);

        Path externalDataDir = getExternalFilesDir(null) != null
            ? getExternalFilesDir(null).toPath().resolve("Data")
            : getFilesDir().toPath().resolve("Data");

        try {
            List<String> dlcs = bridge.verifyAndMountPaks(externalDataDir, null);
            Log.i(TAG, "Verified Virgo DLC paks: " + dlcs);
        } catch (IOException ex) {
            Log.e(TAG, "Failed to verify VGPK archives", ex);
        }
    }
}
