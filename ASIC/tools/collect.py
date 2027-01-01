"""Collect the exact physical views and reports used by the native microscope."""
from deep_lvs import *
import re, math, gzip

def collect(d):
    main=physical_path(d)
    ext=d.root/'runs'/(d.root/'extracted').read_text().strip()
    s=load(state_for(main))
    e=load(state_for(ext,'checker-lvs'))
    cfg=load(ext/'resolved.json')
    if cfg['MAGIC_EXT_USE_GDS'] is not True or cfg['MAGIC_EXT_ABSTRACT'] or cfg.get('MAGIC_EXT_ABSTRACT_CELLS'):
        raise RuntimeError('transistor extraction not enabled')
    if not load(main/'resolved.json')['MAGIC_DRC_USE_GDS']:raise RuntimeError('expected GDS DRC')
    if any(digest(e[x])!=digest(s[x]) for x in ['gds','def','pnl','nl']):raise ValueError('deep run used different layout views')
    if digest(d.root/'mapped.v')!=load(d.out/'synthesis.json')['verilog']:raise ValueError('synthesis changed')
    metrics=s['metrics'];deep=e['metrics']
    if not (main/'final/metrics.json').is_file():raise ValueError('incomplete flow')
    dest=d.out/'reports';dest.mkdir(exist_ok=True)
    (d.out/'timing').mkdir(exist_ok=True)
    hashes={}
    def keep(path,name=None,compress=False):
        p=Path(path)
        if name is None:name=p.name
        if compress:
            name+='.gz'
            with p.open('rb') as fin,(d.out/name).open('wb') as fout,gzip.GzipFile(fileobj=fout,filename='',mode='wb',mtime=0,compresslevel=3) as out:
                shutil.copyfileobj(fin,out,length=524288)
        else:d.stash(p,name)
        hashes[name]=digest(d.out/name)
    sources={}
    def report(run,selector,name):
        step,relative=selector.removeprefix('*-').split('/',1)
        attempt=state_for(run,step).parent
        sources[name]=str((attempt/relative).relative_to(run.parent))
        keep(attempt/relative,'reports/'+name)
    for key in ('def','gds','lef','pnl','render','mag_gds','nl','sdc'):keep(s[key])
    keep(e['spice']);keep(s['spice'],d.name+'.abstract.spice')
    # Keep the original physical netlist as well. Only remove electrically empty
    # one-line fill/tap/decap instances in the digital-only Icarus/SAT view.
    net=Path(s['nl']).read_text()
    digital,skip=re.subn(r'(?m)^[ \t]*sky130_fd_sc_hd__(?:fill|tapvpwrvgnd|decap)_\d+\s+\S+\s*\(\s*\)\s*;[ \t]*\n','',net)
    (d.out/'routed.v').write_text(digital)
    hashes['routed.v']=digest(d.out/'routed.v')
    common=['flow__errors__count','design__xor_difference__count','route__drc_errors','magic__drc_error__count',
        'klayout__drc_error__count','magic__illegal_overlap__count','route__antenna_violation__count',
        'design__critical_disconnected_pin__count','design__power_grid_violation__count',
        'timing__setup_vio__count','timing__hold_vio__count','design__max_slew_violation__count',
        'design__max_cap_violation__count','design__max_fanout_violation__count']
    lvs=['design__lvs_'+i+'__count' for i in ['error','device_difference','net_difference','unmatched_device',
        'unmatched_net','unmatched_pin','property_fail']]
    checks={name:metrics[name] for name in common+lvs}
    checks.update({'gds_'+k:deep[k] for k in lvs+['magic__illegal_overlap__count']})
    for run,prefix in [(main,'abstract'),(ext,'transistor')]:
        for kind in ('rpt','json'):report(run,'*-netgen-lvs/reports/lvs.netgen.'+kind,'lvs-'+prefix+'.'+kind)
        text=(dest/('lvs-'+prefix+'.rpt')).read_text()
        if 'Final result: Circuits match' not in text:raise RuntimeError(prefix+' LVS result ambiguous')
        if run==ext and ('The following subcircuits were treated as black boxes' in text or
                        re.search(r'(?im)^.*sky130_fd_sc_hd__.*are black boxes',text)):
            raise RuntimeError('Netgen did not examine every master')
    if re.search('Black-box entry',Path(e['spice']).read_text(),re.I):raise RuntimeError('abstract subcircuits')
    sta=state_for(main,'openroad-stapostpnr').parent
    keep(sta/'summary.rpt','reports/sta-9.rpt')
    keep(main/'resolved.json','reports/resolved.json')
    keep(main/'final/metrics.json','reports/metrics.json')
    keep(main/'warning.log','reports/warning.log',True)
    keep(main/'flow.log','reports/flow.log',True)
    keep(ext/'flow.log','reports/transistor-extraction.log',True)
    for selector,name in [
        ('*-magic-drc/reports/drc.magic.rpt','drc.magic.rpt'),
        ('*-magic-drc/reports/drc.magic.lyrdb','drc.magic.lyrdb'),
        ('*-klayout-drc/reports/drc.klayout.lyrdb','drc.klayout.lyrdb'),
        ('*-klayout-xor/xor.xml','xor.xml'),
        ('*-misc-reportmanufacturability/manufacturability.rpt','manufacturability.rpt')]:
        report(main,selector,name)
    if d.key in SOC_IDS:
        keep(d.root/'large-corner.tcl','reports/large-corner.tcl')
        keep(d.root/'sta-edition.json','reports/sta-edition.json')
    times={}
    def raw(n):
        val=metrics[n]
        if not math.isfinite(val):raise ValueError('non-finite '+n)
        return round(val,7)
    for rc in ['min','nom','max']:
        keep(s['spef'][rc+'_*'],'timing/'+rc+'.spef',True)
        for pvt in ['tt_025C_1v80','ss_100C_1v60','ff_n40C_1v95']:
            c=rc+'_'+pvt
            keep(s['sdf'][c],'timing/'+c+'.sdf',True)
            t=times[c]={}
            for check in ('setup','hold'):
                for kind,metric in [('Slack','__ws'),('Tns','__tns'),('Violations','_vio__count')]:
                    t[check+kind]=raw('timing__'+check+metric+'__corner:'+c)
            for what in ['max_slew','max_cap','max_fanout']:
                t[what]=raw('design__'+what+'_violation__count__corner:'+c)
            if d.key in SOC_IDS:
                keep(sta/c/'clock-latency.rpt','reports/'+c+'.clock-latency.rpt',True)
            for file in ['checks.rpt','max.rpt','min.rpt','power.rpt','violator_list.rpt','sta.log']:
                keep(sta/c/file,'reports/'+c+'.'+file,True)
    ok=all(v==0 for v in checks.values()) and all(t['holdSlack']>=0 and t['setupSlack']>=0 and
        not any(v for k,v in t.items() if not k.endswith('Slack')) for t in times.values())
    info=dict(top=d.name,physical=main.name,extraction=ext.name,period=cfg['CLOCK_PERIOD'],
        widthArea=raw('design__die__area'),logicArea=raw('design__instance__area__stdcell'),
        wireLength=raw('route__wirelength'),openPins=raw('design__disconnected_pin__count'),checks=checks,
        results='PASS' if ok else 'REVIEW',timing=times,setup=raw('timing__setup__ws'),hold=raw('timing__hold__ws'),
        blackBoxLvs='cell boundaries',gdsLvs='transistors',emptyDigitalInstancesExcluded=skip,
        sdc=digest(d.root/'course.sdc'),synthesis=digest(d.root/'mapped.v'),gds=digest(s['gds']),
        inputs=digest(d.rtl),hashes=hashes,reportSources=sources)
    save(d.out/'physical.json',info)
    print(d.key,info['results'],'setup/hold ns',info['setup'],info['hold'],'9 corners',
          {k:v for k,v in checks.items() if v},'excluded empty cells',skip,flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('designs',nargs='*')
    for k in parser.parse_args().designs or IDS:collect(Design(k))
