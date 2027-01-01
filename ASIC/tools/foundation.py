"""Small shared utilities for offline, reproducible ChipLab hardware runs."""
from pathlib import Path
import hashlib
import json
import os
import subprocess
import shutil
import time

ASIC=Path(__file__).resolve().parents[1]
SRC=ASIC/'src'
BASE=Path(os.environ.get('CL_WORK','/work/chiplab'))
PDK_ROOT=Path(os.environ.get('PDK_ROOT','/opt/chiplab/pdk'))
PDK=PDK_ROOT/'sky130A'
HD=PDK/'libs.ref/sky130_fd_sc_hd'
TT=HD/'lib/sky130_fd_sc_hd__tt_025C_1v80.lib'
CELL='sky130_fd_sc_hd__'
CLASSROOM=['basics','adder','alu','grf','cpu','pipe','cache','bank']
SYSTEM_IDS=['corex','pipex']
SOC_IDS=['mx1','mx5']
IDS=CLASSROOM+SYSTEM_IDS+SOC_IDS

def digest(p):
    with Path(p).open('rb') as handle:
        return hashlib.file_digest(handle,'sha256').hexdigest()

def load(path):
    return json.loads(Path(path).read_bytes())

def save(path,obj,indent=2):
    Path(path).write_text(json.dumps(obj,ensure_ascii=False,indent=indent,sort_keys=True)+'\n',encoding='utf8')

def cmd(argv,cwd,log,env=None,tail=18):
    cwd=Path(cwd)
    log=cwd/log
    t=time.monotonic()
    with log.open('w') as out:
        r=subprocess.run(list(map(str,argv)),cwd=cwd,env=env,stdout=out,stderr=subprocess.STDOUT)
    if r.returncode:
        print('\n'.join(log.read_text(errors='replace').splitlines()[-tail:]),flush=True)
        raise RuntimeError(f'{argv[0]} exited {r.returncode}, see {log}')
    return round(time.monotonic()-t,3)

class Design:
    def __init__(self,key):
        if key not in IDS:
            raise ValueError(key)
        self.key=key
        self.name='chiplab_'+key
        self.root=BASE/key
        self.src=SRC/key
        self.out=ASIC/'runs'/key
        self.rtl=self.src/(self.name+'.v')
        self.out.mkdir(exist_ok=True,parents=True)
        self.root.mkdir(exist_ok=True,parents=True)

    def stash(self,path,name=None):
        if not name:
            name=Path(path).name
        dest=self.out/name
        source=Path(path)
        if not source.is_file():
            raise FileNotFoundError(source)
        if not dest.exists() or source.stat().st_size!=dest.stat().st_size or digest(source)!=digest(dest):
            shutil.copyfile(source,dest)
        return dest

    def run_yosys(self,script,tag):
        (self.root/(tag+'.ys')).write_text(script,encoding='utf-8')
        return cmd(['yosys','-Q','-s',tag+'.ys'],self.root,tag+'.log')
