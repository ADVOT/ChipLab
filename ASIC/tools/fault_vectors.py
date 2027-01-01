"""Independent source-to-terminal flood test of the PDK SPICE cell library.
No retention model in a faulty cell: enumerate every fully driven, static
control solution. No analog value inferred for floating or fighting drivers.
"""
from sky_cells import *
from itertools import product
import gzip

def outcomes(m,case,reference):
    index={n:j for j,n in enumerate(m.nodes)}
    rails={n:v for n,v in POWER.items() if n in index}
    rails.update({n:case>>j&1 for j,n in enumerate(m.input)})
    variables=[n for n in m.gates if n not in rails]
    def evaluate(control,device,force):
        # Evaluate with two independent floods. A floating component is never
        # reached by either. Both polarities arriving is a potential conflict.
        edges=defaultdict(list)
        for t in m.mos:
            if (force if t.ident==device else control[t.g]!=t.p):
                edges[t.s].append(t.d);edges[t.d].append(t.s)
        marks=[0]*len(m.nodes)
        for seed,val in rails.items():
            mask=1<<val;work=[seed]
            while work:
                here=work.pop();j=index[here]
                if marks[j]&mask:continue
                marks[j]|=mask;work.extend(edges[here])
        return ''.join('Z01!'[v] for v in marks)
    expected=''.join('Z01'[1+v] for v in reference)
    nominal={n:reference[j] for n,j in index.items()}
    def stable(device=None,force=False):
        aligned=[]
        for values in product((0,1),repeat=len(variables)):
            guessed=dict(zip(variables,values))
            result=evaluate(rails|guessed,device,force)
            if '!' in result:continue
            if any(result[index[k]]!=str(bit) for k,bit in guessed.items()):continue
            aligned.append(result)
        return sorted(aligned)
    direct=evaluate(nominal,None,False)
    solutions=stable()
    eligible=[s for s in solutions if not m.seq or s[index['Q']]==expected[index['Q']]]
    if direct!=expected or eligible!=[expected]:raise ValueError((m.name,case,'healthy reference'))
    return dict(sample=case,original=direct,stable=solutions,cuts={tx.ident:[
        dict(immediate=evaluate(nominal,tx.ident,forced),stable=stable(tx.ident,forced))
        for forced in [False,True]] for tx in m.mos})

def main():
    base=ASIC/'runs/library'
    cells=load(base/'cells.json')['masters']
    db=library()
    data={};total=0;tests=0;counts=Counter()
    for name,c in cells.items():
        if not c['mos']:continue
        m=db[name]
        if set(x.ident for x in m.mos)!={x['id'] for x in c['mos']} or m.nodes!=c['nodes']:raise ValueError(name)
        ps=[outcomes(m,j,row) for j,row in enumerate(c['states'])]
        data[name]=ps
        for p in ps:
            total+=1
            for pair in p['cuts'].values():
                for f in pair:
                    tests+=1
                    counts['conflict']+='!' in f['immediate']
                    counts['multiple']+=len(f['stable'])>1
                    counts['absent']+=not f['stable']
                    counts['visible']+=f['immediate']!=p['original']
    target=base/'cuts.json.gz'
    obj=dict(result='PASS',cells=digest(base/'cells.json'),spice=digest(SPICE),script=digest(__file__),
        pins={k:db[k].pins for k in data},masters=data,tests=tests,vectors=total,counts=counts)
    target.write_bytes(gzip.compress(json.dumps(obj,sort_keys=True,separators=(',',':')).encode(),mtime=0))
    print('PASS',len(data),'masters',total,'vectors',tests,'open/bridge cases',dict(counts))
if __name__=='__main__':main()
