"""Pack normalized ngspice data for the desktop, keeping full precision.
This viewer consumes samples, never synthesizes a waveform from a moment.
"""
from foundation import *
import argparse,gzip,io,struct
import numpy as np

EVIDENCE=ASIC.parent/'Native/Evidence'
def pack(key):
    here=Design(key).out/'rc-check'
    record=load(here/'audit.json')
    if record['result']!='PASS' or record['native']!=digest(EVIDENCE/(key+'.rc.json')):raise ValueError(key)
    data=bytearray()
    items=[]
    for row in record['experiments']:
        ref=row['reference']
        f=here/(row['tag']+'.dat.gz')
        if digest(f)!=row['files'][f.name]:raise ValueError(f)
        values=np.loadtxt(f)
        if values.shape!=(row['samples'],3) or not np.isfinite(values).all():raise ValueError(f)
        items.append(dict(tag=row['tag'],purpose=ref['temporal'],net=ref['netId'],rc=ref['rc'],pvt=ref['pvt'],rise=ref['rise'],
            drive=ref['drive'],sink=ref['sink'],count=len(values),moment=ref['momentFs'],
            integral=row['firstMomentFs'],mid=row['halfHeightFs'],ramp=row['rampFs'],source=digest(f)))
        values[:,0]*=1e15
        data.extend(values.astype('<f8',copy=False).tobytes())
    report=dict(key=key,rc=record['index'],audit=digest(here/'audit.json'),script=digest(__file__),samples=items)
    blob=json.dumps(report,sort_keys=True,separators=(',',':')).encode()
    target=EVIDENCE/(key+'.rc-wave.gz')
    target.write_bytes(gzip.compress(b'CLRCW001'+struct.pack('<i',len(blob))+blob+data,compresslevel=5,mtime=0))
    report['index']=digest(target)
    save(here/'wave.json',report)
    print(key,len(items),'RC runs',len(data)//24,'points',flush=True)
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('designs',nargs='*')
    for k in parser.parse_args().designs or IDS:pack(k)
