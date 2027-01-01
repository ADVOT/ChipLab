"""Fetch the pinned self-contained Nix closure from the public LibreLane OCI release.
Uses the registry protocol and published checksums. No Docker daemon or accounts.
"""
import concurrent.futures
import hashlib
import json
import os
from pathlib import Path
import sys
import time
import urllib.request

REGISTRY = 'https://ghcr.io/v2/librelane/librelane/'
TAG = '3.1.1'
MANIFEST = '465303b9149517c2c99818477705d723667bc7b794d8e9c2ac239e7aca16d342'
CHUNK = 16 * 1024 * 1024

def request(url, headers=None):
    req = urllib.request.Request(url, headers=headers or {})
    return urllib.request.urlopen(req, timeout=65)

def access():
    with request('https://ghcr.io/token?service=ghcr.io&scope=repository:librelane/librelane:pull') as r:
        return {'Authorization':'Bearer ' + json.load(r)['token']}

def check(p, sha):
    if not p.exists():
        return False
    with p.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest() == sha

def fetch(name, url, size, sha, headers=None, jobs=6):
    p=Path(name)
    if check(p, sha):
        print('Verified', p, sha, flush=True)
        return
    fd=os.open(p, os.O_RDWR|os.O_CREAT, 0o644)
    os.ftruncate(fd, size)
    book=p.with_suffix(p.suffix+'.ranges')
    done={}
    if book.exists():
        for line in book.read_text().splitlines():
            a, h=line.split()
            done[int(a)]=h
    start=time.monotonic()
    def part(a):
        n=min(CHUNK, size-a)
        if a in done and hashlib.sha256(os.pread(fd,n,a)).hexdigest()==done[a]:
            return a, n, True
        for i in range(8):
            try:
                hs=headers() if callable(headers) else (headers or {})
                hs['Range']=f'bytes={a}-{a+n-1}'
                with request(url,hs) as r:
                    if r.status!=206 and not (r.status==200 and n==size):
                        raise ValueError(r.status)
                    if r.status==206 and r.headers.get('Content-Range') != f'bytes {a}-{a+n-1}/{size}':
                        raise ValueError('unexpected Content-Range '+str(r.headers.get('Content-Range')))
                    data=r.read(n+1)
                    if len(data)!=n:
                        raise ValueError('short read')
                if os.pwrite(fd,data,a)!=n:
                    raise IOError('short write')
                with book.open('a') as b:
                    b.write(f'{a} {hashlib.sha256(data).hexdigest()}\n')
                return a, n, False
            except Exception as exc:
                print(p,a,type(exc).__name__,str(exc)[:120],flush=True)
                if i==7: raise
                time.sleep(min(16,2**i))
    try:
        with concurrent.futures.ThreadPoolExecutor(max_workers=jobs) as pool:
            total=0
            fresh=0
            for fut in concurrent.futures.as_completed([pool.submit(part,a) for a in range(0,size,CHUNK)]):
                _, n, cached=fut.result()
                total+=n
                fresh+=0 if cached else n
                print(f'{name}: {total/1e6:.1f}/{size/1e6:.1f} MB, {fresh/1e6/(time.monotonic()-start):.2f} MB/s',flush=True)
    finally:
        os.close(fd)
    if not check(p,sha):
        raise ValueError('SHA256 mismatch '+str(p))
    print('Verified',p,sha,flush=True)

def main():
    head=access()
    head['Accept']='application/vnd.docker.distribution.manifest.v2+json'
    with request(REGISTRY+'manifests/sha256:'+MANIFEST,head) as r:
        body=r.read()
    if hashlib.sha256(body).hexdigest()!=MANIFEST:
        raise ValueError('unexpected release manifest')
    Path('ll-linux.json').write_bytes(body)
    m=json.loads(body)
    for name, layer in [('ll-config.json',m['config']),('ll-top.tar.gz',m['layers'][1]),('ll-nix.tar.gz',m['layers'][0])]:
        fetch(name, REGISTRY+'blobs/'+layer['digest'],layer['size'],layer['digest'].split(':')[1],access)

if __name__=='__main__':
    main()
