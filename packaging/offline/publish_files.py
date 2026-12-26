"""One manual release job. Refuses different visibility, content or tag identity."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import time

from restore_msi import check, EXPECTED, EXE, MSI, verify

REPO = 'p20030920p/telegram-banyi'
RELEASE = 498068338
TAG = 'v1.1.0'
MANIFEST = 'SHA256-OFFLINE.txt'


def metadata(endpoint=''):
    for attempt in range(3):
        try:
            result = subprocess.run(['gh','api','repos/'+REPO+endpoint], check=True,
                                    capture_output=True, timeout=18)
            return json.loads(result.stdout)
        except (subprocess.SubprocessError, ValueError):
            if attempt == 2:
                raise
            time.sleep(2)


def release():
    data = metadata('/releases/' + str(RELEASE))
    check(data['id'] == RELEASE and data['tag_name'] == TAG and not data['draft'],
          'Unexpected release')
    return {asset['name']: asset for asset in data['assets']}


def confirm_private():
    repo = metadata()
    check(repo['id'] == 1512129844 and repo['private'] and repo['visibility'] == 'private'
          and repo['full_name'] == REPO, 'Unexpected repository identity or visibility')


def get_inputs():
    confirm_private()
    assets = release()
    for filename in (EXE, MANIFEST):
        size, digest = EXPECTED[filename]
        asset = assets[filename]
        check(asset['state'] == 'uploaded' and asset.get('digest') == 'sha256:'+digest
              and asset['size'] == size, 'Wrong input file: '+filename)
        for attempt in range(3):
            try:
                subprocess.run(['gh','release','download',TAG,'-R',REPO,'-p',filename,'--clobber'],
                               timeout=55, check=True)
                verify(Path(filename))
                break
            except (subprocess.SubprocessError, ValueError):
                if attempt == 2:
                    raise
                time.sleep(2)


def deliver(filename, expected, timeout, tries):
    path = Path(filename)
    size = path.stat().st_size
    with path.open('rb') as source:
        check(hashlib.file_digest(source, 'sha256').hexdigest() == expected, 'Wrong local file: '+filename)
    for attempt in range(tries+1):
        asset = release().get(filename)
        if asset:
            check(asset['size'] == size and asset.get('digest') == 'sha256:'+expected
                  and asset['state'] == 'uploaded', 'Remote file mismatch: '+filename)
            print('Remote SHA-256 verified', filename, size, expected, flush=True)
            return True
        if attempt == tries:
            return False
        print('Uploading', filename, flush=True)
        try:
            subprocess.run(['gh','release','upload',TAG,'-R',REPO,filename],
                           timeout=timeout, check=True)
        except subprocess.SubprocessError:
            time.sleep(2)
    return False


def publish():
    confirm_private()
    verify(Path(MANIFEST))
    verify(Path(MSI))
    lines = Path(MANIFEST).read_text(encoding='ascii').splitlines()
    check(len(lines) == 9, 'Unexpected number of checksums')
    complete = False
    try:
        complete = deliver(MSI, EXPECTED[MSI][1], 200, 1)
    except Exception as exc:
        print('Single file not confirmed:', type(exc).__name__, flush=True)

    def send_part(index):
        name = f'{MSI}.{index:03}'
        digest, listed = lines[index-1].split()
        check(listed == name, 'Unexpected segment name')
        try:
            return deliver(name, digest, 90, 2)
        except Exception as exc:
            print('Part not confirmed:', name, type(exc).__name__, flush=True)
            return False

    confirm_private()
    with ThreadPoolExecutor(max_workers=3) as pool:
        parts = list(pool.map(send_part, range(1,9)))
    print('Full MSI verified:', complete, 'Verified volumes:', sum(parts))
    check(complete or all(parts), 'No complete installation set could be verified')


if __name__ == '__main__':
    if sys.argv[1:] == ['inputs']:
        get_inputs()
    elif sys.argv[1:] == ['publish']:
        publish()
    else:
        raise SystemExit('Choose inputs or publish')
