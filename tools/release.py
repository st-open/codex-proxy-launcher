"""Build a small copy/literal patch and a deterministic update manifest."""
import gzip
import hashlib
import json
import pathlib
import re
import struct
import sys

Path = pathlib.Path

def sha(data):
    return hashlib.sha256(data).hexdigest()

def chunks(data):
    # Content-dependent boundaries keep later blocks reusable after insertions.
    start = 0
    for m in re.finditer(rb'\xab[\x80-\x8f]', data):
        end = m.end()
        if end-start >= 128:
            yield start, data[start:end]
            start = end
    if start < len(data):
        yield start, data[start:]

def patch(old, new):
    index = {sha(block): i for i, block in chunks(old)}
    ops = []
    for start, block in chunks(new):
        off = index.get(sha(block), -1)
        if ops and ((off == -1 and ops[-1][0] == -1) or
                    (off >= 0 and ops[-1][0] >= 0 and ops[-1][0]+ops[-1][1] == off)):
            ops[-1][1] += len(block)
        else:
            ops.append([off,len(block),start])
    out = bytearray(b'CX01')
    check = hashlib.sha256()
    for offset, size, start in ops:
        out += struct.pack('<ii',offset,size)
        if offset == -1:
            out += new[start:start+size]
            check.update(new[start:start+size])
        else:
            check.update(old[offset:offset+size])
    assert check.hexdigest() == sha(new)
    return gzip.compress(out,compresslevel=5,mtime=0)

def asset(path):
    return dict(name=path.name, size=path.stat().st_size, sha256=sha(path.read_bytes()))

if __name__=='__main__':
    if sys.argv[1]=='delta':
        old,new,dest=map(Path,sys.argv[2:])
        data=patch(old.read_bytes(),new.read_bytes())
        if len(data)>=new.stat().st_size:
            sys.exit('Delta would not save bandwidth')
        dest.write_bytes(data)
        print('Patch bytes:',len(data))
        sys.exit(0)
    if sys.argv[1]=='fixture':
        base=Path(sys.argv[2])
        base.mkdir(exist_ok=True)
        old=b'abcdef\xab\x83'*2048
        new=b'changed'+old+b'new'
        for name,data in [('input',old),('output',new),('diff',patch(old,new))]:
            (base/name).write_bytes(data)
        sys.exit(0)
    folder, version, previous = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
    assert re.fullmatch(r'\d+\.\d+(?:\.\d+)?',version)
    prefix = 'Codex-Proxy-Launcher-'+version
    full=folder/(prefix+'-win-x64-Full.exe')
    mac=folder/(prefix+'-arm64.zip')
    lite=folder/(prefix+'-win-x64-Lite.exe')
    info=dict(version=version, mac=asset(mac), full=asset(full), lite=asset(lite))
    if previous.is_file():
        old=previous.read_bytes()
        dest=folder/(prefix+'-win-x64-Full.delta.gz')
        delta=dest.read_bytes() if dest.exists() else patch(old,full.read_bytes())
        if len(delta)<full.stat().st_size:
            dest=folder/(prefix+'-win-x64-Full.delta.gz')
            dest.write_bytes(delta)
            info.update(delta=asset(dest),baseSha256=sha(old))
    (folder/'update.json').write_text(json.dumps(info,sort_keys=True,indent=2)+'\n')
