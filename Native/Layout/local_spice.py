"""Noninteractive ngspice bridge for ChipLab-EDA.
Invoked by the desktop with -I -B under 'nobody'. No netlist is accepted
from the editor. Only generated primitive devices and numeric PWLs enter.
"""
import hashlib,os,sys,subprocess,re,struct,resource
def require(b,msg):
    if not b:raise ValueError(msg)
def mem(name):return os.memfd_create(name,os.MFD_CLOEXEC)
def read(fd):
    os.lseek(fd,0,0)
    with os.fdopen(fd,'rb') as f:return f.read()
lib='/opt/chiplab/pdk/sky130A/libs.tech/ngspice/sky130.lib.spice'
with open(lib,'rb') as f:
    require(hashlib.file_digest(f,'sha256').hexdigest()=='17c208a699228f5acb87bf59c09c22a4c4d3937b6766b4957737d34e8e075f64','SKY130 library revision')
source=sys.stdin.buffer.read(1<<20)
require(len(source)<1<<20,'deck size')
lines=source.decode('ascii').splitlines()
require(lines[0]=='ChipLab SKY130 local window' and lines[-1]=='.end','deck')
require(sum(s.startswith('.lib ') for s in lines)==1,'library')
for line in lines[1:]:
    require(len(line)<65536 and re.fullmatch(r'[-+A-Za-z0-9_ ./()=]+',line),'invalid characters')
    if line.startswith('.lib '):
        require(line in ['.lib '+lib+' '+c for c in ['tt','ss','ff']],'model')
    elif line.startswith('.'):
        require(line=='.option scale=1u method=gear reltol=1e-4' or line in ('.temp 25','.temp -40','.temp 100','.end') or
            re.fullmatch(r'\.tran [0-9]+p [0-9]+p 0 [0-9]+p',line) or re.fullmatch(r'\.save( (?:v\(n[0-9]+\)|i\(v(?:dd|[dgsb]?[0-9]+)\)))+',line),'directive')
    else:
        require(line[0] in 'RXVC' and '/' not in line,'component')
digests={'tt':'034d16f02a84087917847e750f880a8a7fb83773a27045168f3320e8e74ba3a0',
         'ff':'361b1c5102d12a81529b2b8f4de18fd37080ae6df38934effb125d396ad6fcf8',
         'ss':'b3984923f71bdebc5928fcf65ac2d0a5cc4345f295f0225f468f0a33be1c4f08'}
def selected(corner):
    # Use the original MOS PM3 and mismatch files, and the complete
    # all.spice parameter file. The circuit contains only these two
    # families and ideal R/C devices. No model coefficients are rewritten.
    from pathlib import Path
    base=Path(lib).parent
    def refs(p):
        for filename in re.findall(rb'(?im)^[ \t]*\.include\s+"([^"]+)"',p.read_bytes()):
            q=(p.parent/filename.decode()).resolve()
            require(q.is_relative_to(base.parent.parent.resolve()),'PDK path')
            yield q
    top=base/'corners'/(corner+'.spice')
    parts=[q for q in refs(top) if '__nfet_01v8__' in q.name or '__pfet_01v8_hvt__' in q.name]
    require(len(parts)==4,'incomplete model files')
    parts.append(base/'all.spice')
    todo=[top,*parts];seen={}
    while todo:
        p=todo.pop()
        if p in seen:continue
        seen[p]=hashlib.sha256(p.read_bytes()).digest()
        if p!=top:todo.extend(refs(p))
    check=hashlib.sha256(b''.join(sorted(seen.values()))).hexdigest()
    require(digests[corner]==check,'model fingerprint '+check)
    return '\n'.join(['.param mc_mm_switch=0','.param mc_pr_switch=0']+[f'.include "{p}"' for p in parts])

corner=lines[1].split()[-1]
require(all(s.split()[5] in ('sky130_fd_pr__nfet_01v8','sky130_fd_pr__special_nfet_01v8','sky130_fd_pr__pfet_01v8_hvt') for s in lines if s.startswith('X')),'device type')
lines[1]=selected(corner)
run_deck=('\n'.join(lines)+'\n').encode('ascii')
raw=mem('chiplab-wave')
log=mem('chiplab-out')
resource.setrlimit(resource.RLIMIT_CORE,(0,0))
resource.setrlimit(resource.RLIMIT_FSIZE,(96<<20,96<<20))
cmd=['/usr/bin/ngspice','-n','-b','-r','/proc/self/fd/'+str(raw),'-o','/proc/self/fd/'+str(log)]
run=subprocess.run(cmd,input=run_deck,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,pass_fds=(raw,log),cwd='/tmp',timeout=45,
    env={'LANG':'C','LC_ALL':'C','PATH':'/usr/bin:/bin','HOME':'/nonexistent','OMP_NUM_THREADS':'1','OPENBLAS_NUM_THREADS':'1'})
trace=read(log);data=read(raw)
trace+=("\nChipLab: active PDK include tree sha256 "+digests[corner]+"; export uses full .lib\n").encode()
if run.returncode or b'Binary:' not in data or re.search(rb'^(Error|Fatal|doAnalyses|run simulation\(s\) aborted)',trace,re.I|re.M):
    sys.stderr.buffer.write((run.stdout+trace)[-3500:]);sys.exit(2)
sys.stdout.buffer.write(b'CLRAW001'+hashlib.sha256(source).digest()+struct.pack('<II',len(trace),len(data))+trace+data)
