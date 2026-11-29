"""Stage the experimental WebR bundle. Requires Python 3.12+, Node, npm, curl and Podman or Docker."""
from concurrent.futures import ThreadPoolExecutor
import gzip
from io import BytesIO
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
from urllib.request import urlopen
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
CRAN_WASM = "https://cran.r-universe.dev/bin/emscripten/contrib/4.6/"
BIOC = "https://bioc.r-universe.dev/bin/emscripten/contrib/4.6/"
REPO = "https://repo.r-wasm.org/bin/emscripten/contrib/4.6/"
NODE = "https://nodejs.org/dist/v24.19.0/"
TARGETS = {
    ("Windows", "amd64"): ("win-x64", "57f71ab3652e797d84acddc79c81cc9ff1c6ddb2a1974cdb83f00fee9bff4c73"),
    ("Windows", "arm64"): ("win-arm64", "8502f4a50b458d4cc38ed8f2001556c2cd239d464920f74017926ccb1e1c157f"),
    ("Linux", "x86_64"): ("linux-x64", "f625d97cd707df4ff96254916fbc5ff014f09c09effe5a1e0ca8f6d41a8789d4"),
    ("Darwin", "x86_64"): ("darwin-x64", "d1b5e999db158c62fe8f7267a4476b035d8bd93b1a605bac24a3f0dd166e3316"),
    ("Darwin", "arm64"): ("darwin-arm64", "8294b7aa9b03997481c06babf1e8b270c859358f27da57a11509afe537ac381d"),
}
WEBR_COMPILER = "ghcr.io/r-wasm/webr@sha256:d03094d9e74d67b21da178fd2d5a5503bd32cb6e9ec7b867c548df533780ed91"
CRAN = "https://cran.r-project.org/src/contrib/"
SOURCES = {
    "Exact_3.3.tar.gz": ("Exact_3.3.tar.gz", "fbd0d09ba1a28265f3c6c5043ebcded1f33c89fb46766374e79eae141cfa3342"),
    "rootSolve_1.8.2.4.tar.gz": ("rootSolve_1.8.2.4.tar.gz", "e16a317ea494192e0a5668a18f7eb99675f8edf3b3095861d213bc2590ad385d"),
    "cubature_1.4-1.tar.gz": ("Archive/cubature/cubature_1.4-1.tar.gz", "9032d2d9d75c81c1e06b078550d03ca9c6d593c15a27814ac2f145db072d5482"),
    "Rcpp_1.1.2.tar.gz": ("Rcpp_1.1.2.tar.gz", "2746cf2fb188e5f0a84dbf5c8f68915b54564ed33e5754572f174e7b32e7f4f3"),
}
ROOTS = "R2HTML ggplot2 ggrepel RColorBrewer plyr scales reshape GGally proto car cluster coin igraph MASS detectseparation dplyr emmeans Exact ggdendro gridExtra Hmisc mixOmics mmrm multcomp multcompView mvtnorm nlme PowerTOST ROCR stringr survival".split()
BASE = set("R base compiler datasets graphics grDevices grid methods parallel splines stats stats4 tcltk tools utils".split())


def download(url, checksum=None, algorithm="sha256"):
    if url.startswith((BIOC, CRAN_WASM)):
        data = subprocess.check_output(["curl", "--fail", "--silent", "--show-error", "--location",
                                        "--retry", "2", "--max-time", "90", url])
    else:
        with urlopen(url, timeout=30) as response:
            data = response.read()
    if checksum and hashlib.new(algorithm, data).hexdigest() != checksum:
        raise ValueError(f"Checksum mismatch for {url}")
    return data


def write_lock():
    records = {}
    for repo in (CRAN_WASM, BIOC, REPO):
        for stanza in gzip.decompress(download(repo + "PACKAGES.gz")).decode().strip().split("\n\n"):
            fields = dict(line.split(": ", 1) for line in re.sub(r"\n[ \t]+", " ", stanza).splitlines() if ": " in line)
            # The older WebR build of mmrm lacks the vcov argument used by SilveR.
            if fields["Package"] != "mmrm" or repo == CRAN_WASM:
                records[fields["Package"]] = (repo, fields)
    existing = json.loads(lock_path.read_text())
    pending = ROOTS.copy()
    locked = {}
    while pending:
        name = pending.pop()
        if name in BASE or name in locked or name in {"Exact", "cubature"}:
            continue
        repo, entry = records[name]
        archive = entry.get("File") or entry["Path"].split("?")[0]
        if repo == REPO:
            locked[name] = (archive, entry["MD5sum"])
        else:
            locked[name] = {"archive": archive, "sha256": entry["SHA256"], "repo": repo}
        for field in ("Depends", "Imports"):
            pending.extend(re.split(r"[\s(]", item.strip(), maxsplit=1)[0] for item in entry.get(field, "").split(",") if item.strip())
    def pin(item):
        name, entry = item
        if isinstance(entry, dict):
            return name, entry
        archive, checksum = entry
        if existing.get(name, {}).get("archive") == archive:
            return name, existing[name]
        data = download(REPO + archive, checksum, "md5")
        return name, {"archive": archive, "sha256": hashlib.sha256(data).hexdigest()}

    with ThreadPoolExecutor(max_workers=8) as pool:
        locked = dict(pool.map(pin, locked.items()))
    lock_path.write_text(json.dumps(locked, indent=2, sort_keys=True) + "\n")


def build_compatible_packages(directory, library):
    engine = shutil.which("podman") or shutil.which("docker")
    if not engine:
        raise RuntimeError("Podman or Docker is needed to build the WebR versions of Exact and cubature.")
    directory.mkdir()
    for name, (url, checksum) in SOURCES.items():
        path = directory / name
        path.write_bytes(download(CRAN + url, checksum))

    # Exact imports just one pure-R function from rootSolve. The available rootSolve Wasm binary cannot load.
    with tarfile.open(directory / "Exact_3.3.tar.gz") as archive:
        archive.extractall(directory, filter="data")
    exact = directory / "Exact"
    description = exact / "DESCRIPTION"
    description.write_text(description.read_text().replace("Imports: graphics, stats, utils, rootSolve",
                                                           "Imports: graphics, stats, utils"))
    namespace = exact / "NAMESPACE"
    namespace.write_text(namespace.read_text().replace('import("rootSolve")\n', ""))
    with tarfile.open(directory / "rootSolve_1.8.2.4.tar.gz") as archive:
        source = archive.extractfile("rootSolve/R/uniroot.all.R").read()
    (exact / "R" / "uniroot.all.R").write_bytes(
        b"# From Karline Soetaert's rootSolve 1.8.2.4, GPL (>= 2).\n" + source)
    with tarfile.open(directory / "Exact-webr.tar.gz", "w:gz") as archive:
        archive.add(exact, arcname="Exact")

    # PowerTOST uses hcubature. Version 1.4-1 provides it without the incompatible Cuba library.
    subprocess.run([engine, "run", "--rm", "--platform", "linux/amd64", "--network", "none",
                    "--security-opt", "label=disable", "-v", f"{directory}:/output", "-w", "/output",
                    WEBR_COMPILER, "Rscript", "-e",
                    'install.packages("Rcpp_1.1.2.tar.gz", repos=NULL, type="source"); '
                    'rwasm:::wasm_build("Exact", "Exact-webr.tar.gz", ".", TRUE); '
                    'rwasm:::wasm_build("cubature", "cubature_1.4-1.tar.gz", ".", TRUE)'], check=True)
    for name in ("Exact_3.3.tgz", "cubature_1.4-1.tgz"):
        with tarfile.open(directory / name) as archive:
            archive.extractall(library, filter="data")


def stage_library(library, scratch):
    library.mkdir()
    shutil.copytree(HERE.parent.parent / "SilveR" / "R" / "library" / "hassediagrams", library / "hassediagrams")
    def stage_package(entry):
        name, package = entry
        path = scratch / (name + ".tgz")
        path.write_bytes(download(package.get("repo", REPO) + package["archive"], package["sha256"]))
        with tarfile.open(path) as archive:
            archive.extractall(library, filter="data")

    locked = json.loads(lock_path.read_text())
    with ThreadPoolExecutor(max_workers=8) as pool:
        list(pool.map(stage_package, locked.items()))
    build_compatible_packages(scratch / "sources", library)


lock_path = HERE / "r-packages.lock.json"
if sys.argv[1:] == ["--refresh-lock"]:
    write_lock()
    sys.exit()

if len(sys.argv) == 3 and sys.argv[1] == "--library-only":
    library = Path(sys.argv[2]).resolve()
    library.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=library.parent) as temp:
        stage_library(library, Path(temp))
    sys.exit()

target, checksum = TARGETS[(platform.system(), platform.machine().lower())]
default_output = HERE.parent.parent / "SilveR" / "bin" / "webr-poc" / target
output = Path(os.environ.get("SILVER_WEBR_STAGE_OUTPUT", default_output)).resolve()
if output.exists() and not all((output / name).is_file() for name in ("node.exe" if target.startswith("win-") else "node", "analysis-worker.mjs")):
    raise ValueError(f"Refusing to replace a directory that does not contain a staged WebR bundle: {output}")
output.parent.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(dir=output.parent) as temp:
    staging = Path(temp) / "bundle"
    staging.mkdir()
    node_name = f"node-v24.19.0-{target}"
    windows = target.startswith("win-")
    node = staging / ("node.exe" if windows else "node")
    if windows:
        with ZipFile(BytesIO(download(NODE + node_name + ".zip", checksum))) as archive:
            node.write_bytes(archive.read(f"{node_name}/node.exe"))
    else:
        archive_path = Path(temp) / "node.tar.gz"
        archive_path.write_bytes(download(NODE + node_name + ".tar.gz", checksum))
        with tarfile.open(archive_path) as archive:
            archive.extract(f"{node_name}/bin/node", temp, filter="data")
        shutil.move(Path(temp) / node_name / "bin" / "node", node)
    for name in ("package.json", "package-lock.json", "analysis-worker.mjs"):
        shutil.copy2(HERE / name, staging)
    npm = ["cmd.exe", "/d", "/c", "npm.cmd"] if windows else ["npm"]
    subprocess.run([*npm, "ci", "--omit=dev", "--ignore-scripts", "--no-audit", "--no-fund"], cwd=staging, check=True)
    if windows:
        # WebR 0.6.1 imports R.js using a drive path, which Node's ESM loader rejects.
        for name in ("webr.mjs", "webr-worker.js"):
            script = staging / "node_modules" / "webr" / "dist" / name
            patched, count = re.subn(r'await import\(\(await import\("path"\)\)\.default\.resolve\((\w+)\)\)',
                r'await import((await import("node:url")).pathToFileURL((await import("path")).default.resolve(\1)))',
                script.read_text(encoding="utf-8"))
            if count != 1:
                raise ValueError(f"Unexpected WebR Node loader in {script}")
            script.write_text(patched, encoding="utf-8")
    library = staging / "library"
    shared_library = os.environ.get("SILVER_WEBR_LIBRARY")
    if shared_library:
        library.mkdir()
        with tarfile.open(shared_library) as archive:
            archive.extractall(library, filter="data")
    else:
        stage_library(library, Path(temp))
    subprocess.run([node, staging / "analysis-worker.mjs", "--check", *ROOTS, "hassediagrams"], check=True)
    if output.exists():
        shutil.rmtree(output)
    staging.rename(output)
print(output)
