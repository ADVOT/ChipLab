from pathlib import Path
from random import Random
root=Path(__file__).resolve().parent
def fmt(words):return ' '.join(f'{a&0xffffffff:08X}' for a in words)
def i(op,s,t,x):return (op<<26)|(s<<21)|(t<<16)|(x&65535)
def r(s,t,d,fn):return (s<<21)|(t<<16)|(d<<11)|fn
def j(op,index):return (op<<26)|(0xC00+index)
cases=[
 ('forward',16,[0x24010020,0x2402002a,0xac220000,0x8c230000,0x00622021,0x10840001,0x2405ffff,j(2,7)]),
 ('alu',21,[i(15,0,1,0x8001),i(13,1,1,0xf123),i(9,0,2,-1),r(1,2,3,33),r(3,1,4,35),r(2,2,0,33),i(9,0,5,-42),i(9,5,6,42),i(13,0,7,0xffff),i(43,0,7,124),i(35,0,8,124),i(43,0,8,0),i(35,0,9,0),j(2,13)]),
 ('branches',32,[i(9,0,1,4),i(9,0,2,0),r(2,1,2,33),i(9,1,1,-1),i(5,1,0,-3),i(4,1,0,1),i(9,0,5,-123),i(5,1,0,2),i(43,0,2,36),i(35,0,6,36),j(2,10)]),
 ('calls',32,[i(9,0,4,11),j(3,7),i(9,2,16,1),i(13,0,8,0x3028),r(8,0,17,9),r(2,16,18,33),j(2,12),r(4,4,2,33),r(31,0,0,8),i(9,0,2,-1),i(9,2,2,4),r(17,0,0,8),j(2,12)]),
 ('edge-words',18,[i(13,0,31,0xffff),i(43,0,31,124),i(35,0,10,124),i(4,10,31,1),i(9,0,9,90),j(2,31)]+[0]*25+[i(4,0,0,-32)]),
]
cases += [
 ('store-bypass',18,[i(9,0,1,37),i(43,0,1,0),i(35,0,2,0),i(43,0,2,4),i(35,0,3,4),i(4,1,3,1),i(43,0,0,4),j(2,7)]),
 ('load-address',20,[i(9,0,1,16),i(43,0,1,0),i(35,0,2,0),i(43,2,1,0),i(35,2,3,0),i(5,3,0,1),i(43,0,0,16),j(2,7)]),
 ('id-hold',17,[i(9,0,1,9),i(9,0,1,0),i(4,1,0,1),i(43,0,1,8),i(9,0,2,12),i(5,2,1,1),i(43,0,2,0),j(2,7)]),
 ('rom-window',39,[i(43,0,1,0)]+[i(9,1,1,1)]*31),
 ('jump-src',18,[i(13,0,1,0x3014),i(43,0,1,24),i(35,0,2,24),r(2,0,3,9),i(43,0,0,24),i(9,0,4,4),j(2,6)]),
]
rng=Random(723180)
for seed in range(3):
    a=[]
    for k in range(28):
        s,t,d=(rng.randrange(10) for _ in range(3))
        a.append(rng.choice([i(9,s,t,rng.randrange(65536)),i(13,s,t,rng.randrange(65536)),i(15,0,t,rng.randrange(65536)),r(s,t,d,33),r(s,t,d,35),i(35,0,t,4*rng.randrange(32)),i(43,0,t,4*rng.randrange(32))]))
    cases.append(('stream'+str(seed),35,a+[j(2,28)]))
(root/'cpu.vec').write_text('\n'.join(f'{label}|{ticks}|{fmt(a)}' for label,ticks,a in cases)+'\n',encoding='ascii')
seq=[(0,0,0)]+[(1,a,0) for a in (0,64,128,192,0,256,64,128,192)]+[(2,a,0xCAFEB000+a) for a in (0,4,8,12,16,4092,4092,20)]+[(1,a,0) for a in (12,4,8,0,16,20,4092)]+[(0,0,0)]
rnd=[(rng.randrange(1,3),4*rng.choice([rng.randrange(1024),rng.randrange(24)]),rng.getrandbits(32)) for _ in range(105)]
(root/'cache.vec').write_text('\n'.join(f'{name}|{len(v)}|{fmt([u for row in v for u in row])}' for name,v in [('mixed',seq),('random',rnd)])+'\n',encoding='ascii')
