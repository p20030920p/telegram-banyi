"""Assemble the APK payload with the standard library, streaming large weights."""
import argparse
import hashlib
import struct
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parent
MODELS = {
    "Qwen3-1.7B-Q4_K_M.gguf": (1107409472, "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897"),
    "Qwen3-0.6B-Q4_K_M.gguf": (396705472, "ac2d97712095a558e31573f62f466a3f9d93990898b0ec79d7c974c1780d524a"),
}


def payload(work, model):
    for dex in sorted((work / "dex").glob("classes*.dex")):
        yield dex.name, dex
    for folder, prefix in ((ROOT / "assets", "assets/"), (ROOT / "native/licenses", "assets/licenses/native/")):
        if not folder.is_dir():
            raise SystemExit(f"Missing directory: {folder}")
        for path in sorted(folder.rglob("*")):
            if path.is_file():
                yield prefix + path.relative_to(folder).as_posix(), path
    yield "assets/reader.js", ROOT.parent / "源码/app/Web/reader.js"
    for abi in ("arm64-v8a", "x86_64"):
        yield f"lib/{abi}/libbanyi.so", ROOT / "jniLibs" / abi / "libbanyi.so"
    for path in model:
        yield "assets/" + path.name, path


def pack(work, model):
    with ZipFile(work / "base.apk") as base, ZipFile(work / "unsigned.apk", "x", allowZip64=False) as out:
        for entry in base.infolist():
            name = entry.filename
            compression = ZIP_STORED if name == "resources.arsc" else entry.compress_type
            out.writestr(ZipInfo(name), base.read(entry), compress_type=compression)
        for name, path in payload(work, model):
            if name in out.NameToInfo or (name.endswith(".gguf") and path not in model):
                raise SystemExit(f"Duplicate or unexpected APK entry: {name}")
            info = ZipInfo(name)
            info.compress_type = ZIP_STORED if name.endswith((".so", ".gguf", ".dex")) else ZIP_DEFLATED
            info.file_size = path.stat().st_size
            sha = hashlib.sha256()
            with path.open("rb") as source, out.open(info, "w") as dest:
                while data := source.read(1024 * 1024):
                    dest.write(data)
                    sha.update(data)
            if path in model and (info.file_size, sha.hexdigest()) != MODELS[path.name]:
                raise SystemExit("Incorrect model size or SHA-256")


def verify(work, model):
    # apksigner verifies the APK signature. Check the exact payload and mmap layout too.
    with (work / "signed.apk").open("rb") as raw, ZipFile(raw) as apk:
        names = apk.namelist()
        if len(set(names)) != len(names) or not {"classes.dex", "resources.arsc", "AndroidManifest.xml"} <= set(names):
            raise SystemExit("Malformed APK content")
        for name, path in payload(work, model):
            item = apk.getinfo(name)
            if name.endswith((".so", ".gguf")):
                raw.seek(item.header_offset + 26)
                n, extra = struct.unpack("<HH", raw.read(4))
                if item.compress_type != ZIP_STORED or (item.header_offset + 30 + n + extra) % 16384:
                    raise SystemExit(f"Missing stored or aligned entry: {name}")
            with apk.open(item) as packed:
                actual = hashlib.file_digest(packed, "sha256").hexdigest()
            if path in model:
                expected = MODELS[path.name][1]
            else:
                with path.open("rb") as source:
                    expected = hashlib.file_digest(source, "sha256").hexdigest()
            if actual != expected:
                raise SystemExit(f"Unexpected APK contents: {name}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser()
    cli.add_argument("work", type=Path)
    cli.add_argument("--model", type=Path, action="append", default=[])
    cli.add_argument("--verify", action="store_true")
    args = cli.parse_args()
    if any(p.name not in MODELS or p.stat().st_size != MODELS[p.name][0] for p in args.model):
        raise SystemExit("Expected the original Qwen3 1.7B or 0.6B Q4_K_M GGUF filename and size")
    (verify if args.verify else pack)(args.work, args.model)
