"""Replace primitive FF outputs by arbitrary Q and observe every next-state bit.

Keep all combinational RTL verbatim. Require the clock, reset, program shift,
pin names and storage enumeration to agree with the bit-level export. The
transition is the value immediately after a rising edge, including reset.
"""
from foundation import *
from collections import defaultdict
import re

def require(ok,label):
    if not ok:raise ValueError('state cut: '+str(label))

def width(n):
    return f'[{n-1}:0] ' if n>1 else ''

class StateCut:
    def __init__(self,d):
        self.d=d
        f=self.f=load(d.src/'fabric.json')
        self.ff=[(i,c) for i,c in enumerate(f['cells']) if c[1]==8]
        self.groups=defaultdict(list)
        self.indices={}
        for n,(i,c) in enumerate(self.ff):
            self.groups[f['parents'][str(c[2])]].append(n);self.indices[i]=n
        self.q=len(self.ff);self.im=len(f['program'])
        require(self.q==f['types']['FlipFlop'] and self.q+self.im==load(d.out/'synthesis.json')['storage'],'inventory')
        require(digest(d.rtl)==f['rtlSha'] and f['top']==d.name,'RTL binding')
        self.source=d.rtl.read_text()
        require(self.source.count('CL_Invert ResetDriver (.A(rst),.Y(reset_n));')==1,'reset polarity')
        require(self.source.count(f'assign n{f["clk"]} = clk;')==1,'clock port')
        fixed=(SRC/'primitives.v').read_text()
        require(re.search(r"module CL_FlipFlop\(input wire A,B,C,K, output reg Y\);\s*always @\(posedge K or negedge C\) begin\s*if\(!C\) Y<=1'b0;\s*else if\(B\) Y<=A;\s*end\s*endmodule",fixed),"FF definition")
        require("always @(posedge K) if(B) Y<=A;" in fixed,'program FF definition')
    def vector(self,name,signal='q',count=None):
        indices=self.groups[name]
        require(indices and indices==list(range(indices[0],indices[-1]+1)) and
                (count is None or len(indices)==count),name)
        return f'{signal}[{indices[-1]}:{indices[0]}]'
    def gate(self):
        f=self.f;d=self.d
        pat=r'  CL_FlipFlop U(\d+) \(\.A\(n(\d+)\),\.B\(n(\d+)\),\.C\(reset_n\),\.K\(n(\d+)\),\.Y\(n(\d+)\)\);'
        seq=iter(enumerate(self.ff))
        def replace(m):
            n,(i,c)=next(seq)
            require(tuple(map(int,m.groups()))==(i,c[5],c[6],c[8],c[4]) and c[7:]==[f['rst'],f['clk']],('FF pins',n))
            return f"  assign n{c[4]} = q[{n}]; assign d[{n}] = !reset_n ? 1'b0 : n{c[6]} ? n{c[5]} : n{c[4]};"
        txt,n=re.subn(pat,replace,self.source)
        require(n==self.q==self.source.count('CL_FlipFlop '),'unhandled FF')
        ports=f'input wire {width(n)}q, output wire {width(n)}d,'
        if self.im:
            ports+=f'\n    input wire {width(self.im)}program_q, output wire {width(self.im)}program_d,'
            positions=set()
            def serial(m):
                i=int(m[1])
                require(i not in positions and i<self.im,('shift index',i))
                positions.add(i)
                prev='im_serial' if i==0 else 'n'+str(f['program'][i-1])
                expected=f"  CL_Load I{i:04d} (.A({prev}),.B(im_load),.K(clk),.Y(n{f['program'][i]}));"
                require(m.group()==expected,expected)
                sig='im_serial' if not i else 'program_q['+str(i-1)+']'
                return f"  assign n{f['program'][i]}=program_q[{i}]; assign program_d[{i}]=im_load ? {sig} : program_q[{i}];"
            txt,m=re.subn(r'  CL_Load I(\d+) .*?;',serial,txt)
            require(m==self.im and 'CL_Load ' not in txt,'serial chain')
        return txt.replace(f'module {d.name}(',f'module {d.name}_cut(\n    {ports}',1)
    def catalog(self):
        return dict(ordinary=self.q,program=self.im,combinational=len(self.f['cells'])-self.q,
             fields={n:[a[0],a[-1]] for n,a in self.groups.items()})

def contract_run(d,cut,name,harness,checks,inputs,debug,extra=(),abc=True):
    root=d.root/'contracts'/name
    root.mkdir(parents=True,exist_ok=True)
    dest=d.out/'contracts'/name
    dest.mkdir(parents=True,exist_ok=True)
    for f,content in [('cut.sv',cut),('harness.sv',harness)]:
        (root/f).write_text(content)
    prefix=f"""read_verilog -sv {SRC/'primitives.v'} cut.sv harness.sv
hierarchy -check -top contract
proc
flatten
opt -full
check -assert
techmap
opt
"""
    if isinstance(abc,str):prefix+=abc+"\nopt_clean\n"
    elif abc:prefix+="abc -g AND\nopt_clean\n"
    prefix+="check -assert\n"
    script=prefix
    for label,params in checks:
        script+=f'log VERIFY_{label}\nsat -verify -prove {params} -show {debug} contract\n'
    for label,params in inputs:
        script+=f'log WITNESS_{label}\nsat -falsify -prove {params} -dump_json {label}.json -show {debug} contract\n'
    (root/'run.ys').write_text(script)
    elapsed=cmd(['yosys','-Q','-s','run.ys'],root,'run.log',tail=15)
    log=(root/'run.log').read_text()
    require(log.count('SAT proof finished - no model found: SUCCESS!')==len(checks) and
            log.count('SAT proof finished - model found: FAIL!')==len(inputs) and
            not re.search('Warning:.*(latch|multiple conflicting|no driver|out of bounds|undriven|implicit)',log,re.I),'solver log')
    files={}
    for file in ['harness.sv','run.ys','run.log']+[n+'.json' for n,_ in inputs]:
        d.stash(root/file,'contracts/'+name+'/'+file)
        files[file]=digest(dest/file)
    sources=[d.rtl,SRC/'primitives.v',Path(__file__)]+list(extra)
    if d.key!='basics':sources.append(d.src/'fabric.json')
    record=dict(key=d.key,test=name,checks=checks,witnesses=inputs,files=files,elapsed=elapsed,
                sources={str(p.relative_to(ASIC)):digest(p) for p in sources},cut=digest(root/'cut.sv'),result='PASS')
    save(dest/'proof.json',record)
    print(d.key,name,len(checks),'universal claims and',len(inputs),'negative/cover witnesses',elapsed,'s',flush=True)
    return record
