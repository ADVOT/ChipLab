"""Extract digital switch states from the actual PDK subcircuits, not gate cartoons."""
from sky_cells import *
from itertools import product

def solve(m,inputs,held=None):
    # A steady-state transistor network can be solved by enumerating only
    # unresolved control electrodes. A series stack may have floating diffusion,
    # never substitute a low level for an unconnected island.
    pins={**POWER,**inputs}
    if m.name.startswith('conb_'):
        assert {(q[1],q[2]) for q in m.other}=={('VGND','LO'),('HI','VPWR')}
        pins.update(LO=0,HI=1)
    vars=[n for n in m.gates if n not in pins]
    solutions=[]
    for bits in product((0,1),repeat=len(vars)):
        proposal={**pins,**dict(zip(vars,bits))}
        roots={n:n for n in m.nodes}
        def root(n):
            while roots[n]!=n:n=roots[n]
            return n
        for t in m.mos:
            if proposal[t.g]!=int(t.p):
                roots[root(t.s)]=root(t.d)
        rails={}
        for node in m.nodes:
            if node not in pins:continue
            r=root(node)
            if rails.setdefault(r,pins[node])!=pins[node]:break
        else:
            state={n:rails.get(root(n),-1) for n in m.nodes}
            if any(state[n]!=proposal[n] for n in vars):continue
            if any(state[n]<0 for n in m.output):continue
            if held is not None and state['Q']!=held:continue
            solutions.append(state)
    if len(solutions)!=1:
        raise ValueError(f'{m.name}: {inputs} Q={held}, stable driven solutions={len(solutions)}')
    return solutions[0]

def vectors(m):
    result=[]
    duty=[set() for _ in m.mos]
    ninputs=len(m.input)+(1 if m.seq else 0)
    for i in range(1<<ninputs):
        signals={n:(i>>j)&1 for j,n in enumerate(m.input)}
        held=None
        if m.seq:
            held=(i>>len(m.input))&1 if signals.get('RESET_B',1) else 0
        state=solve(m,signals,held)
        expected={'Q':held} if m.seq else m.logic(signals)
        for n,want in expected.items():
            if state[n]!=want:raise ValueError((m.name,signals,n,want,state[n]))
        for j,t in enumerate(m.mos):
            if state[t.g]<0:raise ValueError((m.name,i,t))
            duty[j].add(state[t.g]!=int(t.p))
        result.append([state[n] for n in m.nodes])
    return {'states':result,'input':m.input,'nodes':m.nodes,'output':m.output,
        'sequential':m.seq,'toggled':sum(len(bits)==2 for bits in duty),'static':sum(len(bits)==1 for bits in duty)}
if __name__=='__main__':
    db=library()
    for tag in used()+['clkbuf_16','decap_3','fill_1','tapvpwrvgnd_1','diode_2']:
        m=db[tag]
        states=vectors(m)
        print(tag,len(m.mos),'MOS',len(states['states']),'patterns',states['toggled'],'both,',states['static'],'static')
