using ChipLab.Engine;
namespace ChipLab.Silicon;

// A second, instruction-at-a-time implementation. It never calls Fabric,
// Synthesis, the desktop ALU or the gate-level decoder. There is no pipeline,
// cache timing or writeback speculation here.
public class InstructionReference
{
    public sealed record Commit(uint Pc,uint Word,uint[] Gpr);
    public sealed record Access(bool Write,uint Virtual,uint Physical,uint Data);
    public sealed record Fault(int Code,uint Pc,uint Return,uint Vector,uint Bad);
    public sealed record Page(uint Hi,uint Lo);
    public List<Commit> Log=[];
    public List<Access> Bus=[];
    public List<Fault> Traps=[];
    public uint[] R=new uint[32],Ram=new uint[1024];
    public uint Pc=0x3000,Status=0xfc01,Ip=0,Service=0,Exc=0,Epc=0,Bad=0,Index=0,Hi=0,Lo=0;
    public uint Cause=>Ip|Exc*4;
    public Page?[] Entries=new Page?[8];
    public int[] Victim=new int[4];
    public int Lookup(uint key){
        int set=(int)((key>>8)&3);
        for(int k=set;k<8;k+=4)
            if(Entries[k] is Page p&&p.Hi>>8==key>>8&&((p.Lo&1)!=0||(p.Hi&255)==(key&255)))return k;
        return -1;
    }
    void Trap(int code,uint pc,uint? bad=null,bool miss=false){
        uint target=code==0?0xbfc00400u:miss&&(Status&2)==0?0x80000000u:0x80000180u;
        if((Status&2)==0)Epc=pc;
        Status|=2;Exc=(uint)code;Pc=target;
        if(bad.HasValue)Bad=bad.Value;
        if(code is 1 or 2 or 3)Hi=(Hi&255)|(Bad&0xffffff00);
        Traps.Add(new(code,pc,Epc,target,Bad));
    }
    public bool Limited{get;private set;}
    public bool Unknown{get;private set;}
    public InstructionReference(Image32 image,MemoryPath memory=MemoryPath.Linked,int limit=600){
        int count=0;
        while(image.Extended&&(Pc&3)!=0||image.Contains(Pc)){
            if(++count>limit){Limited=true;return;}
            if((Pc&3)!=0){Trap(4,Pc,Pc);continue;}
            uint pc=Pc,w=image.Lines[image.Index(Pc)].Word;
            int op=(int)(w>>26),fn=(int)(w&63),a=(int)(w>>21&31),b=(int)(w>>16&31),d=(int)(w>>11&31);
            uint rs=R[a],rt=R[b],va=unchecked(rs+(uint)(short)w);
            if(!image.Extended&&!(w==0||op==0&&fn is 33 or 35 or 8 or 9||
                op is 9 or 13 or 15 or 35 or 43 or 4 or 5 or 2 or 3)){
                Unknown=true;return;
            }
            bool eret=false;Pc+=4;
            if(w==0){}
            else if(op==0&&fn is 32 or 34||op==8){
                long math=(long)(int)rs+(op==8?(short)w:fn==34?-(long)(int)rt:(int)rt);
                if(math<int.MinValue||math>int.MaxValue){Trap(12,pc);continue;}
                R[op==8?b:d]=(uint)math;
            }else if(op==0&&fn is 33 or 35)R[d]=fn==33?rs+rt:rs-rt;
            else if(op==0&&fn is 8 or 9){if(fn==9)R[d]=Pc;Pc=rs;}
            else if(op==0&&fn is 12 or 13){Trap(fn==12?8:9,pc);continue;}
            else if(op==9)R[b]=va;
            else if(op==13)R[b]=rs|(w&65535);
            else if(op==15)R[b]=w<<16;
            else if(op is 35 or 43){
                bool write=op==43;
                if(image.Extended&&va%4!=0){Trap(write?5:4,pc,va);continue;}
                uint pa=va&(memory==MemoryPath.Original?0x7cu:0xffcu);
                if((Status&65536)!=0){
                    int k=Lookup((va&0xffffff00)|(Hi&255));
                    if(k==-1){Trap(write?3:2,pc,va,true);continue;}
                    uint lo=Entries[k]!.Lo;
                    if((lo&2)==0){Trap(write?3:2,pc,va);continue;}
                    if(write&&(lo&4)==0){Trap(1,pc,va);continue;}
                    pa=(lo&0xf00)+(va&255);Victim[k%4]=1-k/4;
                }
                if(write)Ram[pa/4]=rt;else R[b]=Ram[pa/4];
                Bus.Add(new(write,va,pa,Ram[pa/4]));
            }else if(op is 4 or 5){if((rs==rt)==(op==4))Pc=unchecked(Pc+(uint)((short)w*4));}
            else if(op is 2 or 3){if(op==3)R[31]=Pc;Pc=(pc&0xf0000000)|((w&0x3ffffff)<<2);}
            else if(op==16&&a is 0 or 4&&(w&2047)==0&&d is 0 or 2 or 8 or 10 or 12 or 13 or 14 or 15){
                if(a==0)R[b]=d switch{0=>Index,2=>Lo,8=>Bad,10=>Hi,12=>Status,13=>Cause,14=>Epc,_=>0x101};
                else switch(d){
                    case 0:Index=rt&7;break;
                    case 2:Lo=rt&0xf07;break;
                    case 10:Hi=rt;break;
                    case 12:Status=rt&0x1fc03;break;
                    case 14:Epc=rt;break;
                }
            }else if(w==0x42000018){
                Pc=Epc;Status&=~2u;Ip&=~Service;Service=0;eret=true;
            }else if(w==0x42000001){
                var entry=Entries[Index&7];Hi=entry?.Hi??0;Lo=entry?.Lo??0;
            }else if(w==0x42000008){
                int k=Lookup(Hi);Index=k>=0?(uint)k:0x80000000u|((Hi>>8)&3u);
            }else if(w is 0x42000002 or 0x42000006){
                int set=(int)(Hi>>8&3),slot=Entries[set]==null?set:Entries[set+4]==null?set+4:set+4*Victim[set];
                if(w==0x42000002)slot=(int)(Index&7);
                Entries[slot]=new(Hi,Lo);Victim[slot%4]=1-slot/4;
            }else{Trap(10,pc);continue;}
            R[0]=0;Log.Add(new(pc,w,[..R]));
            if(!image.Extended)continue;
            if(Log.Count==image.InterruptAfter)Ip|=image.IrqMask<<10;
            uint ready=Ip&Status&0xfc00;
            if(!eret&&(Status&3)==1&&ready!=0){
                Service=1u<<System.Numerics.BitOperations.Log2(ready);
                Trap(0,Pc);
            }
        }
    }
}
