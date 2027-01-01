"""Join the physical cut, witness index, independent SAT check and full .NET replay."""
from foundation import *
from stress_audit import need,N,EV,manifest,match
import gzip,sys,struct
def verify_static(key,g,add):
    path=EV/(key+'.cut.json')
    a=load(path);r=load(EV/(key+'.cut-replay.json'));m=load(EV/(key+'.live.json'))
    need(a['result']==r['result']=='PASS' and a['key']==r['key']==key and a['gds']==r['gds']==g['gds']
         and a['atlas']==g['atlasSha'] and a['live']==r['live']==m['sha'],'conditional gate data')
    need(a['devices']==m['unknown']==a['possible']+a['fixed'] and a['fixed']==r['fixedGates'] and
         r['frames']==a['frames'] and a['possible']==r['verified'] and r['sha']==a['sha'] and
         (a['negative']>0)==(a['fixed']>0),'gate outcome count')
    match(EV/(key+'.live.json'),a['evidence'])
    manifest(ASIC/'tools',a['scripts'],['switch_static.py','live_audit.py'])
    manifest(N,r['files'],['Layout/GateCut.cs','Checks/GateCutTests.cs','Layout/ActivationBook.cs','Layout/PhysicalState.cs',
        'Layout/Die.cs','Evidence/'+key+'.cut.json','Evidence/'+key+'.live.json'])
    data=EV/(key+'.cut.gz');match(data,a['sha'])
    with gzip.open(data) as f:
        need(f.read(8)==b'CLGATE01','conditional gate header')
        h=json.loads(f.read(struct.unpack('<I',f.read(4))[0]))
        need(all(a[k]==v for k,v in h.items()),'gate snapshot header')
        need(len(f.read())==h['sources']*4+((h['sources']+7)//8)*h['frames']+9*h['devices'],'gate snapshot extent')
    cnf=ASIC/'runs'/key/'mos-cut.cnf.gz';match(cnf,a['cnf'])
    pkg=Path(os.environ.get('CL_ATPG','/opt/chiplab/atpg'))
    need(len(a['wheels'])>=2,'solver provenance')
    for name,digest0 in a['wheels'].items():match(pkg.with_name('atpg-wheels')/name,digest0)
    sys.path.insert(0,str(pkg))
    from pysat.solvers import Minisat22
    import pysat
    need(a['pysat']==pysat.__version__,'solver interface version')
    # Parse the actual deliverable, not the Python object used to generate it.
    with gzip.open(cnf,'rt') as f,Minisat22() as s:
        prefix,fmt,size,nc=f.readline().split()
        n=int(size);cnt=int(nc)
        need((prefix,fmt)==('p','cnf') and n==g['nets']+a['goals'],'CNF size')
        for j in range(cnt):
            clause=list(map(int,f.readline().split()))
            need(len(clause)>1 and clause[-1]==0 and all(0<abs(x)<=n for x in clause[:-1]),'literal range')
            if a['negative'] and j==cnt-1:
                need(len(clause)-1==a['negative'] and all(x>g['nets'] for x in clause[:-1]) and s.solve(),'non-vacuous miter')
            s.add_clause(clause[:-1])
        need(f.read()=='' and s.solve()==(not a['negative']),'independent DIMACS check')
    add('静态约束',f"对另外 {a['devices']:,} 只 MOS 求解相反栅极电平，{a['fixed']:,} 只在稳定数字逻辑中不可实现。CaDiCaL、Glucose 和独立回读的 MiniSat 检查约束。其余 {a['possible']:,} 只用 {a['frames']} 组端口与 Q 赋值复算。")
    add('可达性范围','静态分析允许任意已存 Q，只约束异步清零关系。赋值满足门级连接，不代表从复位出发有指令可以执行到此处。F4 可单独查看。','范围')
if __name__=='__main__':
    for key in sys.argv[1:]:verify_static(key,load(ASIC/'runs'/key/'geometry.json'),print)
