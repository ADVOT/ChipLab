"""Counterfactual transient. Suppress an operand pulse at its receiver pins.
Only flat pulses with identical initial & final states qualify. Keep all
other voltage sources, model cards, RC, measurement nodes and times identical.
A cut is an experiment on the adder boundary, not an alternative CPU trace.
"""
from addu_spice import *
from copy import deepcopy
from itertools import combinations
def trials(key,selection='',again=False):
    d=Design(key);design=probed(d);case=design[0]
    corner='tt';root=d.out/'slice';baseline=root/corner
    auth=load(baseline/'verified.json');old=load(baseline/'readings.json')
    original=case['events'][corner]['inputs']
    group=defaultdict(list)
    for terminal,wave in original.items():
        if len(wave)==1 or wave[-1][1]!=wave[0][1]:continue
        name,pin=terminal.split(':');cell=design[3][name]
        must(len(wave)==3 and pin=='B' and wave[1][1]!=wave[0][1],'unrecognized pulse')
        bit=cell['bit'];group[bit].append(terminal)
    must(set(group)==({0,5,14} if key in ('pipe','pipex','mx5') else {5,14}) and
        all(len(v)==2 for v in group.values()),'unexpected pulse groups')
    bindings,initial=connect(d,corner,design)
    must((baseline/'slice.cir').read_text()==initial,'boundary deck has changed')
    rows=initial.splitlines();links={t:j for j,t in enumerate(sorted(original))}
    vdd=CORNERS[corner][0]
    combos=[z for count in range(1,len(group)+1) for z in combinations(sorted(group,reverse=True),count)]
    for bits in combos:
        slug='no'+'-'.join(map(str,bits))
        if selection and slug not in selection.split(','):continue
        choice=deepcopy(case);changes=choice['events'][corner]['inputs']
        targeted={p for k in bits for p in group[k]}
        altered=list(rows);edits={}
        for terminal in sorted(targeted):
            keyid=links[terminal];node=bindings['nodes'][terminal]
            prefix=f'Vb{keyid} {node} 0 '
            j,= [i for i,s in enumerate(rows) if s.startswith(prefix+'PWL(')]
            altered[j]=prefix+str(original[terminal][0][1]*vdd)
            changes[terminal]=[original[terminal][0]]
            edits[terminal]=dict(index=j+1,source=rows[j],changed=altered[j],original=original[terminal])
        must(sum(a!=b for a,b in zip(rows,altered))==len(targeted),'intervention scope')
        modified=(choice,)+design[1:]
        work=BASE/'alu_pex'/key/slug;out=root/slug
        for path in (work,out):path.mkdir(exist_ok=True,parents=True)
        deck='\n'.join(altered)+'\n';cir=work/'pulse.cir';log=work/'analysis.log';raw=work/'transient.raw'
        if not again:
            print('Transient',key,slug,'only',len(edits),'receiver sources changed',flush=True)
            cir.write_text(deck)
            elapsed=cmd(['ngspice','-n','-b','-r',raw.name,cir.name],work,log.name)
        else:
            must(cir.read_text()==deck and raw.exists(),'stale pulse control')
            f=out/'verified.json';elapsed=load(f).get('elapsed') if f.exists() else None
        must(not re.search(r'^(?:Error|Fatal|doAnalyses|run simulation\(s\) aborted)',log.read_text(),re.I|re.M),'ngspice error')
        time,waves=read_binary(raw,bindings['signals'],bindings['stop'])
        observed=measure(d,corner,modified,bindings,time,waves)
        idx=encode(d,corner,modified,bindings,time,waves,observed,slug)
        for a in (cir,log):shutil.copyfile(a,out/a.name)
        save(out/'readings.json',observed)
        def up(x):return next((t for t,v in x['analog'] if v==1),None)
        delta={}
        for label in ('C1','C6','C15','C16','C31','S31'):
            a=up(old['watched'][label]);b=up(observed['watched'][label])
            if a is not None and b is not None:delta[label]=round(b-a,4)
        save(out/'verified.json',dict(result='PASS',key=key,experiment=slug,seconds=elapsed,
            gds=case['gds'],atlas=case['atlas'],control=auth['trace'],reference=digest(baseline/'slice.cir'),
            trace=digest(idx),samples=len(time),bits=bits,edits=edits,deltaPs=delta,
            raw=digest(raw),files={f:digest(out/f) for f in ['pulse.cir','analysis.log','readings.json']},
            source=digest(Path(__file__)),summary=observed['summary']))
        print('PASS',key,slug,'delta ps',delta,flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('ids',nargs='+',choices=['cpu','pipe']+SYSTEM_IDS+SOC_IDS)
    ap.add_argument('--rescore',action='store_true');ap.add_argument('--only',default='')
    a=ap.parse_args()
    for key in a.ids:trials(key,a.only,a.rescore)
