namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool VirtualMemory()
    {
        switch(topic.Model)
        {
            case "magnetic":
            {
                int data=I("数据字节",0x59,0,255,true),mode=Pick("记录约定",0,"NRZ 电平","遇 1 翻转"),prev=Bit("初始方向",0),changes=0,back=0;
                for(int i=7;i>=0;i--){
                    int b=data>>i&1,next=mode==0?b:prev^b;
                    int diff=prev^next;changes+=diff;back=2*back+(mode==0?next:diff);
                    Step("输入 "+b,$"方向 {prev} → {next}",diff==1?"翻转":"保持");prev=next;
                }
                Confirm(back==data);
                Ask("连同初始方向到首个记录位的变化，方向翻转几次？",changes,"位值与方向是否相同取决于编码规则。逆向检查已逐位还原原始数据。","次");break;
            }
            case "disk":
            {
                int n=I("可用面数",10,1,32),t=I("每面磁道",204,1,20000),s=I("每道扇区",32,1,2048);
                long track=s*512L,cylinder=track*n;
                Step("磁道",$"{s} × 512 B",track+" B");
                Step("柱面",$"{track} × {n}",cylinder+" B");
                Step("全盘",$"{cylinder} × {t}",cylinder*t+" B");
                Confirm(cylinder*t==512L*n*t*s);
                Ask("按等扇区假设，不计格式化开销的总容量是多少字节？",cylinder*t,"可用面数已经排除不可记录的表面。柱面数量按每个面的磁道数计。","B");break;
            }
            case "rotation":
            {
                int rpm=I("转速 RPM",7200,100,30000),seek=I("寻道 / μs",4500,0,20000),tx=I("传输 / μs",500,0,20000);
                double rotate=30000000d/rpm,mean=seek+tx+rotate;
                Step("一整转",$"60,000,000 ÷ {rpm}",F(rotate*2)+" μs");
                Step("平均等待","假设随机相位，取半转",F(rotate)+" μs");
                Step("顺次相加",$"{seek} ＋ 等待 ＋ {tx}",F(mean)+" μs");
                Confirm((long)mean==seek+tx+30000000/rpm);
                Ask("平均总时间以微秒计，向下取整是多少？",(long)mean,"忽略排队与控制器延迟。转速是每分钟转数，先把一分钟换为微秒。","μs");break;
            }
            case "flash":
            {
                int move=I("搬移有效页",12,0,128),host=I("主机新增页",4,1,128),page=I("每页 KiB",4,1,64);
                Step("主机请求",$"{host} × {page} KiB",host*page+" KiB");
                Step("回收搬移",$"{move} × {page} KiB",move*page+" KiB");
                Step("写放大",$"({host} ＋ {move}) ÷ {host}",F((double)(host+move)/host));
                Confirm(host*page+move*page==(move+host)*page);
                Ask("内部实际写入量是多少 KiB？",(move+host)*page,"搬移的是有效数据，不能随旧块一起擦掉。只统计写入字节，不把擦除动作当作主机写事务。","KiB");break;
            }
            case "raid":
            {
                int n=I("盘对数",3,2,12)*2,size=I("每盘容量 GiB",128,1,10000),kind=Pick("组织",2,"条带 RAID 0","两两镜像","单校验");
                int data=kind switch{0=>n,1=>n/2,_=>n-1};
                Step("原始容量",$"{n} 盘 × {size} GiB",n*size+" GiB");
                Step("冗余",$"占 {n-data} 个盘当量",size*(n-data)+" GiB");
                int parity=0,remain=0;
                for(int i=1;i<n;i++){int value=(37*i)&255;parity^=value;if(i!=1)remain^=value;}
                Step("独立校验例",$"{n-1} 字节数据的异或校验 {H(parity,2)}","丢失第 1 字节");
                Step("恢复","其余数据异或校验",H(remain^parity,2));
                Confirm((remain^parity)==37&&data*size+(n-data)*size==n*size);
                Ask("选择的组织方式有效数据容量是多少 GiB？",size*data,"镜像以独立盘对计，单校验例假设只丢失一块且位置已知。","GiB");break;
            }
            case "allocate":
            {
                int a=I("洞 A / 页",3,1,32),b=I("洞 B / 页",4,1,32),bytes=I("申请字节",20000,1,262144);
                long n=Ceil(bytes,4096),slack=n*4096-bytes;
                Step("连续方案",$"最大洞 {Math.Max(a,b)} 页",n<=Math.Max(a,b)?"够用":"放不下");
                Step("分页方案",$"可用 {a+b} 页，需要 {n} 页",n<=a+b?"够用":"放不下");
                Step("末页碎片","假设分配成功，保留量减实际申请",slack+" B");
                Confirm(slack>=0&&slack<4096&&n*4096>=bytes);
                Ask("向上取整为 4 KiB 的整页后，有多少字节未使用？",slack,"字节申请转换为页时向上取整。即使这次内存不足，也能求所需的末页碎片。","B");break;
            }
            case "page":
            {
                long va=Param("虚拟地址",0x12345678,0,(1L<<36)-1,null,true);
                int bits=I("页内偏移位数",12,8,20),frame=I("物理页框号",3,0,65535,true);
                long vpn=va>>bits,off=va&((1L<<bits)-1),pa=((long)frame<<bits)|off;
                Step("虚拟地址",$"VPN {H(vpn,1)}    页长 {1<<bits} B",H(va));
                Step("偏移不变",Bits(off,bits),H(off,1));Step("物理地址",$"页框 {H(frame,1)} 左移 {bits} 位再拼接",H(pa));
                Confirm((va%(1<<bits))==pa%(1<<bits)&&(pa>>bits)==frame);
                Ask("只对当前这条映射，物理地址是多少？",pa,"例如 16 KiB 页有 14 位页内偏移，不会因物理地址宽度变化而改变。");break;
            }
            case "pte":
            {
                int bits=I("虚拟地址位数",31,28,36),p=I("页内位数",12,10,14),count=I("已分配二级表数",5,1,256);
                long all=1L<<(bits-p),per=(1L<<p)/4,top=Ceil(all,per),used=Math.Min(top,count);
                long bytes=top*4+used*(1L<<p);
                Step("单级页表",$"{all} 项 × 4 B",all*4+" B");
                Step("每张二级表",$"页长 {1<<p} B ÷ 4 B",per+" 项");
                Step("目录","每个目录项指向一张表",top+" 项");
                Step("实际二级表","超过可用目录项时取上限 "+top,used+" 张");
                Step("两级开销","目录按条目计，二级表按整页计",bytes+" B");
                Confirm(per*top>=all&&(top-1)*per<all&&bytes==4*(top+per*used));
                Ask("按这个模型，两级页表共占多少字节？",bytes,"假定目录内所有表项连续紧凑存放，允许目录跨页，不额外向上取整目录。","B");break;
            }
            case "tlb":
            {
                int frame=I("物理页框",3,0,15),word=I("页内字号",1,0,63),data=I("写入值",42,1,255);
                int addr=0x1200+word*4,physical=frame*256+word*4,lo=frame*256+7;
                string source=Asm.SystemDemos[1].Source.Replace("0x1204",H(addr,4)).Replace("0x0307",H(lo,4)).Replace("li $t1, 42","li $t1, "+data);
                var c=Execute(Mode.Single,source,true,72);
                Step("BadVAddr","缺失时保存",H(c.F.Gpr(26)));
                Step("实际写入",$"页框 {frame}    偏移 {word*4} B",H(physical,3));
                Confirm(c.History.Count(t=>t.SystemEvent is {Exception:true,Code:3})==1&&c.F.Gpr(26)==addr);
                Confirm(c.F.RamWord((uint)physical)==data&&c.F.Gpr(2)==data&&c.F.Gpr(18)==lo);
                Ask("tlbwr 填表并重试后，写到哪个物理字节地址？",physical,"本项目扩展数据通路的页长固定为 256 B，EntryLo 低三位给 D、V、G，页框从第 8 位开始。");break;
            }
            case "hits":
            {
                int tlb=Bit("TLB 命中",0),present=Bit("页已驻留",1),cache=Bit("Cache 命中",1);
                bool valid=present==1||tlb+cache==0;
                Step("前提","物理标记、映射一致、单级常驻页表，页表直接查主存","不计缺页服务");
                Step("翻译",tlb==1?"查快表即得映射":"须读一次页表",present==1?"驻留":tlb==1?"状态矛盾":"需要缺页服务");
                Step("数据",present==0?"本次不能查询物理块":cache==1?"命中":"读主存",valid?"可发生":"不可能");
                int accesses=valid?1-tlb+(present==1?1-cache:0):-1;
                Confirm((accesses<0)==(!valid)&&(present==0||accesses==2-tlb-cache));
                Ask("页表与数据总共访问主存几次？组合不可能时填 −1。",accesses,"TLB 未命中也可能页表有效。页面不在内存时，Cache 命中指的是本次数据查询，因而不成立。");break;
            }
            case "pagefault":
            {
                int victim=Pick("页框",2,"有空闲","干净牺牲页","脏牺牲页"),legal=Pick("访问",1,"非法","合法");
                int reads=0,writes=0;
                Step("页故障","先检查地址与权限",legal==0?"终止访问":"继续");
                if(legal==1){
                    Step("分配",victim==0?"取空闲页框":"撤销旧映射并失效旧 TLB 项","有可用页框");
                    if(victim==2)Step("写回","保存旧页内容",++writes+" 页");
                    Step("调入","从外存读目标页",++reads+" 页");
                    Step("重试","更新映射后重新执行","返回原指令");
                }
                Step("合计",$"读 {reads}    写 {writes}",reads+writes+" 次");
                Confirm(reads+writes==legal*(1+B(victim==2)));
                Ask("假设目标页保存在外存，数据页读写总数是多少？",reads+writes,"这是操作系统处理流程示例，未模拟实际内核或磁盘。非法访问不做数据页调入。","次");break;
            }
            case "effective":
            {
                long miss=I("TLB 缺失率 %",4,1,100),faults=I("缺页 / 百万次",3,0,10000),service=I("额外服务 / μs",8000,1,100000);
                const long count=1000000,lookup=2,mem=80;
                long walk=miss*10000,total=count*(lookup+mem)+walk*mem+faults*service*1000;
                Step("基本成本","每次 2 ns 查询和最终一次 80 ns 数据读取",count*(lookup+mem)+" ns");
                Step("页表成本",$"{walk} 次未命中，各多读 1 次页表",walk*mem+" ns");
                Step("缺页额外成本",$"{faults} 次，含服务、重试等额外代价",faults*service*1000+" ns");
                Step("期望","总耗时除以一百万",F(total/(double)count)+" ns");
                Confirm(faults<=walk&&total/1000==82000+800*miss+faults*service);
                Ask("平均每次耗时折算为多少皮秒？",total/1000,"每次访问都完成一次数据读取，缺页额外代价包含服务期间其余开销，不再另加磁盘等待。","ps");break;
            }
            default:return Extensions();
        }
        return true;
    }
}
