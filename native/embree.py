from filecmp import cmp
import hashlib
from pathlib import Path
import shutil
from urllib.request import urlretrieve
from zipfile import ZipFile


sdk = Path(__file__).resolve().parents[1] / "build/native/embree-4.4.0"
archive_sha256 = "d951e5e6bd295c54cdd66be9cdb44a4e8c42fb38a99f94f79305e48765fc3454"
libraries = ("embree4.dll", "tbb12.dll", "tbbmalloc.dll")
notices = ("LICENSE.txt", "third-party-programs.txt", "third-party-programs-TBB.txt")


def install():
    archive = sdk / "embree.zip"
    sdk.mkdir(parents=True, exist_ok=True)
    (sdk.parents[1] / ".gdignore").touch(exist_ok=True)
    if not archive.is_file():
        urlretrieve("https://github.com/RenderKit/embree/releases/download/v4.4.0/embree-4.4.0.x64.windows.zip", archive)
    with archive.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    if digest != archive_sha256:
        archive.unlink()
        raise RuntimeError("Embree 4.4.0 archive failed SHA-256 verification")

    files = {"lib/embree4.lib"}
    files.update("bin/" + lib for lib in libraries)
    files.update("doc/" + notice for notice in notices)
    with ZipFile(archive) as package:
        files.update(name for name in package.namelist() if name.startswith("include/embree4/"))
        for name in files:
            path = sdk / name
            if not path.is_file() or path.stat().st_size != package.getinfo(name).file_size:
                package.extract(name, sdk)


def deploy(directory):
    for lib in libraries:
        source = sdk / "bin" / lib
        if not (directory / lib).is_file() or not cmp(source, directory / lib):
            shutil.copy2(source, directory)
    for notice in notices:
        shutil.copy2(sdk / "doc" / notice, directory / ("Embree-" + notice))
