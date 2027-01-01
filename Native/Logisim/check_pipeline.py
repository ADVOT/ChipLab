"""Rebuild + recheck in a fresh directory. Does not replace a deployed file."""
import argparse
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from xml.etree import ElementTree as ET

HERE=Path(__file__).resolve().parent
NATIVE=HERE.parent
ROOT=NATIVE.parent
MODELS=NATIVE/'Models'
CASES=ROOT/'ASIC'/'benches'/'extended'
RECORD=ROOT/'verification'/'pipeline'
BUILD='362a78c12ad18c203fed868872c4a01cd9c12141379d92e892bbe2c37e627bc2'
DRAWINGS={'wired':'CPU-Pipeline-Wired.circ','blocks':'CPU-Pipeline-Modules.circ','soc':'Pipeline-SoC.circ'}

def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def require(ok,info):
    if not ok:raise ValueError(info)

def native(p):
    # Logisim stores wires and components as sets. Retain all multiplicities,
    # coordinates, labels, attributes, memory contents and appearance layers.
    def serial(e):
        elements=[serial(c)for c in e]
        if e.tag in ('circuit','comp'):elements.sort()
        return e.tag,tuple(sorted(e.items())),(e.text or '').strip(),tuple(elements)
    return serial(ET.parse(p).getroot())

def run_checks(jar,folder):
    require(sha(jar)==BUILD,'Expected the course Logisim 2.7.1 JAR, SHA256 '+BUILD)
    require(not sys.flags.optimize,'Run without -O. Verification assertions must be enabled.')
    print('New run:',folder,flush=True)
    folder.mkdir(parents=True,exist_ok=False)
    classes,src,regen,live=[folder/n for n in ('classes','build','roundtrip','delivered')]
    for p in (classes,src,regen,live):p.mkdir()
    python=[sys.executable,'-B','-X','utf8']
    java=['java','-Djava.awt.headless=true','-Dfile.encoding=UTF-8','-Xmx2400m',
          '-cp',os.pathsep.join(map(str,(classes,jar)))]
    logs={}
    def run(name,cmd,cwd=ROOT):
        print('  '+name,flush=True)
        path=folder/(name+'.log')
        env=dict(os.environ,PYTHONOPTIMIZE='',PYTHONDONTWRITEBYTECODE='1',
                 DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_NOLOGO='1')
        with path.open('xb')as stream:
            result=subprocess.run(list(map(str,cmd)),cwd=cwd,env=env,stdout=stream,stderr=subprocess.STDOUT,
                                  creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        logs[path.name]=sha(path)
        if result.returncode:raise RuntimeError(str(path)+'\n'+path.read_text(encoding='utf8',errors='replace')[-2200:])
    run('compile',['javac','-encoding','UTF-8','-classpath',jar,'-d',classes,
           *(HERE/(n+'.java')for n in ('Extract','NativeSave','Reference','CircuitVectors','SelectorChecks','SocChecks'))])
    run('wired-build',python+[HERE/'build_pipeline.py','--out',src])
    run('modules-build',python+[HERE/'pipeline_modules.py',src])
    run('soc-build',python+[HERE/'system_machine.py',src])
    # Use release files for EVERY execution, including the original oracle.
    # Generated candidates are saved separately and compared after re-open.
    run('reference',java+['Reference',MODELS/'CPU-Pipeline.circ',HERE/'cpu.vec',live/'pipe.trace.gz'])
    require(sha(live/'pipe.trace.gz')==sha(NATIVE/'Checks'/'pipe.trace.gz'),'course input reference drift')
    record={}
    for stem,name in DRAWINGS.items():
        path=live/name
        shutil.copyfile(MODELS/name,path)
        source=src/('Wired-source.circ' if stem=='wired' else name)
        run(stem+'-save',java+['NativeSave',source,regen/name,'Pipeline-SoC' if stem=='soc' else 'Pipeline'])
        require(native(regen/name)==native(path),'regenerated circuit differs from release '+name)
        run(stem+'-extract',java+['com.cburch.logisim.circuit.Extract',path,live,stem,'top'])
        run(stem+'-vectors',java+['com.cburch.logisim.circuit.CircuitVectors',live,stem,name])
        for suffix in ('.json','.vectors.gz'):
            file=stem+suffix
            require(sha(live/file)==sha(MODELS/file),'topology or drawing drift '+file)
        if stem!='soc':
            run(stem+'-reference',java+['Reference',path,HERE/'cpu.vec',live/(stem+'.trace.gz')])
        record[stem]=dict(source=sha(path),normalizedRoundtrip=True,byteIdentical=sha(path)==sha(regen/name),
                          topology=sha(live/(stem+'.json')),vectors=sha(live/(stem+'.vectors.gz')))
    shutil.copyfile(src/'blocks.spec.json',live/'blocks.spec.json')
    run('wired-audit',python+[HERE/'verify_wired.py',live,'--placement',src/'placement.json','--before',live/'pipe.trace.gz'])
    run('modules-audit',python+[HERE/'verify_modules.py',live,'--old',live/'pipe.trace.gz'])
    run('selectors',java+['SelectorChecks',live/DRAWINGS['blocks']])
    for tag,which in [('boot',2),('soc',-1)]:
        run(tag+'-native',java+['com.cburch.logisim.std.memory.SocChecks',live/DRAWINGS['soc'],CASES,folder/tag,which])
    run('soc-audit',python+[HERE/'verify_soc.py',src,live,folder/'soc',folder/'boot'])
    for stem in DRAWINGS:
        file=stem+'.binding.json'
        require(sha(live/file)==sha(MODELS/file),'port / backtrace index differs: '+file)
        record[stem]['binding']=sha(live/file)
    run('checks-build',['dotnet','build','Checks/ChipLab.Checks.csproj','-c','Release','--nologo','-v','quiet'],NATIVE)
    run('gate-comparison',['dotnet','Checks/bin/Release/net10.0/ChipLab.Checks.dll','wired',live],NATIVE)
    for file,base in [('electrical.json','basic'),('wired.reference.json','basic'),('wired.audit.json','basic'),
                      ('module-check.json','modules'),('soc.audit.json','system')]:
        got=json.loads((live/file).read_bytes())
        saved=json.loads((RECORD/base/file).read_bytes())
        # The provenance digest includes the writer's XML ordering. The
        # regenerated XML and all physical pins have been checked above.
        if file=='soc.audit.json':
            got.pop('provenance');saved.pop('provenance')
        require(got==saved,'verification differs from saved '+file)
    for p in (folder/'soc').glob('*.tsv'):
        require(sha(p)==sha(RECORD/'system'/p.name),'mismatch '+p.name)
    for p in src.glob('program-*.hex'):
        require(sha(p)==sha(RECORD/'system'/'rom'/p.name),'ROM drift '+p.name)
    data=dict(status='PASS',jar=BUILD,drawings=record,logs=logs,
       results={p.name:sha(p)for p in live.glob('*.json')},
       sources={p.name:sha(p)for p in HERE.iterdir()if p.suffix in ('.java','.py','.cs','.vec')})
    (folder/'pipeline-check.json').write_text(json.dumps(data,indent=2)+'\n',encoding='utf8')
    print('PASS  Logisim 2.7.1  ·  13 programs / 336 clocks per drawing, 44 programs / 1587 SoC clocks')
    print('      ',folder/'pipeline-check.json')

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--jar',type=Path,default=os.environ.get('CHIPLAB_LOGISIM'))
    parser.add_argument('--out',type=Path,default=RECORD/'work'/('check-'+datetime.now().strftime('%Y%m%d-%H%M%S-%f')))
    args=parser.parse_args()
    if not args.jar:parser.error('set CHIPLAB_LOGISIM or supply --jar <logisim-2.7.1.jar>')
    run_checks(args.jar.resolve(strict=True),args.out.resolve())
