"""Recover the exact offline package from the two fixed public/private inputs.
Only data is read from the Windows bootstrapper. No Windows executable runs.
"""
import argparse
import gzip
import hashlib
import io
from pathlib import Path
import struct

MSI = 'Banyi-1.1.0-win-x64.msi'
EXE = 'Banyi-1.1.0-win-x64-online.exe'
MODEL = 'HY-MT1.5-1.8B-Q6_K.gguf'
EXPECTED = {
    EXE: (74339328, '7af3a3f262960346638b06bbeff67d326f730b0ceb157f3a800cffe5cdf22cd6'),
    MODEL: (1474785216, 'c3819200ab9a79cb29b9a05ce8920e2eb01ae7ce520094fc5b57356494f3c641'),
    MSI: (1550688256, '4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1'),
    'SHA256-OFFLINE.txt': (851,'c331091b0cbd6d7398a425f2c4237173a380aade886ee1a411098eedb408991f')
}

def check(condition, message):
    if not condition:
        raise ValueError(message)

def verify(path):
    length, digest = EXPECTED[path.name]
    check(path.stat().st_size == length, 'Size mismatch: ' + path.name)
    with path.open('rb') as inp:
        actual = hashlib.file_digest(inp, 'sha256').hexdigest()
    check(actual == digest, 'SHA-256 mismatch: ' + path.name)
    print('Verified', path.name, length, digest, flush=True)

def recover(launcher, model, output):
    verify(launcher)
    verify(model)
    raw = launcher.read_bytes()
    # Offset and compressed length are tied to this exact hash-pinned launcher.
    length = struct.unpack_from('<I', raw, 6464)[0]
    check(length == 74278603, 'Resource size')
    resource = raw[6468:6468+length]
    check(hashlib.sha256(resource).hexdigest() == '9dff80ad18df3758307e0a83ffd1c286b489eea34c47fb28a47f9d3e6fa8d52a', 'Resource integrity')
    payload = io.BytesIO(gzip.decompress(resource))
    check(payload.read(8) == b'BANYI01\0', 'Resource header')
    model_bytes = 0
    with model.open('rb') as source, output.open('xb') as target:
        while True:
            literal, offset, count = struct.unpack('<iii', payload.read(12))
            check(min(literal, offset, count) >= 0 and offset+count <= EXPECTED[MODEL][0], 'Model bounds')
            check(target.tell()+literal+count <= EXPECTED[MSI][0], 'Output bounds')
            block = payload.read(literal)
            check(len(block) == literal, 'Short literal block')
            target.write(block)
            if not count:
                break
            source.seek(offset)
            block = source.read(count)
            check(len(block) == count, 'Short model block')
            target.write(block)
            model_bytes += count
        check(model_bytes == EXPECTED[MODEL][0] and not payload.read(1), 'Unexpected payload')
    verify(output)

def split(msi, manifest):
    verify(manifest)
    parts = manifest.read_text(encoding='ascii').splitlines()
    check(len(parts) == 9, 'Part count')
    with msi.open('rb') as inp:
        for number in range(1,9):
            segment = inp.read(192 * 1024 * 1024)
            name = f'{MSI}.{number:03}'
            digest = hashlib.sha256(segment).hexdigest()
            check(parts[number-1] == f'{digest}  {name}', 'Mismatch: ' + name)
            with (msi.parent/name).open('xb') as part:
                part.write(segment)
            print('Verified', name, len(segment), digest, flush=True)
        check(not inp.read(1), 'Unconsumed MSI data')

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--launcher', type=Path, default=Path(EXE))
    parser.add_argument('--model', type=Path, default=Path(MODEL))
    parser.add_argument('--out', type=Path, default=Path.cwd())
    parser.add_argument('--manifest', type=Path)
    args = parser.parse_args()
    path = args.out / MSI
    recover(args.launcher,args.model,path)
    if args.manifest:
        split(path,args.manifest)
