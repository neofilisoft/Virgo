# Virgo Android Platform Port (Java 25 + Gradle)

โมดูลสำหรับพอร์ตและตรวจสอบแพ็กเกจเกม Virgo Engine บน Android โดยพัฒนาด้วย **Java 25** และ **Gradle**

## โครงสร้าง
- `core/` (`com.virgo.android`):
  - `VirgoPakArchive.java` - อ่านและตรวจความถูกต้องระดับ SHA-256 ของไฟล์ `.pak` / `.vgpk` (ทั้ง base และ DLC)
  - `VirgoAndroidBridge.java` - โหลด native libraries (`SDL2`, `openal` และ `VirgoJolt` เมื่อเปิด 3D) และตรวจสอบ `Data/Resource/resources.pak` + `Data/DLC/*.pak`
  - `VirgoAndroidPortConfig.java` - ค่าตั้งแพ็กเกจ Android (`minSdk 26`, `targetSdk 35`, `Java 25`)
  - `VirgoAndroidVerifier.java` - CLI สำหรับทดสอบบน Java 25 หรือใช้ตรวจสอบ `.pak`
- `app/` (`com.virgo.android.app`):
  - `VirgoAndroidActivity.java` + `AndroidManifest.xml` + `build.gradle.kts`

## การคอมไพล์และทดสอบ `core` ด้วย Java 25
```powershell
javac --release 25 -d out core\src\main\java\com\virgo\android\*.java
java -cp out com.virgo.android.VirgoAndroidVerifier --self-test
```

## การสร้าง APK / AAB ด้วย Gradle (ต้องมี Android SDK `compileSdk 35`)
```powershell
gradle :app:assembleRelease
```
