"""Build compact offline traces from a fixed HDL source under Icarus."""
from pathlib import Path
import hashlib,json,os,subprocess
BASE=Path(__file__).resolve().parents[1]
SRC=BASE/'Native/Course/lesson_vectors.sv'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def run():
    work=Path(os.environ.get('CL_WORK',BASE/'verification'))/'course-hdl'
    work.mkdir(parents=True,exist_ok=True)
    v=subprocess.run(['iverilog','-V'],check=True,capture_output=True,text=True).stdout.splitlines()[0]
    compiled=work/'lesson.vvp'
    subprocess.run(['iverilog','-g2012','-Wall','-s','lesson_vectors','-o',compiled,SRC],check=True)
    trace=subprocess.run(['vvp',compiled],check=True,capture_output=True,text=True).stdout
    (BASE/'verification/course-icarus.log').write_text(trace,'utf-8')
    rows={};half={};enabled={}
    for line in trace.splitlines():
        key,k,*out=line.split();k=int(k)
        if key=='DONE' and k==256:continue
        bucket={'V':rows,'H':half,'E':enabled}[key]
        if k in bucket:raise RuntimeError('duplicate '+line)
        bucket[k]=out
    def require(ok,msg):
        if not ok:raise ValueError(msg)
    require(set(rows)==set(enabled)==set(range(256)) and set(half)==set(range(8)) and
            trace.rstrip().endswith('DONE 256'),'incomplete trace')
    examples=[]
    for k in range(256):
        q=rows[k];a=k>>4;b=k&15
        x,y='01xz'[(k>>2)&3],'01xz'[k&3]
        resolved=x if x==y or y=='z' else y if x=='z' else 'x'
        logic='0' if '0'in(x,y) else '1' if x==y=='1' else 'x'
        require(len(q)==14 and q[0]==format((k&7).bit_count(),'02b') and q[1:3]==[resolved,logic],('logic',k,q))
        require(list(map(int,q[3:]))==[a&b,int(a!=0 and b!=0),a.bit_count()%2,k,k.bit_count(),b,b,b,a,a,0]
            and list(map(int,enabled[k]))==[b,b],('sequence',k,q))
        if k<8:
            u=k>>2;w=k>>1&1;c=k&1
            require(list(map(int,half[k]))==[u^w,u&w,c&(u^w),u+w+c],('hierarchy',k))
        examples.append(q+enabled[k])
    ans=dict(schema=1,source=sha(SRC),builder=sha(Path(__file__)),simulator=v,
        trace=sha(BASE/'verification/course-icarus.log'),rows=examples,half=[half[k] for k in range(8)])
    (BASE/'Native/Evidence/course-verilog.json').write_text(json.dumps(ans,separators=(',',':'))+'\n','utf-8')
    print('PASS',v,'256 vectors, 8 hierarchical traces, four-state data and NBA sampling')
if __name__=='__main__':run()
