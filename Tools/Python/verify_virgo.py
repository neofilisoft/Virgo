from __future__ import annotations

import argparse
import pathlib
import subprocess
import sys
import xml.etree.ElementTree as ET


def main() -> int:
    if sys.version_info < (3, 13):
        print(f"Python 3.13+ required, found {sys.version.split()[0]}", file=sys.stderr)
        return 2

    root = pathlib.Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description="Verify Virgo source layout and optionally build it.")
    parser.add_argument("--build", action="store_true", help="run dotnet build after static checks")
    args = parser.parse_args()

    required = [
        root / "Virgo.csproj",
        root / "Engine/Source/Virgo.Engine.csproj",
        root / "Engine/Source/Framework/Virgo.Framework.csproj",
        root / "Runtime/RuntimeHost.cs",
        root / "Project/Platforms/PlatformTargets.cs",
        root / "Assets/Config",
        root / "Assets/Fonts",
        root / "Assets/Textures",
        root / "Templates",
        root / "Engine/Shaders",
        root / "Engine/Source/External",
    ]
    missing = [str(path.relative_to(root)) for path in required if not path.exists()]
    if missing:
        print("Missing required Virgo paths:", *missing, sep="\n- ", file=sys.stderr)
        return 1

    project = ET.parse(root / "Virgo.csproj").getroot()
    project_references = [node.attrib.get("Include", "").replace("\\", "/") for node in project.iter("ProjectReference")]
    if "Engine/Source/Virgo.Engine.csproj" not in project_references:
        print("Virgo.csproj must reference the reusable engine project.", file=sys.stderr)
        return 1

    engine = ET.parse(root / "Engine/Source/Virgo.Engine.csproj").getroot()
    engine_references = [node.attrib.get("Include", "").replace("\\", "/") for node in engine.iter("ProjectReference")]
    if "Framework/Virgo.Framework.csproj" not in engine_references:
        print("Virgo.Engine.csproj must reference the framework boundary project.", file=sys.stderr)
        return 1

    framework = ET.parse(root / "Engine/Source/Framework/Virgo.Framework.csproj").getroot()
    packages = [node.attrib.get("Include") for node in framework.iter("PackageReference")]
    if packages != ["MonoGame.Framework.DesktopGL"]:
        print(f"Unexpected framework package references: {packages}", file=sys.stderr)
        return 1

    if args.build:
        result = subprocess.run(["dotnet", "build", str(root / "Virgo.csproj")], cwd=root, check=False)
        if result.returncode:
            return result.returncode

    print("Virgo source layout verified.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
