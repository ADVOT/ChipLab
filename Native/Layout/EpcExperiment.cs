using System.Text.Json;
using ChipLab.Engine;
namespace ChipLab.Silicon;

public sealed record MaskChange(int[][] Gain,int[][] Loss);
public sealed record ExlRoute(string Key,string Gds,string Prior,string Name,string Driver,string Old,string New,
    int[] Box,int[][] Layers,MaskChange[] Changes,int[][] Areas,int[][] Points,int Vias,int Branch,string Result);
public sealed record ReturnFile(string Key,string Gds,long[][] Records,long[][]? Prior,string Bench,Dictionary<string,string> Reports);
public sealed record EpcRow(int Cycle,uint Pc,uint Word,uint Status,uint Cause,uint Before,uint After,
    bool Irq,int Gpr,uint Data,int Exl,int Operand,int Select,int Input,int Output,int Conducting);
public sealed class EpcExperiment
{
    public ReturnFile Evidence{get;}
    public ExlRoute? Route{get;}
    public Die D{get;}
    public Placement? Mux{get;}
    public Placement? Inverter{get;}
    public int Input{get;}=-1;
    public int Output{get;}=-1;
    public MaskWalk[] Paths{get;}=[];
    public int Net=>Paths.Length>0?Paths[0].Graph.Net:-1;
    public bool Pipelined=>D.Key is "mx5" or "pipex";
    public readonly EpcRow[][] Samples=new EpcRow[4][];
    public int LevelChecks{get;private set;}
    public int ClockEdges{get;private set;}
    public static readonly string[] Choices=["定时器 · 提交 3","定时器 · 提交 4","外部 IP7 · 提交 3","外部 IP7 · 提交 4"];
    public const string Title="解除 EXL 的同一拍";
    public const string Source="""
        ori   $t0, $zero, 0xFC03
        mtc0  $t0, Status      # EXL = 1
        ori   $t0, $zero, 0xFC01
        mtc0  $t0, Status      # EXL = 0，同一提交点接受 IP7
        addiu $s0, $zero, 0x1111
        .kernel
        mfc0  $k1, EPC
        eret
        """;
    public static Image32 Image(int n)=>Asm.CompileSystem((n<2?$".irq {3+n}, IP7\n":"")+".wait 0\n"+Source);
    static void Require(bool b,string issue){if(!b)throw new InvalidDataException("EPC 实验  "+issue);}
    public void Trigger(Computer c,int scenario){
        if(scenario<2)return;
        var set=Samples[scenario];int j=scenario;
        int start=set[j-1].Cycle+1;
        c.Schedule(start,new ExternalPins(32,false),set[j].Cycle-start+1);
    }
    public static T Read<T>(string file) where T:class=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(file),
        new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException(file);
    public EpcExperiment(Die die,string directory,string evidence,string models){
        D=die;
        Evidence=Read<ReturnFile>(Path.Combine(evidence,die.Key+".exception.json"));
        Require(Evidence.Gds==die.Report.Gds&&Evidence.Key==die.Key&&Evidence.Records.Length==28&&
            new[]{"rtl","mapped","routed"}.All(Evidence.Reports.ContainsKey),"提交记录与版图不匹配");
        Require(Pipelined==(Evidence.Prior==null),"旧版范围");
        if(!Pipelined){
            var old=Evidence.Prior!;
            Require(old.Length==5&&old[4][6]==0&&old.Take(4).Zip(Evidence.Records).All(e=>e.First.SequenceEqual(e.Second))&&
                old[4].Take(6).SequenceEqual(Evidence.Records[4].Take(6)),"修复前后的公共提交");
            var r=Route=Read<ExlRoute>(Path.Combine(directory,die.Key+".eco.json"));
            Require(r.Result=="PASS"&&r.Key==D.Key&&r.Gds==D.Report.Gds&&r.Prior!=r.Gds&&r.Changes.Length==8&&
                r.Areas.Length==8&&r.Layers.Length==8&&r.Points.Length>2,"局部掩膜与当前 GDS 不符");
            var inv=Inverter=D.Chips[D.ByName[r.Name]];
            var mux=Mux=D.Chips[D.ByName[r.Driver]];
            Input=Array.IndexOf(inv.M.Pins,"A");Output=Array.IndexOf(inv.M.Pins,"Y");
            int net=inv.Nets[Input];
            Require(inv.M.Name=="inv_1"&&inv.M.Mos.Length==2&&inv.M.Mos.All(x=>x.Gate==Input)&&
                mux.M.Name.StartsWith("mux2_")&&D.Driver[net]==mux.Index&&mux.Nets[Array.IndexOf(mux.M.Pins,"X")]==net&&
                D.Nets[net]==r.New,"新连线的驱动器或接收端变化");
            var g=new Conductor(D,net);
            var starts=g.Ends.Where(x=>x.Cell==mux.Index&&(x.Side=='S'||x.Side=='D')).ToArray();
            Require(starts.Length>0,"多路器输出的源漏接点");
            Paths=inv.M.Mos.Select((dev,k)=>{
                var terminal=g.Ends.Single(x=>x.Cell==inv.Index&&x.Mos==k&&x.Side=='G');
                var walk=starts.Select(a=>new MaskWalk(g,a,terminal,g.Path(a,terminal)))
                    .Where(x=>x.Path.Length>0).MinBy(x=>x.Path.Length)??throw new InvalidDataException("栅极未连接");
                int vias=0;
                for(int i=0;i<8;i++){
                    int Area(int[][] boxes)=>boxes.Sum(b=>checked((b[2]-b[0])*(b[3]-b[1])));
                    Require(Area(r.Changes[i].Gain)==r.Areas[i][0]&&Area(r.Changes[i].Loss)==r.Areas[i][1],"掩膜增减面积");
                    if(i is not (2 or 4 or 6))continue;
                    foreach(var b in r.Changes[i].Gain){
                        int x=(b[0]+b[2])/2,y=(b[1]+b[3])/2;
                        Require(walk.Path.Select(id=>g.Tiles[id]).Any(t=>t.Layer==i+9&&t.Box.Contains(x,y)),
                             $"T{inv.FirstDevice+k} 的路径遗漏了通孔 {x} / {y}");
                        vias++;
                    }
                }
                Require(vias==r.Vias,"新增通孔数");
                return walk;
            }).ToArray();
        }
        var c=Computer.Create(models,Pipelined?Mode.Pipeline:Mode.Single,Image(0),extended:true);
        var physical=new PhysicalState(D,c.F);
        for(int n=0;n<4;n++){
            c.Load(Image(n));
            var result=new List<EpcRow>();
            while(!c.End&&result.Count<7&&c.Cycle<=55){
                if(n>=2&&c.Retired==n)c.Schedule(c.Cycle,new ExternalPins(32,false));
                physical.Compute();
                LevelChecks+=physical.CheckedOutputs+physical.CheckedState;
                ClockEdges++;
                var f=c.F;
                if(!c.Committing){c.Tick();continue;}
                uint ip=f.Sys("wb_pc"),w=f.Sys("wb_ir"),status=f.Sys("status"),cause=f.Sys("cause"),saved=f.Sys("epc");
                uint data=c.WriteData;
                int j=result.Count,cycle=c.Cycle,rd=c.WriteReg;
                bool irq=f.Sys("interrupt")!=0;
                var expected=Evidence.Records[n*7+j];
                Require(expected.Length==8&&expected[0]==n&&expected[1]+1==cycle&&expected[2]==ip&&expected[3]==w&&
                    expected[4]==(rd>=0?1:0)&&(rd<0||expected[5]==rd&&expected[6]==data)&&expected[7]==(irq?1:0),
                    $"{D.Key} 场景 {n} 第 {cycle} 拍提交与 Icarus 不符");
                int exl=(int)(status>>1)&1,operand=-1,select=-1,input=-1,output=-1,enabled=-1;
                if(Inverter!=null&&Mux!=null){
                    var gate=Inverter.State(physical.Signals);var mux=Mux.State(physical.Signals);
                    int Pin(string s)=>mux[Array.IndexOf(Mux.M.Pins,s)];
                    operand=Pin("A1");select=Pin("S");input=gate[Input];output=gate[Output];
                    enabled=Array.FindIndex(Inverter.M.Mos,t=>t.Conducts(gate));
                    Require(Pin("A0")==exl&&Pin("X")==input&&input==(select==1?operand:exl)&&
                        enabled>=0&&Inverter.M.Mos.Count(t=>t.Conducts(gate))==1&&output==(input^1)&&
                        Inverter.M.Mos[enabled].P==(input==0),"反相器导通状态");
                }
                c.Tick();
                uint after=c.F.Sys("epc");
                Require(j!=3||irq&&after==0x3010&&(!Pipelined?exl==1&&input==0&&output==1&&select==1:exl==0),"解除保护后返回地址");
                result.Add(new(cycle,ip,w,status,cause,saved,after,irq,rd,data,exl,operand,select,input,output,enabled));
            }
            Require(result.Count==7&&result[4].Data==0x3010&&result[6].Data==0x1111&&result[6].Gpr==16,"返回后执行");
            Samples[n]=[..result];
        }
    }
}
public sealed partial class Lens
{
    public void ExlOverlay(EpcExperiment run,int mos,int mask,bool difference){
        if(Die!=run.D||run.Route==null)throw new InvalidDataException("EPC 视图不匹配");
        for(int j=0;j<Base.Length;j++)Active[j]=((Base[j]>>2)&0x3F3F3F)+0x050A12;
        if(!difference){
            var p=run.Paths[mos];
            foreach(int id in p.Path){
                var tile=p.Graph.Tiles[id];
                if(mask<0||tile.Layer==mask+9)surface.Mark(tile.Box,tile.Via?0xFFD585:0x48DABA,250,25);
            }
        }else{
            for(int l=0;l<8;l++)if(mask<0||mask==l){
                void Paint(int[][] pieces,int tint){
                    foreach(var r in pieces)surface.Mark(new NmRect(r[0],r[1],r[2],r[3]),tint,255,20);
                }
                var delta=run.Route.Changes[l];Paint(delta.Gain,0x48DABA);Paint(delta.Loss,0xFF857C);
            }
        }
    }
}
