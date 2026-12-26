"""Pack an exact Banyi MSI into a gzip stream with its uncompressed model bytes omitted.
Usage: python -I -B make_patch.py installer.msi model.gguf package.gz
Only the original MSI + signed-off model version may be processed.
"""
import sys
import mmap
import gzip
import struct
import hashlib

MODEL_SHA = 'c3819200ab9a79cb29b9a05ce8920e2eb01ae7ce520094fc5b57356494f3c641'
SETUP_SHA = '4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1'


def check(ok, message):
    if not ok:
        raise ValueError(message)


def extract_payload(msi, model):
    """Return sorted (MSI byte offset, model byte offset, size) records."""
    def uint(offset):
        return struct.unpack_from('<I', msi, offset)[0]

    size = 1 << struct.unpack_from('<H', msi, 30)[0]
    check(msi[:8] == bytes.fromhex('d0cf11e0a1b11ae1') and size == 4096, 'Not the expected MSI.')
    total = len(msi) // size - 1

    def block(sector):
        check(0 <= sector < total, 'Sector out of bounds.')
        return (sector+1)*size

    difat = list(struct.unpack_from('<109I', msi, 76))
    ptr = uint(68)
    for _ in range(uint(72)):
        entries = struct.unpack_from('<1024I', msi, block(ptr))
        difat.extend(entries[:-1])
        ptr = entries[-1]
    fat = []
    for n in difat[:uint(44)]:
        fat.extend(struct.unpack_from('<1024I', msi, block(n)))

    pos = msi.find(model[:128])
    check(pos > 0, 'The uncompressed model was not found.')
    start = pos // size * size
    check(msi[start:start+4] == b'MSCF', 'The first block is not in the expected cabinet.')
    check(msi[start+42:start+44] == b'\0\0', 'The cabinet must be uncompressed.')
    raw_size = uint(start+8)
    cursor = uint(start+36)
    sector = start//size - 1
    sectors = []
    while len(sectors) * size < raw_size:
        sectors.append(block(sector))
        sector = fat[sector]
    check(len(set(sectors)) == len(sectors), 'Cyclic chain.')

    def positions(offset, length):
        while length:
            index, inner = divmod(offset, size)
            amount = min(length, size-inner)
            yield sectors[index] + inner, amount
            offset += amount
            length -= amount

    chunks = []
    offset = 0
    count = struct.unpack_from('<H', msi, start+40)[0]
    for _ in range(count):
        header = b''.join(msi[n:n+k] for n,k in positions(cursor,8))
        length, raw = struct.unpack_from('<HH',header,4)
        check(length == raw and 0 < raw <= 32768, 'Invalid cabinet frame.')
        cursor += 8
        for n,k in positions(cursor,length):
            check(msi[n:n+k] == model[offset:offset+k], 'MSI and provided model differ.')
            if chunks and chunks[-1][0] + chunks[-1][2] == n:
                chunks[-1][2] += k
            else:
                chunks.append([n, offset, k])
            offset += k
        cursor += length

    check(offset == len(model) and cursor == raw_size, 'Unexpected model size.')
    return sorted(chunks)


def run(installer, model_name, output):
    with open(installer, 'rb') as a, open(model_name, 'rb') as b:
        with mmap.mmap(a.fileno(),0,access=mmap.ACCESS_READ) as msi, mmap.mmap(b.fileno(),0,access=mmap.ACCESS_READ) as model:
            check(hashlib.sha256(msi).hexdigest() == SETUP_SHA, 'Unexpected MSI checksum.')
            check(hashlib.sha256(model).hexdigest() == MODEL_SHA, 'Unexpected model checksum.')
            chunks = extract_payload(msi, model)
            print('Model bytes:',len(model),'MSI bytes:',len(msi),'records:',len(chunks),flush=True)
            chunks.append([len(msi),0,0])
            with open(output,'wb') as stream:
                with gzip.GzipFile(fileobj=stream,mode='wb',filename='',mtime=0,compresslevel=2) as z:
                    z.write(b'BANYI01\x00')
                    pos = 0
                    for n, off, size in chunks:
                        check(n >= pos, 'Overlapping entries.')
                        z.write(struct.pack('<iii',n-pos,off,size))
                        while pos < n:
                            amt = min(n-pos,1048576)
                            z.write(msi[pos:pos+amt])
                            pos += amt
                        pos += size
                print('Packed:',stream.tell(),'bytes',flush=True)


if __name__=='__main__':
    run(*sys.argv[1:])
