"""Executable specification for the course ISA, independent of the .NET and HDL decoders.
Inputs are the actual binary words. The scoreboard has no pipeline or cycle model.
It checks architectural commits, traps, accepted memory operations and final state."""
from foundation import *
from collections import Counter
from dataclasses import dataclass
from random import Random
from itertools import chain
import argparse

U=0xffffffff
START=0x3000
KERNEL=(0x80000000,0x80000180,0xbfc00400)
ROOT=ASIC/'benches/extended'
DEST=ASIC/'benches/stress'
SEED=0x534b5931

def signed(n,width):
    return (n&((1<<width)-1))-(1<<width if n&(1<<(width-1)) else 0)
def eq(a,b,label):
    if a!=b:raise ValueError((label,str(a)[:240],str(b)[:240]))
def ensure(b,reason):
    if not b:raise ValueError(reason)
@dataclass
class Job:
    name:str
    user:list
    handler:list
    wait:int=0
    after:int=0
    irq:int=0
    busy:int=0
    clocks:tuple=(0,0)
    @property
    def image(self):
        ensure(len(self.user)<=32 and len(self.handler)<=32,self.name+' IM bounds')
        return self.user+[0]*(32-len(self.user))+self.handler+[0]*(32-len(self.handler))

class Trap(Exception):
    def __init__(self,code,va=None,miss=False):
        self.code,self.va,self.miss=code,va,miss

class Machine:
    def __init__(self,job):
        self.job=job
        self.r=[0]*32
        self.cp={0:0,2:0,8:0,10:0,12:0xfc01,13:0,14:0,15:0x101}
        self.serviced=0
        self.table=[None]*8
        self.lru=[0]*4
        self.ram=[0]*1024
        self.commits=[];self.traps=[];self.bus=[];self.ops=Counter()
        self.pc=START
        for _ in range(1600):
            at=self.pc
            try:
                if at&3: raise Trap(4,at)
                if START<=at<START+len(job.user)*4: insn=job.user[(at-START)//4]
                elif at&~127 in KERNEL and ((at&127)>>2)<len(job.handler):insn=job.handler[(at&127)>>2]
                else:break
                self.pc=(at+4)&U
                op=self.step(insn)
                self.r[0]=0
                self.ops[op]+=1
                self.commits.append((at,insn,*self.r))
                if job.after==len(self.commits):self.cp[13]|=job.irq<<10
                live=self.cp[12]&self.cp[13]&0xfc00
                if op!='eret' and self.cp[12]&3==1 and live:
                    at=self.pc
                    self.serviced=1<<(live.bit_length()-1)
                    raise Trap(0)
            except Trap as trap:
                code=trap.code
                first=not self.cp[12]&2
                self.pc=KERNEL[2 if code==0 else 0 if trap.miss and first else 1]
                if first:self.cp[14]=at
                self.cp[12]|=2
                self.cp[13]=(self.cp[13]&0xfc00)|(code<<2)
                if trap.va!=None:self.cp[8]=trap.va
                if code in (1,2,3):self.cp[10]=(self.cp[10]&255)|(trap.va&0xffffff00)
                self.traps.append((code,at,self.cp[14],self.pc,self.cp[8]))
        else:raise ValueError(job.name+' did not terminate')
    def lookup(self,key):
        vpn=key>>8
        group=vpn&3
        for way in range(2):
            index=group+(way<<2)
            entry=self.table[index]
            if not entry:continue
            hi,lo=entry
            if vpn==hi>>8 and (lo&1 or (hi&255)==(key&255)):return index
        return None
    def address(self,va,store):
        if va&3:raise Trap(5 if store else 4,va)
        if not self.cp[12]&0x10000:return va&4095
        index=self.lookup((va&~255)|(self.cp[10]&255))
        if index==None:raise Trap(3 if store else 2,va,True)
        frame=self.table[index][1]
        if not frame&2:raise Trap(3 if store else 2,va)
        if store and not frame&4:raise Trap(1,va)
        self.lru[index&3]=1-(index>>2)
        return (frame&0xf00)|(va&255)
    def step(self,w):
        op=w>>26;fun=w&63;rt=w>>16&31;rs=w>>21&31;rd=w>>11&31
        a=self.r[rs];b=self.r[rt];imm=signed(w,16)
        def wr(i,x):
            if i:self.r[i]=x&U
        def add(i,x,y):
            z=signed(x,32)+y
            if z<-(1<<31) or z>=(1<<31):raise Trap(12)
            wr(i,z)
        if w==0:return 'nop'
        if op==0:
            if fun==0x20:add(rd,a,signed(b,32));return 'add'
            if fun==0x22:add(rd,a,-signed(b,32));return 'sub'
            if fun==0x21:wr(rd,a+b);return 'addu'
            if fun==0x23:wr(rd,a-b);return 'subu'
            if fun==8:self.pc=a;return 'jr'
            if fun==9:wr(rd,self.pc);self.pc=a;return 'jalr'
            if fun in (12,13):raise Trap(fun-4)
        if op==8:add(rt,a,imm);return 'addi'
        if op==9:wr(rt,a+imm);return 'addiu'
        if op==13:wr(rt,a|(w&65535));return 'ori'
        if op==15:wr(rt,w<<16);return 'lui'
        if op in (35,43):
            store=op==43;va=(a+imm)&U
            pa=self.address(va,store)
            if store:self.ram[pa//4]=b
            else:wr(rt,self.ram[pa//4])
            self.bus.append((int(store),va,pa,self.ram[pa//4]))
            return 'sw' if store else 'lw'
        if op in (4,5):
            if (a==b)==(op==4):self.pc=(self.pc+4*imm)&U
            return 'beq' if op==4 else 'bne'
        if op in (2,3):
            if op==3:wr(31,self.pc)
            self.pc=((self.pc-4)&0xf0000000)|((w&0x3ffffff)<<2)
            return 'j' if op==2 else 'jal'
        if op==16:
            if not (w&2047) and rd in self.cp:
                if rs==0:wr(rt,self.cp[rd]);return 'mfc0'
                if rs==4:
                    if rd in (0,2,10,12,14):self.cp[rd]=b&{0:7,2:0xf07,10:U,12:0x1fc03,14:U}[rd]
                    return 'mtc0'
            if w==0x42000018:
                self.pc=self.cp[14]
                self.cp[12]&=~2;self.cp[13]&=~self.serviced;self.serviced=0
                return 'eret'
            if w==0x42000008:
                n=self.lookup(self.cp[10])
                self.cp[0]=n if n!=None else (0x80000000|((self.cp[10]>>8)&3))
                return 'tlbp'
            if w==0x42000001:
                self.cp[10],self.cp[2]=self.table[self.cp[0]&7] or (0,0)
                return 'tlbr'
            if w in (0x42000002,0x42000006):
                group=self.cp[10]>>8&3
                index=self.cp[0]&7
                if w==0x42000006:
                    index=next((k for k in (group,group+4) if self.table[k]==None),group+self.lru[group]*4)
                self.table[index]=self.cp[10],self.cp[2]
                self.lru[index&3]=1-(index>>2)
                return 'tlbwi' if w==0x42000002 else 'tlbwr'
        raise Trap(10)

def baseline():
    programs=load(ROOT/'programs.json')
    gold=iter((ROOT/'commits.hex').read_text().splitlines())
    f=iter((ROOT/'soc.hex').read_text().splitlines())
    for index,meta in enumerate(programs):
        data=next(f).split()
        i,n,h,sc,pp,ret,wait,after,irq=map(int,data[:9])
        eq(i,index,'trial index')
        words=[(int(data[9],16)>>(32*k))&U for k in range(64)]
        job=Job(meta['title'],words[:n],words[32:32+h],wait,after,irq,0,(sc,pp))
        eq(job.image,words,'ROM padding')
        machine=Machine(job)
        eq(len(machine.commits),ret,'commits '+job.name)
        for j,t in enumerate(machine.commits):
            row=next(gold).split()
            eq(tuple(map(int,row[:2])),(i,j),'sequence')
            eq(t,tuple(int(v,16) for v in row[2:]),f'{job.name} retirement {j}')
        traps=[tuple(r[k] for k in ('Code','Pc','Return','Vector','Bad')) for r in meta['exceptions']]
        eq(machine.traps,traps,'trap vector '+job.name)
        for count in (sc,pp):
            rows=[[int(v,16) for v in next(f).split()] for j in range(count)]
            accesses=[(r[5],r[23],r[2]&0xfff,r[3] if r[5] else r[6]) for r in rows if r[4] or r[5]]
            eq(len(accesses),len(machine.bus),'access count')
            for a,b in zip(accesses,machine.bus,strict=True):
                eq(a[:3],b[:3],'VA / PA '+job.name)
                if a[0]:eq(a[3],b[3],'store data '+job.name)
        eq(machine.ram,[int(v,16) for v in next(f).split()],'RAM '+job.name)
        yield job
    ensure(next(gold,None)==next(f,None)==None,'unconsumed baseline')

def reg(d,a,b,fn):return a<<21|b<<16|d<<11|fn
def imm(op,d,a,v):return op<<26|a<<21|d<<16|(v&65535)
def add(d,a,v):return imm(9,d,a,v)
def read(d,offset,a=0):return imm(35,d,a,offset)
def write(d,offset,a=0):return imm(43,d,a,offset)
def take(op,slot):return op<<26|(START//4+slot)
def cpr(d,index):return (16<<26)|(d<<16)|(index<<11)
def cpw(d,index):return cpr(d,index)|(4<<21)
def constant(d,x):return [imm(15,d,0,x>>16),imm(13,d,d,x)]
ERET=0x42000018
SKIP=[cpr(26,13),cpr(27,14),add(27,27,4),cpw(27,14),ERET]
ACK=[cpr(26,13),cpr(27,14),add(16,16,1),ERET]

def generated(rounds):
    r=Random(SEED)
    for t in range(rounds):
        wait=t%4
        def job(kind,words,kern=None,after=0,irq=0):
            # At least every fourth cycle grants the bus, for deterministic progress.
            return Job(f'{kind}-{t:03}',words,kern or [],wait,after,irq,r.getrandbits(32)&0x77777777)
        # R-type, zero register, negative immediates, overlap of both forwarding paths.
        words=constant(8,r.getrandbits(32))+constant(9,r.getrandbits(32))
        for j in range(25):
            d=r.choice([0,8,9,10,11,12,13,14,15]);b=r.randrange(8,16)
            a=words[-1]>> (11 if words[-1]>>26==0 else 16)&31
            x=r.randrange(-32768,32768)
            words.append(r.choice([reg(d,a,b,33),reg(d,b,a,35),imm(13,d,a,x),add(d,a,x),reg(d,a,a,33)]))
        yield job('bypass',words+[reg(2,8,9,33),write(2,4092),read(3,-4)])
        # Taken branch and explicit wrong-path stores after a load-use interlock.
        p=4*r.randrange(1021)
        words=[add(8,0,r.randrange(2,12)),add(9,0,r.randrange(-30000,30001)),write(9,p),
               read(10,p),imm(4,10,9,1),write(0,p),reg(2,10,2,33),add(8,8,-1),
               imm(5,8,0,-6),write(2,p+4),read(11,p+4),reg(3,2,11,35),imm(5,3,0,1),read(4,p)]
        yield job('loop',words)
        # Conflict accesses across the four-way cache. All high addresses alias low 12 bits when VM=0.
        base=r.randrange(16)*4
        tags=r.sample(range(64),7)
        ofs=lambda n:base+64*tags[n]
        words=constant(9,r.getrandbits(32))+[imm(15,13,0,r.getrandbits(16))]
        for j in range(6):words.extend([add(9,9,r.randrange(1,200)),write(9,ofs(j),13)])
        for j,v in enumerate([2,3,2,1,5,4,6,1,4,0,3,2,0,5,6]):
            words.append(read(j+1,ofs(v)-4096))
        yield job('thrash',words+[reg(24,4,5,33)])
        # jal -> load target -> jalr to a different link register -> jr -> jr.
        arg=r.randrange(-10000,10001)
        words=[add(8,0,arg),add(9,0,START+12*4),write(9,p),take(3,6),
               reg(2,8,31,33),take(2,15),read(10,p),reg(18,10,0,9),reg(8,8,18,33),
               reg(0,31,0,8),write(0,p),0,reg(8,8,8,33),reg(0,18,0,8),write(0,p),read(4,p)]
        yield job('link',words)
        # Signed exceptions must not clobber the destination or a younger store.
        bad=r.randrange(1,4)+p
        words=constant(8,0x7fffffff)+constant(9,0x80000000)+[add(10,0,r.randrange(1,24000)),
            write(10,p),read(11,p),reg(11,8,11,32),reg(11,9,10,34),imm(8,11,8,1),
            reg(2,9,10,32),reg(3,8,10,34),imm(8,4,9,3),12,13,0xfc000000|r.getrandbits(26),
            write(0,bad),read(11,bad),read(12,p),cpr(5,8),reg(6,11,12,35)]
        yield job('trap',words,SKIP)
        # TLB write/probe/read, ASID and global bit, Invalid, Mod, miss, valid aliases.
        vpn=(0x20+t%4)<<8;idx=(t&3)|(r.randrange(2)<<2);asid=r.randrange(1,251)
        lo=(r.randrange(16)<<8)|[6,7,2,4,6,7,2,0][t%8]
        addr=vpn+r.randrange(64)*4
        words=[add(8,0,vpn|asid),cpw(8,10),add(9,0,idx),cpw(9,0),add(10,0,lo),cpw(10,2),0x42000002,
               0x42000001,cpr(2,2),add(8,0,vpn|(asid+(1 if t%8 in (4,5) else 0))),cpw(8,10),
               0x42000008,cpr(3,0),imm(15,11,0,1),cpw(11,12),write(8,addr),read(12,addr),
               read(13,addr+0x400),write(12,addr+0x800),read(14,addr+1),cpr(4,8),cpr(5,10),cpr(6,13)]
        yield job('dtlb',words,SKIP)
        # Fill two ways, touch the older, replace and probe both victims.
        words=[add(8,0,vpn|asid),cpw(8,10),add(9,0,lo|6),cpw(9,2),0x42000006,
               add(8,8,0x400),cpw(8,10),add(9,9,256),cpw(9,2),0x42000006,
               imm(15,11,0,1),cpw(11,12),write(8,addr),add(8,8,0x400),cpw(8,10),0x42000006,
               read(12,addr),add(8,8,-0x400),cpw(8,10),0x42000008,cpr(2,0),read(13,addr+0x400),
               read(14,addr+0x800),cpr(3,8)]
        yield job('replace',words,SKIP)
        # One or two simultaneous pending timer interrupts after a chosen commit.
        words=[add(8,0,arg),write(8,p),read(9,p),reg(10,9,8,33),imm(4,10,10,1),
               write(0,p),read(11,p),write(10,p+4),read(12,p+4),reg(13,12,11,35),cpr(14,13),
               add(15,13,1),reg(2,16,15,33),read(3,p)]
        yield job('irq',words,ACK,t%9+1,(1<<(t%6))|(1<<((t+2)%6) if t&1 else 0))

def export(rounds=32):
    DEST.mkdir(parents=True,exist_ok=True)
    jobs=list(chain(baseline(),generated(rounds)))
    stats=[];hist=Counter();causes=Counter();keys=set();banks=set();addresses=set()
    with (DEST/'stress.hex').open('w',encoding='ascii') as out,(DEST/'retire.log').open('w',encoding='ascii') as trace:
        def row(*words):print(' '.join(f'{x:08x}' for x in words),file=out)
        row(len(jobs))
        for k,job in enumerate(jobs):
            m=Machine(job)
            ensure(m.commits and tuple(job.image+[job.irq,job.after,job.wait,job.busy]) not in keys,job.name)
            keys.add(tuple(job.image+[job.irq,job.after,job.wait,job.busy]))
            hist.update(m.ops);causes.update(ex[0] for ex in m.traps)
            row(k,len(job.user),len(job.handler),job.wait,job.after,job.irq,job.busy,*job.clocks,len(m.commits),len(m.traps),len(m.bus))
            row(*job.image)
            for j,record in enumerate(m.commits):
                row(*record)
                print(f'{k} {j}',*(f'{x:08x}' for x in record),file=trace)
            for x in m.traps:row(*x)
            lru=[[] for _ in range(4)];hits=0
            for op,va,pa,value in m.bus:
                line=pa>>4;group=lru[line&3];hit=int(line in group)
                if hit:group.remove(line);hits+=1
                group.append(line)
                if len(group)>4:group.pop(0)
                addresses.add(pa);banks.add((pa>>2)&3)
                row(op,va,pa,value,hit)
            row(*m.ram)
            row(*(m.cp[x] for x in (0,2,8,10,12,13,14)),*m.lru)
            for entry in m.table:row(int(entry!=None),*(entry or (0,0)))
            stats.append(dict(index=k,name=job.name,commits=len(m.commits),traps=len(m.traps),accesses=len(m.bus),
                hits=hits,wait=job.wait,after=job.after,irq=job.irq,busy=job.busy))
    summary=dict(seed=SEED,rounds=rounds,programs=len(jobs),opcodes=dict(hist),causes=dict(causes),addresses=len(addresses),
        words=1024*len(jobs),banks=sorted(banks),**{x:sum(t[x] for t in stats) for x in ['commits','traps','accesses','hits']})
    save(DEST/'suite.json',dict(**summary,fixtures=stats,source=digest(__file__),
        inputs={p.name:digest(p) for p in [DEST/'stress.hex',DEST/'retire.log',ROOT/'soc.hex',ROOT/'programs.json',ROOT/'commits.hex']}))
    print(summary,flush=True)
    return summary
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('--rounds',type=int,default=32)
    export(ap.parse_args().rounds)

