"""Build the Windows portable archive with an explicit allowlist."""
import hashlib
import json
import sys
import zipfile
from pathlib import Path

root = Path(__file__).resolve().parents[1]
spec = json.loads((root / "packaging/runtime.lock.json").read_text(encoding="utf-8-sig"))
dest = root / "dist" / "Banyi-1.2.0-win-x64.zip"
dest.parent.mkdir(exist_ok=True)
payload = ["伴译.exe", "docs/使用说明.txt", "docs/Qwen设置.png"]
payload.extend("runtime/"+n for n in ("dotnet-LICENSE.txt", "dotnet-THIRD-PARTY.txt", "WebView2-LICENSE.txt", "WebView2-NOTICE.txt", "WindowsDesktop-LICENSE.txt"))
payload.extend("runtime/engine/"+n for n in ("Banyi.Worker.exe","LICENSE-llama.cpp","LICENSE-LLVM-OpenMP"))
payload.extend("runtime/models/"+n for n in ("License.txt","Notice.txt","Model.md"))
payload.extend("android/assets/licenses/"+n for n in ("Apache-2.0.txt", "Qwen.txt"))
for entry in spec["llama"]["files"]:
    name = "runtime/engine/"+entry["name"]
    assert hashlib.sha256((root/name).read_bytes()).hexdigest()==entry["sha256"]
    payload.append(name)
with zipfile.ZipFile(dest, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
    for name in payload:
        target = name.replace("android/assets/licenses/","runtime/models/").removeprefix("docs/")
        if name == "docs/使用说明.txt":
            content = (root/name).read_text(encoding="utf-8-sig").splitlines()
            content[4] = "1. 先把 ZIP 全部解压到独立文件夹，再双击「伴译.exe」。首次使用点「引擎与费用」，选 Qwen3 4B，点「下载模型」，下载后点「导入 GGUF」。也可以选 HY 并导入已有的 HY 模型。须保留同目录下的 runtime 文件夹。"
            archive.writestr(target,("\r\n".join(content)+"\r\n").encode("utf-8-sig"))
        else:
            archive.write(root/name,target)
with zipfile.ZipFile(dest) as z:
    assert z.testzip() is None
print(dest, dest.stat().st_size, hashlib.sha256(dest.read_bytes()).hexdigest())
