"""Bind authored exercises to original course files, without shipping slides.
The PPTX display order is in p:sldIdLst, not in slide part numbers.
The two PDFs use physical file page numbers (several frames per page).
"""
from pathlib import Path
import argparse,csv,hashlib,json,posixpath,re,sys,zipfile
import xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[1]
BOOK=ROOT/'Native/Course'
ASSETS=ROOT/'Native/Evidence'
REPORT=ROOT/'verification'
LECTURES={
    '00':('00','课程准备'), '01':('01','从程序到硬件'), '02':('02','数制与逻辑代数'),
    '03':('03','数字逻辑'), '04':('04','指令系统与汇编'), '05-1':('05-1','单周期处理器'),
    '05-2':('05-2','多周期与流水线'), '05-3':('05-3','中断与异常'), '06':('06','主存储器'),
    '07':('07','高速缓存'), '08':('08','虚拟存储'), 'P1':('第一讲','概述 · 预习'),
    'P2':('第二讲','组合逻辑与 Verilog · 预习'), 'LAB':('计算机硬件基础-实验介绍','实验介绍')}
DEFAULT=Path.home()/'Desktop/大二上/计组/课件'
def digest(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def read_deck(p):
    if p.suffix.lower()=='.pdf':
        import pymupdf
        with pymupdf.open(p) as doc:
            return [' '.join(page.get_text().split()) for page in doc]
    with zipfile.ZipFile(p) as z:
        tree=lambda part: ET.fromstring(z.read(part))
        targets={e.attrib['Id']:e.attrib['Target'] for e in tree('ppt/_rels/presentation.xml.rels')}
        keys=[x.attrib['{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id']
              for x in tree('ppt/presentation.xml').find('{*}sldIdLst')]
        parts=[posixpath.normpath(posixpath.join('ppt',targets[k])).lstrip('/') for k in keys]
        if len(set(parts))!=len(parts):raise ValueError('unexpected slide ordering '+p.name)
        return [' '.join(''.join(e.itertext()).strip() for e in tree(q).iterfind('.//{*}t')) for q in parts]
def read_all(folder=DEFAULT):
    documents=[];pages={};remaining=set(p for p in folder.iterdir()
        if p.suffix.lower() in ('.pdf','.pptx') and not p.name.startswith('~$'))
    for code,(prefix,name) in LECTURES.items():
        found=[p for p in remaining if p.name.startswith(prefix)]
        if len(found)!=1:raise ValueError((code,'no unique deck',found))
        path=found[0];remaining.remove(path)
        slides=read_deck(path)
        pages[code]=slides
        documents.append(dict(code=code,title=name,file=path.name,pages=len(slides),sha256=digest(path)))
    if remaining:raise ValueError('unmapped material '+str(remaining))
    return documents,pages
def page_range(s):
    r=list(map(int,s.split('-')))
    if len(r) not in (1,2) or r[0]>r[-1]:raise ValueError(s)
    return list(range(r[0],r[-1]+1))
def ranges(s):
    result=[]
    for ref in s.split():
        code,items=ref.split('/')
        for scope in items.split(','):
            p=page_range(scope);result.append(dict(code=code,start=p[0],end=p[-1]))
    return result
def compact(nums):
    if not nums:return '—'
    result=[];s=p=min(nums)
    for q in sorted(set(nums))[1:]:
        if p+1!=q:result.append(str(s) if p==s else f'{s}–{p}');s=q
        p=q
    result.append(str(s) if p==s else f'{s}–{p}')
    return ', '.join(result)
def build(folder,inspect=False):
    decks,slides=read_all(folder)
    if inspect:
        for q in decks:print(q['code'],q['pages'],q['file'])
        print(sum(map(len,slides.values())),'physical pages')
        return
    topics=[];notes=[];owners={(code,i+1):[] for code,pages in slides.items() for i in range(len(pages))}
    seen=set();manifest={}
    for table in sorted(BOOK.glob('*.txt')):
        manifest[table.name]=digest(table)
        for n,text in enumerate(table.read_text('utf-8-sig').splitlines(),1):
            if not text.strip() or text.startswith('#'):continue
            try:
                parts=[x.strip() for x in text.split('|')]
                if not all(parts):raise ValueError('empty column')
                if parts[0]=='-':
                    _,ref,why=parts
                    owner='@'+why
                    notes.append(dict(refs=ranges(ref),reason=why,source=ref))
                else:
                    ident,ref,title,model,jump,idea,trial,verify=parts
                    if not re.fullmatch('[a-z][a-z0-9_-]*',ident) or ident in seen:raise ValueError('bad id '+ident)
                    seen.add(ident);owner=ident
                    if min(len(idea),len(trial),len(verify))<9:raise ValueError('missing teaching detail')
                    topics.append(dict(id=ident,refs=ranges(ref),title=title,model=model,jump=jump,
                            idea=idea,trial=trial,verify=verify,source=ref))
                for r in ranges(ref):
                    for i in range(r['start'],r['end']+1):
                        s=owners[r['code'],i]
                        if owner in s or (s and (s[0].startswith('@') or owner.startswith('@'))):raise ValueError((r,i,s,owner))
                        s.append(owner)
            except Exception as x:raise ValueError(f'{table.name} line {n} {text[:50]}') from x
    unclaimed=[k for k,v in owners.items() if not v]
    if unclaimed:raise ValueError(f'{len(unclaimed)} unmatched: {unclaimed[:30]}')
    report=['# ChipLab · 课程知识点覆盖矩阵','',
        '在桌面版按 Ctrl+K 打开课程实验。可搜标题、页码、知识点编号和验证方法。PPTX 按放映顺序计数，PDF 按物理页计数。一个知识点可以跨多页，一页也可能涉及多个知识点。','',
        '按知识点编写的讲解与变式实验用于复习。页面已建立索引不代表已经复刻课件的全部图示、例题或实验。课程准备、目录、实验管理及作业安排单列。能跳转到版图的条目另有硬件入口，数学模型不计作门级验证。','',
        '| 来源 | 文件 | 总页数 | 关联知识点的页数 | 导览等页数 | 实验条目 |','|---|---|---:|---:|---:|---:|']
    indexes={}
    for q in decks:
        k=q['code'];idx={i+1:owners[k,i+1] for i in range(q['pages'])}
        indexes[k]=idx
        q['content']=sum(not v[0].startswith('@') for v in idx.values())
        q['topics']=len({t for a in idx.values() for t in a if not t.startswith('@')})
        report.append(f"| {k} | {q['file']} | {q['pages']} | {q['content']} | {q['pages']-q['content']} | {q['topics']} |")
    total=len(owners);content=sum(q['content'] for q in decks)
    report+=['',f"共 {len(decks)} 份、{total} 页。{content} 页关联 {len(topics)} 条知识点，另有 {total-content} 页单独说明。实验实现复用 {len(set(t['model'] for t in topics))} 种计算模型。",'']
    for q in decks:
        code=q['code']
        report+=['',f"## {code}　{q['title']}",'',f"文件指纹 SHA-256　`{q['sha256']}`",'',
            '| 页 | 知识点与编号 | 讲解 | 动手试 | 验证方法 |','|---|---|---|---|---|']
        for t in topics:
            p=[i for i,a in indexes[code].items() if t['id'] in a]
            if p:report.append(f"| {compact(p)} | **{t['title']}** · {t['id']} | {t['idea']} | {t['trial']} | {t['verify']} |")
        for item in notes:
            p=[i for i,a in indexes[code].items() if '@'+item['reason'] in a and any(r['code']==code and r['start']<=i<=r['end'] for r in item['refs'])]
            if p:report.append(f"| {compact(p)} | 导览 | {item['reason']} | — | — |")
    bundle=dict(schema=1,decks=decks,topics=topics,notes=notes,pages=total,content=content,manifest=manifest,builder=digest(Path(__file__)))
    (ASSETS/'course.json').write_text(json.dumps(bundle,ensure_ascii=False,separators=(',',':'))+'\n','utf-8')
    (REPORT/'课程知识点覆盖矩阵.md').write_text('\n'.join(report)+'\n','utf-8')
    with (REPORT/'课程逐页索引.csv').open('w',encoding='utf-8-sig',newline='') as f:
        out=csv.writer(f);out.writerow(['来源','文件名','页','知识点编号或说明','课件指纹'])
        for d in decks:
            for p,v in indexes[d['code']].items():out.writerow([d['code'],d['file'],p,' · '.join(x.removeprefix('@') for x in v),d['sha256']])
    print('Course index',len(decks),'decks',len(owners),'pages',content,'instructional',len(topics),'topics')
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--source',type=Path,default=DEFAULT)
    ap.add_argument('--inspect',action='store_true')
    args=ap.parse_args();build(args.source,args.inspect)
