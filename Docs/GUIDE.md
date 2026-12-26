# คู่มือการใช้งาน Virgo Engine

เอกสารนี้สรุปโครงสร้าง สถาปัตยกรรม และแนวทางการใช้งาน **Virgo Engine** สำหรับพัฒนาเกม 2D และ 3D โดยแยกตัวเอนจินออกจากซอร์สโค้ดเกมอย่างชัดเจน (Engine ไม่รู้จักเกม เกมเรียกใช้เอนจินผ่าน Runtime/Core API)

---

## 1. สถาปัตยกรรมและโครงสร้างโฟลเดอร์

Virgo แบ่งเลเยอร์หลักออกเป็น 4 ส่วน:

- **Framework Layer** (`Engine/Source/Framework/`): ตัวเชื่อมระดับล่างกับ MonoGame DesktopGL, RHI (`RenderHardwareInterface.cs`), OpenGL P/Invoke (`GLMeshPipeline.cs`, `GLPostProcessTarget.cs`, `glslShaderProgram.cs`)
- **Engine Core Layer** (`Engine/Source/Content/Core/` และ `Engine/Source/Content/AI/`): ระบบหลักของเอนจิน เช่น ECS, Graphics 2D/3D, Physics, Audio, Input, State, Jobs, Assets, Diagnostics, Versioning
- **Runtime Layer** (`Runtime/`): `RuntimeHost.cs`, `Scene.cs`, `SceneDocument.cs`, `SceneSaveSerializer.cs`, `Scripting.cs`, `GridLevelLoader.cs`, `ProceduralMazeGenerator.cs`, `PerformanceMonitor.cs`
- **Tools & Editor** (`Tools/`, `Editor/`):
  - `Tools/Launcher/` - ตัวเปิดเกมที่รันร่วมกับระบบเฝ้าระวังแครช
  - `Tools/CrashMonitor/` และ `Tools/CrashReporterUI/` - ระบบจับแครชแบบ Out-of-process (`CrashReporter.exe`)
  - `Tools/ResourcePacker/` - เครื่องมือแพ็ก asset ลง `Data/Resource/resources.pak` พร้อมตรวจสอบ SHA-256
  - `Tools/Version/` - ระบบ Version Control (Rust FFI เชื่อมกับ `VersionControlClient.cs`)
  - `Editor/` - Scene Editor (`VirgoEditor.cs`, `ImGuiEditorShell.cs`, `ViewportCamera.cs`)

---

## 2. การรัน Editor และชุดทดสอบเอนจิน

### รัน Scene Editor
```powershell
dotnet restore Virgo\Virgo.csproj
dotnet run --project Virgo\Virgo.csproj
```
คีย์ลัดพื้นฐานใน Editor:
- `N` - เพิ่มออบเจกต์ใหม่ในซีน
- ปุ่มลูกศร - เลื่อนตำแหน่งออบเจกต์ที่เลือก
- `PageUp` / `PageDown` - ปรับความลึก (depth)
- `Tab` - สลับโหมด 2D / 3D
- `Delete` - ลบออบเจกต์ที่เลือก
- `Ctrl+S` / `Ctrl+O` - บันทึกและโหลด `scene.json`

### รัน Rendering Test (GLSL 3D Pipeline)
```powershell
dotnet build Virgo\Tests\Rendering\glsl3DPipeline\glsl3DPipeline.csproj
dotnet run --project Virgo\Tests\Rendering\glsl3DPipeline\glsl3DPipeline.csproj --no-build -- --auto-close
```

### ตรวจสอบความถูกต้องของเอนจินทั้งหมด
```powershell
powershell -ExecutionPolicy Bypass -File Virgo\Tools\verify-virgo.ps1
python Virgo\Tools\Python\verify_virgo.py --build
```

---

## 3. การตั้งค่าโปรเจกต์เกม (แยกจากโฟลเดอร์ Virgo)

โปรเจกต์เกม (เช่น `Project\`) ควรอ้างอิง `Virgo.Engine.csproj` และ `Virgo.csproj` โดยไม่นำไฟล์เกมไปวางในซอร์สของ `Virgo`

### ไฟล์ `manifest.json`
ใช้กำหนดเมทาดาต้าของเกมและการแพ็กทรัพยากร เช่น:
- `name`, `codename`, `executableName`, `version`
- `buildProject`: ชื่อไฟล์ `.csproj` (เช่น `manifest.csproj`)
- `assetsDirectory`: โฟลเดอร์ asset ต้นทาง
- `font`: ฟอนต์หลัก (เช่น `NotoSansJP-VF.ttf`)
- `saveExtension`: นามสกุลไฟล์เซฟ (เช่น `.sav`)
- `enablePhysics3D`: เปิด/ปิดการพ่วงไลบรารีฟิสิกส์ 3D (`Jolt`) เพื่อลดขนาดสำหรับเกม 2D
- `encryptResources`: เปิด/ปิดการแพ็กทรัพยากรเข้า `resources.pak`

### โครงสร้างเอาต์พุตหลัง Build (`bin\Debug\net8.0\`)
- ตัว Launcher หลัก + `CrashReporter.exe` + `config.ini`
- `Data\Managed\` - ไบนารีเกมหลักและไลบรารีที่เกี่ยวข้อง
- `Data\Resource\` - ไฟล์ทรัพยากรที่แพ็กแล้ว (`resources.pak`)
- `Data\Save\` - โฟลเดอร์เก็บไฟล์เซฟ
- `Data\Logs\` - เก็บ Crash Dump (`.dmp`) และ Report Bundle (`.zip`)

---

## 4. คู่มือใช้งานระบบหลัก (API Overview)

> **Top-level Facade (`using VirgoEngine;`)**: สำหรับสคริปต์เกมที่ต้องการเรียกใช้ API ชั้นบนสุดแบบกระชับคล้าย `UnityEngine` สามารถใช้ `using VirgoEngine;` เพื่อเข้าถึง `Application`, `Time`, `Debug`, `Mathf`, `ECS`, `Graphics`, `Audio`, `Input`, `Physics`, `Resources`, `Saves` และ `Diagnostics` ได้โดยตรง (หรือใช้ namespace ย่อย `Virgo.Core.*` ตามหมวดหมู่)

### 4.1 ECS (`Virgo.Core.ECS`)
- **World & Entity**: ใช้ `World` สร้างและจัดการ `Entity` (ใช้ `Entity.None` แทนค่าว่าง, `World.CreateEntity()`, `World.Set<T>(entity, component)`, `World.TryGet<T>(entity, out var comp)`)
- **คำเตือนการใช้งาน struct**: `World.TryGet` คืนสำเนาของ struct ดังนั้นหลังแก้ไขค่าต้องเรียก `world.Set(entity, comp)` กลับทุกครั้ง
- **ForEach**: วนลูปคอมโพเนนต์แบบ data-oriented ด้วย `world.ForEach<T1, T2>(...)`

### 4.2 กราฟิก 2D, ฟอนต์ และ 3D (`Virgo.Core.Graphics`)
- **2D Rendering (`SpriteRenderer2D`)**:
  ```csharp
  _spriteRenderer.Begin(camera: _camera2D);
  _spriteRenderer.DrawSprite(texture, position);
  _spriteRenderer.DrawText(_uiFont, "Hello Virgo", new Vector2(20, 20), Color.White);
  _spriteRenderer.End();
  ```
- **ฟอนต์ TrueType (`TrueTypeFont`)**:
  โหลดไฟล์ `.ttf` / `.otf` ที่รันไทม์ด้วย `TrueTypeFont.LoadFromFile(GraphicsDevice, fontPath, pixelHeight: 22)` (ใช้ Premultiplied Alpha ร่วมกับ `BlendState.AlphaBlend`)
- **3D Rendering (`SceneRenderer3D`, `Camera3D`, `PostProcessPipeline`)**:
  รองรับ GLSL 450 core (`Engine/Shaders/GLSL/`), Shadow Map, Directional Lights (`DirectionalLightCollection`), Particle (`Particles.cs`) และ Post-Processing (`PostProcessPipeline.cs`)

### 4.3 อินพุตและการจัดการหน้าต่าง (`Virgo.Core.Input`)
- ใช้ `InputManager` และ `InputMapping` สำหรับผูกปุ่มและ Action
- ตรวจสอบสถานะโฟกัสหน้าต่างเกม (`IsActive` และขอบเขตเมาส์) ก่อนประมวลผลการโจมตีหรือคลิก เพื่อป้องกันปัญหาคลิกนอกหน้าต่างแล้วตัวละครทำงาน

### 4.4 ระบบเสียง (`Virgo.Core.Audio`)
- `AudioEngine`: เล่นเสียง SFX และ BGM พร้อมรองรับตำแหน่งเสียงแบบ 3D (Stereo / Surround)
- `OggAudioStream`: สตรีมไฟล์ `.ogg` ผ่าน `NVorbis`

### 4.5 ฟิสิกส์และ Raycast (`Virgo.Core.Physics`)
- **2D Collision**: `Collision.cs` สำหรับตรวจชน AABB/Circle ในเกม 2D
- **3D Physics**: `JoltPhysicsWorld.cs` เชื่อมกับ `ThirdParty\jolt` (เปิดใช้เมื่อ `enablePhysics3D: true`)
- **Raycaster**: `Raycaster.cs` รองรับ `ScreenPointToRay` สำหรับ Perspective และ Orthographic

### 4.6 State Machine, Config และ Save (`Virgo.Core.State`, `Virgo.Core.Config`)
- **StateMachine**: จัดการ Flow ของเกมและตัวละคร พร้อมล็อก Transition ที่ชัดเจน
- **EngineConfigIni**: อ่านและเขียน `config.ini` (ความละเอียดหน้าจอ, ระดับเสียง, ตั้งค่ากราฟิก)
- **SaveStorage (`SaveSystem.cs`)**: แปลงข้อมูลสถานะเป็น JSON พร้อมตรวจสอบ Checksum (เปิด `IncludeFields = true` สำหรับ `Vector2`/`Vector3`)

### 4.7 Assets, Hot Reload และ Jobs (`Virgo.Core.Assets`, `Virgo.Core.Jobs`)
- **ResourceManager / ResourceArchive**: โหลด asset จากไฟล์ปกติหรือจาก `resources.pak`
- **AssetHotReloader**: เฝ้าดูการเปลี่ยนแปลงไฟล์ (เช่น JSON, Texture) ระหว่างพัฒนา
- **JobSystem**: รันงานแบบขนานเบื้องหลัง

### 4.8 Crash Reporter (`Virgo.Core.Diagnostics`)
ติดตั้งที่จุดเริ่มต้นโปรแกรมเกมด้วย `CrashReporterClient.Install(new CrashConfig(...))` เพื่อส่งสัญญาณให้ `CrashMonitor` สร้าง Dump และเปิด `CrashReporterUI` เมื่อเกิด Unhandled Exception โดยแยกโปรเซสออกจากตัวเกม

---

## 5. การทดสอบเกมแบบรวดเร็ว (Code-First Preview)

เกมที่พัฒนาบน Virgo สามารถรองรับ flag สำหรับทดสอบฉากหรือตรวจสอบความพร้อมได้ทันทีโดยไม่ต้องเล่นผ่านเมนูหลัก:
- `--smoke-test` - รันชุดตรวจสอบระบบพื้นฐานแล้วจบการทำงานอัตโนมัติ
- `--preview` (หรือ `--editor`) - เข้าสู่โหมดทดสอบฉากทันที
- `--zone <ZoneName>` - ระบุโซนเริ่มต้นเมื่อใช้ร่วมกับ `--preview` (เช่น `--preview --zone DungeonCrypt`)
- `--trigger-managed-crash` - จำลองการแครชเพื่อทดสอบการทำงานของ `CrashMonitor` และ `CrashReporterUI`
