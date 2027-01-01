using ChipLab.Course;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        // Bit positions always count from the LSB, irrespective of memory byte order.
        record Slice(string Name,int N,int Knob=-1,int Low=0);
        record WordView(long Word,int Size,Slice[] Fields);
        internal Sketch? BitsView;
        WordView? WordFields(){
            var v=Run.Values;
            switch(Topic.Model){
                case "float":return new((v[0]<<31)|(v[1]<<23)|v[2],32,
                    [new("s",1,0),new("E",8,1),new("f",23,2)]);
                case "rtype":return new(Run.Circuit!.Image.Words[0],32,
                    [new("op",6),new("rs",5,0),new("rt",5,1),new("rd",5,2),new("shamt",5),new("funct",6)]);
                case "immediate":return new(Run.Circuit!.Image.Words[0],32,
                    [new("op",6),new("rs",5),new("rt",5),new("imm",16,1)]);
                case "page":{
                    int bits=(int)v[1];
                    return new(v[0],36,[new("VPN",36-bits,0,bits),new("页内偏移",bits,0)]);
                }
                case "addressflow":return new(v[0],32,
                    [new("VPN 高位",22,0,10),new("TLB",2,0,8),new("页内",2,0,6),new("组",2,0,4),new("偏移",4,0)]);
                case "map":{
                    int off=(int)v[1],idx=4-(int)v[2];
                    return new(v[0],32,idx>0?
                        [new("Tag",32-off-idx,0,off+idx),new("组",idx,0,off),new("偏移",off,0)]:
                        [new("Tag",32-off,0,off),new("偏移",off,0)]);
                }
                case "endian":return new(v[0],32,Enumerable.Range(0,4)
                    .Select(j=>new Slice("地址 ＋"+(v[1]==1?j:3-j),8,0,24-8*j)).ToArray());
                default:return null;
            }
        }
        void ToggleBit(Slice group,int local){
            if(group.Knob<0||ReadInputs() is not {} v)return;
            v[group.Knob]^=1L<<(local+group.Low);
            int old=Cursor;
            if(Load(v))Set(old);
        }
        void BitsDiagram(Ink ink,WordView word){
            if(ink.W<380)return;
            double dx=(ink.W-24)/word.Size;int used=0;string? message=null;
            for(int g=0;g<word.Fields.Length;g++){
                var group=word.Fields[g];
                string c=group.Knob<0?Sub:StageColors[g%StageColors.Length];
                int hi=word.Size-1-used,lo=hi-group.N+1;
                double x=12+used*dx,width=group.N*dx;
                string field=group.Name+(width>=99?$"   [{hi}:{lo}]":"");
                ink.T(field,x+width/2,4,12,c,true,0,width-1,.5);
                for(int j=0;j<group.N;j++){
                    int pos=hi-j,local=group.N-j-1;
                    int val=(int)(word.Word>>pos)&1;
                    Rect area=new(x+j*dx,24,dx,29);
                    bool over=ink.Over(area);
                    string tip=$"bit {pos}    ·    {group.Name}[{local}] = {val}    ·    "+
                        (group.Knob<0?"由指令编码决定":$"点击翻转「{Run.Knobs[group.Knob].Name}」的第 {group.Low+local} 位");
                    if(over)message=tip;
                    ink.Rect(area.X+.8,area.Y,dx-1.7,area.Height,Alpha(c,val==1?.21:.075),3,over?c:null);
                    ink.T(val.ToString(),area.X+dx/2,area.Y+4.5,14,over||val==1?c:Sub,val!=0,1,0,.5);
                    if(group.Knob>=0)ink.Target(area,"lesson.bit."+pos,()=>ToggleBit(group,local),tip);
                }
                used+=group.N;
            }
            ink.T(message??$"0x{word.Word.ToString("X"+(word.Size+3)/4)}     ·     从 bit {word.Size-1} 到 bit 0，点击彩色位修改输入",13,59,12.5,message==null?Sub:Mint,false,0,ink.W-26);
        }
    }
}
