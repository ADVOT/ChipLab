"""LibreLane 3.1.1 with compact, project-local *reports* for the two full SoCs.
The all-path timing engine, RC extraction, clocks, constraints, corner set,
slack/violator searches and acceptance tests run unchanged. No fabricated
pairwise skew metric. Save latency extrema for the clock-tree audit instead.
"""
from pathlib import Path
from librelane.steps.openroad import MultiCornerSTA, STAMidPNR
from librelane.__main__ import cli
import hashlib, json, os
from librelane.state import State
from librelane.common.types import Path as LLPath

def snapshot(state, path):
    """Preserve immutable outputs on ext4 under versioned hard links.
    Each phase keeps its own subfolder. Resuming cannot change an existing
    linked view. The deliverables collected on Windows are independent copies.
    """
    state.validate()
    root=Path(path)
    root.mkdir(parents=True,exist_ok=True)
    files={}
    def record(key,val,_key,folder,depth):
        if not isinstance(val,LLPath):return
        src=Path(val).resolve(strict=True)
        dest=str(Path(folder).relative_to(root)/src.name)
        if dest in files and files[dest]!=str(src):raise ValueError('snapshot name collision: '+key)
        files[dest]=str(src)
    state._walk(state,root,record)
    data=json.dumps(files,sort_keys=True,indent=2)
    name='views-'+hashlib.sha256(data.encode()).hexdigest()[:16]
    for rel,src in files.items():
        dest=root/name/rel
        dest.parent.mkdir(parents=True,exist_ok=True)
        if dest.exists():
            if not dest.samefile(src):raise ValueError('not the same view: '+str(dest))
        else:os.link(src,dest)
    (root/name/'sources.json').write_text(data+'\n')
    (root/'latest-views.txt').write_text(name+'\n')
    with (root/'metrics.csv').open('w') as f:state.metrics_to_csv(f)
    (root/'metrics.json').write_text(state.metrics.dumps())
    (root/name/'metrics.json').write_text(state.metrics.dumps())

def reports():
    path=Path(MultiCornerSTA.get_script_path(None))
    assert Path(STAMidPNR.get_script_path(None))==path
    original=path.read_text()
    # The default enumerates every reachable set of launch/capture pairs four
    # times, including before CTS. In a single-die memory that set can have
    # more than a billion pairs. This is an auxiliary report only. Keep the
    # actual propagated clock in every setup, hold and recovery/removal check.
    start=original.index('puts "%OL_CREATE_REPORT skew.min.rpt"')
    end=original.index('puts "%OL_CREATE_REPORT ws.min.rpt"',start)
    src=original[:start]+'''# ChipLab modified report: latency spread, not reachable-pair skew
puts "%OL_CREATE_REPORT clock-latency.rpt"
puts "Whole-tree clock insertion delays (latency extrema, NOT pairwise skew)"
report_clock_latency -digits 8
puts "%OL_END_REPORT"

'''+original[end:]
    for line in ['report_checks -sort_by_slack -path_delay '+sense for sense in ['min','max']]:
        raw=next(l for l in src.splitlines() if l.startswith(line))
        assert raw.endswith('-group_path_count 1000')
        src=src.replace(raw,raw.replace('-group_path_count 1000','-group_path_count 64'))
    assert src[src.index('puts "%OL_CREATE_REPORT ws.min.rpt"'):]==original[end:]
    # Correct a header-only typo in the stock 3.1.1 Tcl. The actual query
    # and all calculations stay untouched. Save both script digests.
    typo='if { [get_property $clock is_propagated] } {\n        set is_virtual "yes"'
    if src.count(typo)==1:src=src.replace(typo,typo.replace('set is_virtual','set is_propagated'))
    out=Path.cwd()/'large-corner.tcl'
    out.write_text(src)
    meta={'source':str(path),'original':hashlib.sha256(original.encode()).hexdigest(),
          'replacement':hashlib.sha256(out.read_bytes()).hexdigest(),
          'reports':'64 detailed min/max paths per group, all violators. Clock latency range instead of supplementary pairwise skew.'}
    (out.parent/'sta-edition.json').write_text(json.dumps(meta,indent=2)+'\n')
    MultiCornerSTA.get_script_path=lambda self: str(out)
    STAMidPNR.get_script_path=lambda self: str(out)
if __name__=='__main__':
    State.save_snapshot=snapshot
    if '--extract' in __import__('sys').argv:
        __import__('sys').argv.remove('--extract')
    else:reports()
    cli()
