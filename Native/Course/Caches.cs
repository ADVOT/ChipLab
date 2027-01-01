namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Caches()
    {
        switch(topic.Model)
        {
            case "stride":
            {
                int side=4*(1+Pick("方阵边长",1,"4","8","12","16"));
                bool column=Pick("内层顺序",0,"沿行","沿列")==1;
                int n=1<<I("行数的指数",2,1,4);
                int[] tags=Enumerable.Repeat(-1,n).ToArray();
                int[] resident=Enumerable.Repeat(-1,n).ToArray();
                int hits=0,total=side*side;
                Step("模型",$"{n} 行直接映射，每块 16 B，每元素 4 B","冷启动");
                for(int i=0;i<side;i++){
                    string trace="";
                    for(int j=0;j<side;j++){
                        int word=column?j*side+i:i*side+j;
                        int block=word/4,index=block%n,tag=block/n;
                        bool hit=tag==tags[index];if(hit)hits++;
                        Confirm(hit==(resident[index]==block));
                        resident[index]=block;tags[index]=tag;trace+=hit?"●":"○";
                    }
                    Step((column?"列 ":"行 ")+i,trace,"累计命中 "+hits);
                }
                Step("复核","实心为命中，空心为缺失",total+" 次访问");
                if(!column)Confirm(total-hits==total/4);
                Ask("访问全部元素后发生多少次缺失？",total-hits,"用行主序换算每个元素的实际地址。连续四个字可以共用一块，前提是这块尚未被替换。","次");break;
            }
            case "map":
            {
                uint a=Word("字节地址",0x125b);int bits=I("块偏移位数",4,2,8);
                int wayBits=I("路数的指数",topic.Id=="directmap"?0:topic.Id=="fullmap"?4:2,0,4);
                int ways=1<<wayBits,sel=4-wayBits,sets=1<<sel;
                uint off=a&((1u<<bits)-1),idx=(a>>bits)&(uint)(sets-1),tag=a>>(bits+sel);
                Step("固定 16 行",$"{sets} 组 × {ways} 路，块长 {1<<bits} B",$"{ways} 路比较");
                Step("Tag",Bits(tag,32-sel-bits),H(tag,1));Step("组号",sel==0?"没有组索引字段":Bits(idx,sel),idx);
                Step("块内偏移",Bits(off,bits),off);
                uint alt=unchecked(a+(16u<<bits));
                Step("相隔一个数据容量",H(alt),$"组 {(alt>>bits)%sets}");
                Confirm((((tag*(uint)sets+idx)<<bits)|off)==a&&idx==(a/(1u<<bits))%sets&&idx==(alt>>bits)%sets);
                Ask(topic.Id=="fullmap"?"标记字段的无符号值是多少？":"选中的组号是多少？从 0 开始。",topic.Id=="fullmap"?tag:idx,
                    "把地址先除块长，再把块号除以组数。后一次的商是标记，余数是组号。");break;
            }
            case "block":
            case "lru":
            {
                bool lru=topic.Model=="lru";int set=I("组号",2,0,3);
                int touch=I(lru?"重访的原标记":"第一次字号",0,0,3);
                int offset=I(lru?"块内字号":"第二次字号",1,0,3);
                uint Addr(int tag,int word)=>(uint)(tag*64+set*16+word*4);
                uint[] addresses=lru?[Addr(0,offset),Addr(1,offset),Addr(2,offset),Addr(3,offset),Addr(touch,offset),Addr(4,offset)]:
                    [Addr(0,touch),Addr(0,offset),Addr(0,touch)/16*16+16];
                var requests=addresses.Select(a=>new Request(true,false,a,0)).ToArray();
                var cache=Fresh(Mode.Cache);cache.SetRequests(requests);
                List<LabBeat> beats=[];
                precision="课上 LRU 电路 · 数字逐拍";
                var mrus=Enumerable.Range(0,4).Select(i=>new List<int>()).ToArray();
                int evicted=-1;
                foreach(var a in addresses){
                    int s=(int)(a>>4&3),tag=(int)(a>>6);
                    var list=mrus[s];
                    bool expected=list.Remove(tag);
                    if(!expected&&list.Count==4){evicted=list[0];list.RemoveAt(0);}
                    list.Add(tag);
                    int way=cache.Way;
                    Confirm(cache.Set==s&&cache.Tag==tag&&cache.Hit==expected);
                    var tick=cache.Tick()!;
                    var live=cache.Ways(s).Where(w=>w.Valid).OrderBy(w=>w.Rank).ToArray();
                    Confirm(tick.Hit==expected&&live.Any(w=>w.Index==way&&w.Tag==tag));
                    Confirm(live.Select(w=>w.Tag).SequenceEqual(list));
                    var after=cache.Ways(s);
                    beats.Add(new(tick.Cycle,after.Select(w=>w.Valid?$"T{w.Tag} · {w.Rank}":"—").ToArray(),
                        $"{H(a,3)}   "+(tick.Hit?"命中":"缺失")+$" · 路 {way}",
                        $"地址 {H(a,3)}    组选 {s}    标签 {tag}\n沿后显示各路的标记和秩。秩最高的是刚访问过的路。"));
                    Step($"C{tick.Cycle} · {H(a,3)}",$"组 {s}    标签 {tag}    路 {way}    "+(expected?"命中":"缺失"),
                        string.Join(" → ",live.Select(w=>w.Tag)));
                }
                circuit=new(Mode.Cache,cache.Program,requests,[..beats]);
                Step("读表","T 后为标记，点后为秩。3 为最近使用，0 为最久未用",$"命中 {cache.Hits} / {cache.Total}");
                Confirm(cache.Hits==1&&cache.Total==addresses.Length);
                if(lru)Confirm(evicted==(touch==0?1:0));
                Ask(lru?"装入第五块时，淘汰的旧标记是多少？":"三次读请求中，共命中几次？",lru?evicted:cache.Hits,
                    lru?"先移除刚碰过的块，再把它放至最近端。满组新块挤出队首。":"从冷缓存开始，换字不一定换块。实际读的是对齐字地址。");break;
            }
            case "miss":
            {
                int stride=I("块号步长",4,1,8),n=I("循环块数",3,1,8),times=I("圈数",2,1,4);
                var visited=new HashSet<int>();var full=new List<int>();
                int[] direct=[-1,-1,-1,-1];int[] counts=new int[4];
                Step("模型","都是四行，直接映射与全相联 LRU 同步更新","从空开始");
                for(int t=0;t<times;t++)for(int i=0;i<n;i++){
                    int block=i*stride;bool first=visited.Add(block),hit=direct[block%4]==block,alt=full.Remove(block);
                    int kind=hit?0:first?1:alt?3:2;counts[kind]++;
                    if(full.Count==4)full.RemoveAt(0);full.Add(block);direct[block%4]=block;
                    Step($"块 {block}",$"组 {block%4}    全相联"+(alt?"命中":"缺失"),new[]{"命中","强制","容量","冲突"}[kind]);
                }
                Step("分类",$"强制 {counts[1]}    容量 {counts[2]}    冲突 {counts[3]}","命中 "+counts[0]);
                Confirm(counts.Sum()==n*times&&counts[1]==n&&(n>4||counts[2]==0));
                Ask("按这个分类规则，有多少次冲突缺失？",counts[3],"先看直接映射是否缺失，再看是否首次访问，最后问同容量全相联是否本可命中。","次");break;
            }
            case "policy":
            {
                int choice=Pick("策略",2,"FIFO","LFU","LRU"),again=I("中间重访块",0,0,2),twice=I("后续重访块",1,0,2);
                int[] refs=[0,1,2,again,again,twice,3];var inTime=new Dictionary<int,int>();
                var counts=new int[4];var recent=new int[4];int removed=-1;
                for(int i=0;i<refs.Length;i++){
                    int v=refs[i];
                    if(!inTime.ContainsKey(v)&&inTime.Count==3){
                        removed=inTime.Keys.OrderBy(b=>choice switch{0=>inTime[b],1=>counts[b],_=>recent[b]}).ThenBy(b=>inTime[b]).First();
                        inTime.Remove(removed);
                    }
                    inTime.TryAdd(v,i);counts[v]++;recent[v]=i;
                    Step($"访问 {v}",string.Join("   ",inTime.Keys.Order().Select(b=>$"{b}×{counts[b]}")),removed<0?"—":"淘汰 "+removed);
                }
                int vct=choice==0?0:choice==1?Enumerable.Range(0,3).MinBy(b=>refs.Count(x=>x==b)):
                    new[]{twice,again,2,1,0}.Distinct().Last();
                Confirm(removed==vct);
                Ask("第四种块首次装入三路组时，淘汰的标记是多少？",removed,"中栏按标记显示驻留块与访问次数。FIFO 忽略重访，LFU 平局选入组早的，LRU 看最后一次访问。");break;
            }
            case "capacity":
            {
                int ways=I("路数的指数",2,0,4),dirty=Pick("脏位粒度",2,"无脏位","每块一位","每字一位");
                int rank=Pick("计入每路秩",1,"不计","计入");
                int lines=65536/16,indexBits=12-ways,tag=32-4-indexBits,extra=dirty==2?4:dirty;
                int per=tag+1+extra+rank*ways,total=lines*(128+per);
                Step("几何",$"4096 行   {1<<indexBits} 组    {1<<ways} 路","块长 16 B");
                Step("标记位","32 − 4 − "+indexBits,tag);
                Step("管理位 / 行",$"Tag {tag} ＋ 有效 1 ＋ 脏 {extra} ＋ 秩 {rank*ways}",per);
                Step("管理位 / 组","每路管理位 × 路数",per<<ways);Step("总位数","数据和管理均计入",total);
                Confirm(total==65536*8+(1<<indexBits)*(per<<ways));
                Ask("数据与所选管理开销合计有多少位？",total,"未计 ECC、译码和控制电路。4 路独立秩每路 2 位，其他 LRU 编码可能使用不同位数。","bit");break;
            }
            case "amat":
            {
                int cost=I("命中 / ns",3,1,50),rate=I("缺失率 %",5,0,100),penalty=I("额外等待 / ns",80,1,500);
                int hitTime=(100-rate)*cost,missTime=rate*(cost+penalty);
                Step("命中",$"{100-rate} 次 × {cost} ns",hitTime+" ns");
                Step("缺失",$"{rate} 次 × {cost+penalty} ns",missTime+" ns");
                Step("平均","总耗时 ÷ 100",F((hitTime+missTime)/100d)+" ns");
                Confirm(hitTime+missTime==100*cost+rate*penalty);
                Ask("平均访问时间折合多少皮秒？",10*(hitTime+missTime),"一次缺失先支付命中查询，再支付额外等待。缺失率是百分比，1 ns 等于 1000 ps。","ps");break;
            }
            case "write":
            {
                int back=Pick("写命中",0,"写直达","写回"),allocate=Pick("写缺失",1,"绕写","写分配"),n=I("对块 A 连写",2,1,10);
                bool present=false,dirty=false;int writes=0;
                for(int i=0;i<n;i++){
                    bool hit=present;
                    present|=allocate==1;
                    if(!present||back==0)writes++;else dirty=true;
                    Step("写 A "+(i+1),(hit?"命中":"缺失")+(dirty?" · 置脏":!present?" · 绕写":" · 干净"),"写主存 "+writes);
                }
                if(dirty)writes++;
                Step("读冲突块 B",dirty?"先把 A 写回":"无脏行待写回","共写 "+writes);
                Confirm(writes==(back==1&&allocate==1?1:n));
                Ask("访问完成后，主存收到了多少次写事务？",writes,"只计写事务次数。整块写回与逐字写直达的数据量可能不同。","次");break;
            }
            case "twolevel":
            {
                int ic=I("一级指令缺失率 %",3,0,100),dc=I("一级数据缺失率 %",8,0,100),second=I("二级局部缺失率 %",25,0,100);
                int i=80*ic,d=20*dc;int expected=(i+d)*second;
                Step("指令侧","8000 次访问",i+" 次缺失");Step("数据侧","2000 次访问",d+" 次缺失");
                Step("统一二级",$"接收 {i+d} 次，局部缺失率 {second}%",F(expected/100d)+" 次");
                Confirm(expected==10000*(ic*8+dc*2)*second/1000);
                Ask("按期望值，访问主存的次数向下取整是多少？",expected/100,"这里忽略写回和预取。二级局部缺失率的分母是一级缺失总数。","次");break;
            }
            default:return false;
        }
        return true;
    }
}
