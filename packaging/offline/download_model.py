"""Download only the original version-pinned Tencent model, without credentials."""
import concurrent.futures
import hashlib
from pathlib import Path
import subprocess
import tempfile
import time

from restore_msi import EXPECTED, MODEL, verify

URL = 'https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF/resolve/265b2e615a7dc9b06c435dc878829ad99a512ba2/' + MODEL
SIZE, DIGEST = EXPECTED[MODEL]
STEP = 64*1024*1024


def fetch(path, first=0, last=SIZE-1, limit=100):
    # A unique URL on retries prevents reuse of an expired Hugging Face CDN redirect.
    url = URL + '?download=true&banyi=' + str(time.time_ns())
    cmd = ['curl', '-q', '--fail', '--silent', '--show-error', '--location',
           '--proto', '=https', '--proto-redir', '=https', '--max-redirs', '7',
           '--connect-timeout', '12', '--max-time', str(limit), '--user-agent', 'BanyiSetup/1.1.0',
           '--output', str(path)]
    if first != 0 or last != SIZE-1:
        cmd += ['--range', f'{first}-{last}', '--max-filesize', str(last-first+1)]
    result = subprocess.run(cmd+[url], check=False)
    return result.returncode == 0 and path.stat().st_size == last-first+1


def download():
    target = Path(MODEL)
    if target.exists():
        verify(target)
        return
    with tempfile.TemporaryDirectory(dir='.') as directory:
        work = Path(directory)
        model = work / MODEL
        if fetch(model):
            with model.open('rb') as raw:
                if hashlib.file_digest(raw, 'sha256').hexdigest() == DIGEST:
                    model.rename(target)
                    print('Official model download verified')
                    return
        print('Retrying in verified-size HTTPS ranges', flush=True)

        def one(start):
            part = work/str(start)
            for retry in range(3):
                if fetch(part, start, min(SIZE, start+STEP)-1, limit=35):
                    return part
                time.sleep(1+retry)
            raise RuntimeError('Could not fetch model range at ' + str(start))

        with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool, model.open('wb') as output:
            for part in pool.map(one, range(0, SIZE, STEP)):
                output.write(part.read_bytes())
        verify(model)
        model.rename(target)


if __name__ == '__main__':
    download()
