namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Provenance of a word, not a route across placement boundaries. Rebuild
    // from the current machine and its accepted receipts. There is no "last
    // value" cache to accidentally pair across a flush, rewind or new program.
    sealed record LoadWord(int Token,uint Pc,uint Ir,int ReadCycle,uint Address,uint Word,
        int Register,int Lane,string Bus,bool Split,int WriteCycle=0,bool Sampled=false)
    {
        public uint Bit=>(Word>>Lane)&1;
        public string Destination=>Asm.R(Register)+"["+Lane+"]";
        public string Physical=>"R"+Register+"["+Lane+"]";
        public string Contact=>Bus+"["+Lane+"]";
        public string Key=>$"#{Token}    {Word}    {Contact}={Bit}";
        public string Scope=>Split?"分片接口":Bus=="OutData"?"片内总线":"原 DM";
    }
    static bool SameLoad(Slot a,Slot b)=>a.Valid&&a.InProgram&&b.Valid&&b.InProgram&&
        a.Token>0&&a.Token==b.Token&&a.Pc==b.Pc&&a.Ir==b.Ir&&a.Extended==b.Extended&&a.Ir>>26==35;
    LoadWord? ReadWord(Slot op,int cycle,Request request,uint data,bool accepted,int lane){
        if(!accepted||!request.Reading||request.Writing||!SameLoad(op,op)||op.Stage!=3||lane is <0 or >31)return null;
        int reg=(int)(op.Ir>>16)&31;
        if(reg==0)return null;
        bool split=C.Linked&&!FullChip;
        return new(op.Token,op.Pc,op.Ir,cycle,request.Address,data,reg,lane,
            split?"rd_data":C.Linked?"OutData":"DM.Data",split);
    }
    LoadWord? PendingRead(CycleFacts x,int lane)=>ReadWord(x.Issue,x.Cycle,x.Memory,C.CurrentData,
        x.Load&&x.Ready&&x.RequestValid&&!x.Flow.BusHold&&!x.Flow.Exception,lane);
    LoadWord? RecordedRead(Tick e,int lane)=>ReadWord(e.Slots[3],e.Cycle,e.Mem,e.Value,
        e.HasMemory&&!e.Decision.BusHold&&!e.Decision.Exception&&
        (e.SystemEvent is null or {Accepted:true,Valid:true,Ready:true,Held:false}),lane);
    LoadWord? ProvenRead(Slot op,int cycle,int reg,uint data,int lane,LoadWord? read,bool sampled){
        if(op.Stage!=4||!SameLoad(op,op))return null;
        if(C.Piped){
            // Walk back only through actual holds of this very WB slot. A
            // same-PC iteration, coincident data, or adjacent store is no match.
            for(int at=cycle-1;at>0;at--){
                if(at>C.History.Count)return null;
                var e=C.History[at-1];
                if(e.Cycle!=at)break;
                if(SameLoad(op,e.Slots[3])){read=RecordedRead(e,lane);break;}
                if(!e.Decision.BusHold||!SameLoad(op,e.Slots[4]))break;
            }
        }
        return read!=null&&read.Register==reg&&read.Word==data?
            read with{WriteCycle=cycle,Sampled=sampled}:null;
    }
    LoadWord? SampledLoad(Tick e,int lane){
        if(!e.RegisterWrite||e.SampledRegister is not uint value||value!=e.WriteData||e.Slots.Length!=5)return null;
        var op=e.Slots[4];
        return ProvenRead(op,e.Cycle,e.WriteReg,value,lane,
            !C.Piped&&SameLoad(op,e.Slots[3])?RecordedRead(e,lane):null,true);
    }
    LoadWord? WriteSource(int reg,int lane){
        if(C.Isolated||reg<=0||lane is <0 or >31)return null;
        if(F.High)return C.History.LastOrDefault() is {} e&&e.WriteReg==reg?SampledLoad(e,lane):null;
        var x=C.Observe();
        if(!x.RegisterWrite||x.Destination!=reg)return null;
        return ProvenRead(x.Wb,x.Cycle,reg,x.Data,lane,
            !C.Piped&&SameLoad(x.Wb,x.Issue)?PendingRead(x,lane):null,false);
    }
    LoadWord? VisibleLoad(){
        if(HoldAnswer||storage!=null||bitWalk!=null||AutoTarget is not {} target||C.Isolated)return null;
        if(target.Role==TargetRole.Register){
            var item=WriteSource(target.Reg,target.Lane);
            return item!=null&&item.Token==target.Slot.Token&&item.WriteCycle==target.Cycle?item:null;
        }
        if(target.Role!=TargetRole.Read||followPort!=InterfaceView.Data||target.Sampled||F.High)return null;
        var x=C.Observe();
        if(!SameLoad(x.Issue,target.Slot)||x.Cycle!=target.Cycle)return null;
        var read=PendingRead(x,target.Lane);
        if(read==null||target.Wire<0||F.Values[target.Wire]!=read.Bit||
            target.Boundary&&target.Port!=read.Contact)return null;
        return read;
    }
    LoadWord? StorageWord(StorageStudy s,Micro m){
        var load=WriteSource(s.Bit.Word,s.Bit.Lane);
        if(load==null||F.High&&!s.HasEdge)return null;
        var f=s.Bit.Loop;
        // After the edge, current combinational D can already belong to the
        // next instruction. Check the sampled MUX and D at the *low* phase.
        var mux=m.Local(m.D.Chips[f.Mux],F.High);
        var ff=m.Local(m.D.Chips[f.Dff],F.High);
        if(mux[f.SelPin]!=1||mux[f.DataPin]!=load.Bit||mux[f.OutPin]!=load.Bit||
           ff[s.Net.D]!=load.Bit||ff[s.Net.Clock]!=0||ff[s.Net.Reset]!=1)return null;
        if(F.High&&m.Local(m.D.Chips[f.Dff])[s.Net.Q]!=load.Bit)return null;
        return load;
    }
    // Both the live toolbar and the first-lesson shortcut go through this
    // check. A completed store, a repeated PC and a matching value alone are
    // never enough to identify this dynamic load or to claim a physical bit.
    bool OpenWriteBit(QuadSet q,LoadWord load,bool fromSelection){
        if(quad!=q||storage!=null||load.WriteCycle<=0||WriteSource(load.Register,load.Lane)!=load)return false;
        var candidate=fromSelection?SelectedBit(q):VerifiedBit(q,RegisterGate(load.Register,load.Lane));
        if(!StorageBit(q,candidate,out var bit,out var net)||bit.Word!=load.Register||bit.Lane!=load.Lane)return false;
        var m=q.Inside;
        var proof=new StorageStudy(bit,net,null);
        proof.Read(m,F.High);
        if(StorageWord(proof,m)!=load)return false;
        OpenStorage(q,0,bit);
        return storage is {} s&&s.Bit==bit;
    }
    string HandoffText(LoadWord word,bool shortLine){
        string stage=word.WriteCycle==0?"读回  ·  目的":word.Sampled?"已写":"待写";
        string from=word.WriteCycle!=0?"C"+word.ReadCycle+" MEM  "+Hex(word.Address,2):(C.Linked?C.Hit?"命中  ":"未命中  ":"")+Hex(word.Address,4);
        string held=word.WriteCycle>0&&!word.Sampled?"    Q="+((F.Gpr(word.Register)>>word.Lane)&1):"";
        return word.Key+"     "+stage+" "+word.Destination+held+(shortLine?"":"     "+from+"   ·   "+word.Scope);
    }
    void DrawHandoff(Ink i,QuadSet q,Rect r,double y,LoadWord load){
        bool wb=load.WriteCycle>0;
        bool action=wb?AutoTarget is {Unit:>=0} dest&&q.Inside.Cell>=0&&
            q.Inside.S.UnitOf[q.Inside.Cell]==dest.Unit&&SelectedBit(q) is {} b&&b.Word==load.Register&&b.Lane==load.Lane:
            !C.Piped&&WriteSource(load.Register,load.Lane) is {} w&&w.Token==load.Token;
        double width=action&&r.Width>307?(wb?98:83):0;
        double rewind=wb&&action&&r.Width>=458&&CanReturnRead(q,load)?84:0;
        double room=r.Width-width-rewind;
        string visible=room>=438?HandoffText(load,room<500):
            $"#{load.Token}  {load.Word}   {load.Contact}={load.Bit}   {(wb?load.Sampled?"已写":"待写":"读回")} {load.Physical}";
        i.Rect(r.X+5,y-2,3,21,Nav,1);
        i.T(visible,r.X+14,y,room<292?11.8:12.8,Bright,true,0,Math.Max(10,room-19));
        if(width<=0)return;
        if(rewind>0){
            var back=new Rect(r.Right-width-rewind,y-3,rewind-4,24);
            i.Rect(back.X,back.Y,back.Width,back.Height,i.Over(back)?Lift:Pane,3,NavLine);
            i.T("‹  回到 MEM",back.X+back.Width*.5,y,12,Nav,true,0,back.Width-5,.5);
            i.Target(back,"play-load-back",()=>ReturnRead(q,load),"回到本条加载指令已核实的 CPU 接收端，时钟不变");
        }
        var jump=new Rect(r.Right-width,y-3,width-3,24);
        i.Rect(jump.X,jump.Y,jump.Width,jump.Height,i.Over(jump)?Lift:NavFill,3,NavLine);
        i.T(wb?"看第 "+load.Lane+" 位  ›":pinnedView.Contains(audience)?"看 WB  ›":"定位 WB  ›",jump.X+jump.Width*.5,y,12.1,Nav,true,0,width-8,.5);
        i.Target(jump,"play-load-step",()=>{
            if(q!=quad||VisibleLoad()!=load)return;
            if(!wb){LocateWrite(q,load);return;}
            if(!OpenWriteBit(q,load,true))Notify("当前样本与写回位不能交叉核实，保留当前位置。");
        },wb?"查选择器、D 与 Q 的真实采样通路，时钟不变":"同一拍查看写回，不执行时钟沿");
    }
}
