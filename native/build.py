import argparse
from enum import StrEnum
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import tarfile
from urllib.request import urlretrieve
from zipfile import ZipFile
from zlib import crc32


class Target(StrEnum):
    EDITOR = "editor"
    TEMPLATE = "template"
    ANDROID = "android"


native = Path(__file__).resolve().parent
engine = native / "godot"
windows = sys.platform == "win32"


def run(*command):
    subprocess.run(command, cwd=engine, check=True)


def install_opus():
    directory = native.parent / "build/native"
    archive = directory / "opus-1.6.1.tar.gz"
    directory.mkdir(parents=True, exist_ok=True)
    if not archive.is_file():
        download = archive.with_suffix(".part")
        urlretrieve(f"https://downloads.xiph.org/releases/opus/{archive.name}", download)
        download.replace(archive)

    with archive.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != "6ffcb593207be92584df15b32466ed64bbec99109f007c82205f0194572411a1":
            raise RuntimeError(f"Invalid libopus archive: {archive}")

    ready = directory / "opus-1.6.1/.installed"
    if not ready.exists():
        with tarfile.open(archive) as package:
            package.extractall(directory, filter="data")
        ready.touch()


def android_template_id(template):
    with template.open("rb") as archive:
        digest = hashlib.file_digest(archive, "md5").hexdigest()

    return f"res://{template.relative_to(native.parent).as_posix()} [{digest}]"


def build_android_template():
    # Godot 4.8's SCons wrapper discards the Gradle exit code.
    gradle_project = engine / "platform/android/java"
    os.environ["PATH"] = os.pathsep.join((str(Path(sys.executable).parent), os.environ["PATH"]))
    gradle = gradle_project / ("gradlew.bat" if windows else "gradlew")
    script = native.parent / "android/build.gradle"
    template = engine / "bin/android_source.zip"
    project = native.parent / "build/android/build"
    version = project.parent / ".build_version"
    installed = {}
    if project.is_dir() and version.is_file() and template.is_file() and version.read_text().strip() == android_template_id(template):
        with ZipFile(template) as archive:
            installed = {entry.filename: entry.CRC for entry in archive.infolist() if not entry.is_dir()}

    subprocess.run([gradle, "--init-script", script, "generateGodotMonoTemplates", "--quiet"], cwd=gradle_project, check=True)
    if not installed:
        return

    # Refresh the host, Kotlin sources and Gradle rules together. Leave removed files or local edits to Godot's reinstall flow.
    with ZipFile(template) as archive:
        if installed.keys() - set(archive.namelist()):
            return

        changed = [entry for entry in archive.infolist() if not entry.is_dir() and installed.get(entry.filename) != entry.CRC]
        for entry in changed:
            path = project / entry.filename
            if path.exists() and crc32(path.read_bytes()) != installed.get(entry.filename):
                return

        archive.extractall(project, changed)

    version.write_text(android_template_id(template) + "\n")


def build(target, jobs, clean):
    if not (engine / "SConstruct").is_file():
        if clean:
            return
        subprocess.run(["git", "submodule", "update", "--init", "--depth", "1", "--", "native/godot"], cwd=native.parent, check=True)

    if not clean:
        install_opus()

    platform = "windows" if windows else "linuxbsd"
    options = [f"-j{jobs}", "module_mono_enabled=yes"]
    if target == Target.ANDROID:
        if windows and not os.environ.get("ANDROID_SDK_ROOT"):
            os.environ.setdefault("ANDROID_HOME", str(Path(os.environ["LOCALAPPDATA"]) / "Android/Sdk"))
        if not clean and not (engine / "thirdparty/swappy-frame-pacing/arm64-v8a/libswappy_static.a").is_file():
            run(sys.executable, "misc/scripts/install_swappy_android.py")
        options.extend(["platform=android", "arch=arm64", "swappy=yes"])
    else:
        options.extend([f"platform={platform}", "arch=x86_64"])
        if target == Target.EDITOR:
            options.append("builtin_embree=no")

        if windows:
            options.extend(["d3d12=no", "angle=no"])
            # MSVC omits the SSE4.1 macro used by etcpak even with AVX2 enabled.
            ccflags = "/arch:AVX2 /D__SSE4_1__"
            if target == Target.EDITOR:
                import embree

                if not clean:
                    embree.install()
                sdk = embree.sdk.as_posix()
                if " " in sdk:
                    sdk = Path(os.path.relpath(embree.sdk, engine)).as_posix()
                ccflags += f" /I{sdk}/include"
                options.append(f"linkflags={sdk}/lib/embree4.lib")

            options.append(f"ccflags={ccflags}")
        else:
            # Jolt assumes these instruction sets are available with AVX2.
            options.append("ccflags=-mavx2 -mbmi -mlzcnt -mf16c")

    if target == Target.EDITOR:
        options.append("target=editor")
    else:
        options.extend(["target=template_release", "production=yes", "optimize=speed", "lto=none", "profile=" + (native / "release.py").as_posix()])

    options.append("custom_modules=" + (native / "aareborn").as_posix())
    if clean:
        run(sys.executable, "-m", "SCons", *options, "-c", "bin/obj/external/aareborn")
        return

    run(sys.executable, "-m", "SCons", *options)

    if target == Target.ANDROID:
        build_android_template()
        return

    if windows and target == Target.TEMPLATE:
        (native.parent / "build/windows").mkdir(parents=True, exist_ok=True)

    if target == Target.EDITOR:
        if windows:
            embree.deploy(engine / "bin")

        editor = engine / "bin" / ("godot.windows.editor.x86_64.mono.console.exe" if windows else "godot.linuxbsd.editor.x86_64.mono")
        run(editor, "--headless", "--generate-mono-glue", "modules/mono/glue")
        run(sys.executable, "modules/mono/build_scripts/build_assemblies.py", "--godot-output-dir=bin", f"--godot-platform={platform}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("target", type=Target, choices=Target)
    parser.add_argument("-j", type=int, default=8)
    parser.add_argument("--clean", action="store_true")
    args = parser.parse_args()
    build(args.target, args.j, args.clean)
