namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Orthographic projection makes each package surface an affine plane.
    // Only identification and current teaching probes belong on the lid.
    void PackageInk(Ink i,bool full){
        // Screen printing sits on silver and black surfaces in both themes.
        using var surfaceInk=MaterialView();
        bool Surface(double x,double y,double z,double width,double height,double span){
            var origin=board.Project(x-width*.5,y,z-height*.5);
            var a=(board.Project(x+width*.5,y,z-height*.5)-origin)/span;
            var b=(board.Project(x-width*.5,y,z+height*.5)-origin)/(span*height/width);
            if(a.Length<.18||b.Length<.17)return false;
            i.Transform(new Matrix(a.X,a.Y,b.X,b.Y,origin.X,origin.Y));return true;
        }
        if((full||area==Area.Cpu)&&Surface(-3.73,board.LidY,0,2.35,2.35,320)){
            const string dark="#293E4E",soft="#405462";
            i.Poly([new(38,57),new(62,45),new(86,57),new(62,69)],"",dark,5);
            i.Poly([new(38,67),new(62,79),new(86,67)],"",dark,4,false);
            i.Poly([new(38,77),new(62,89),new(86,77)],"",dark,4,false);
            i.T("ChipLab",96,45,32,dark,true,2);
            i.T(C.Piped?"M32   /   P5":"M32   /   S1",34,115,34,dark,true,1);
            i.T(C.Piped?"5-STAGE  •  MIPS":"SINGLE CYCLE  •  MIPS",35,163,17,soft,false,1);
            i.L(36,204,280,204,"#78556576",1.5);
            i.T("SKY130A    32 BIT",35,212,15.5,soft,true,1);
            if(!C.Isolated){
                for(int j=0;j<5;j++){
                    bool live=!C.End&&C.Slots[j].InProgram&&C.Slots[j].Valid&&(C.Piped||C.Sampling||j==focusStage);
                    var r=new Rect(36+j*50,250,43,23);
                    i.Rect(r.X,r.Y,r.Width,r.Height,live?"#F11B2B39":"#1B304455",3);
                    i.T(Computer.Stages[j],r.X+21.5,r.Y+1,15,live?StageColor(j):soft,true,1,0,.5);
                }
            }
            i.Pop();
        }
        if(full||area==Area.Cache){
            for(int j=0;j<4;j++){
                double z=-1.188+.792*j;
                if(!Surface(0,.628,z,1.72,.52,272))continue;
                bool active=Flow.CacheLive&&C.Way==j;
                i.T("LRU",17,15,21,active?Mint:"#C1CFDB",true,1);
                i.T("WAY  "+j,17,44,14,active?Bright:"#A3B5C5",true,1);
                i.T("04  ×  16 B",87,20,14.5,active?Bright:"#A3B5C5",false,1);
                if(active){i.Rect(87,48,82,5,Mint,2);i.Circle(183,50,4,Gold);}
                i.Pop();
            }
        }
    }
}
