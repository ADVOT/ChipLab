using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Dependencies belong to sampled instructions. A conducting MOS has a
    // narrower, purely local role. Neither one proves a transition or current.
    void ChannelRole(Micro m,Placement cell,Device device){
        int mask=m.S.Stages[m.Cell];
        if(mask!=0){
            if(C.Isolated){
                if(!C.End)Pair("当前请求",C.Memory.ToString(),Ice,true,C.Memory.ToString());
            }else{
                bool redirect=C.Extended&&F.Sys("redirect")!=0,exception=C.Extended&&F.Sys("exception")!=0;
                bool irq=C.Extended&&F.Sys("interrupt")!=0;
                int displayed=0;
                foreach(var s in C.Slots){
                    int k=s.Stage;
                    if((mask&(1<<k))==0||!s.Valid||!s.InProgram)continue;
                    if(!C.Piped&&displayed!=0)continue;
                    displayed++;
                    string note="";
                    if(C.Piped){
                        if(redirect&&k<3||k==0&&C.Flush)note=" · 将冲刷";
                        else if(irq&&k==3)note=" · 中断取消";
                        else if(exception&&k==3)note=" · 异常";
                        else if(k==4&&C.Committing)note=" · 提交";
                        else if(C.Decision.Holds(k))note=" · 保持";
                    }else note=exception?" · 异常":C.Held?" · 等总线":irq?" · 提交后中断":"";
                    var label=(C.Piped?Computer.Stages[k]+"  ":"")+s.Address+note;
                    Pair(label,s.Label,Ice,true,$"取指拍 {s.Token}  ·  {s.Label}  ·  点击突出此阶段",()=>FocusStage(k));
                }
                if(displayed==0)TextLine("本拍相关的是控制状态或空级，未找到对应的有效指令。",Dim,11.8);
            }
        }
        if(m.Wave!=null)TextLine("指令归属取自本拍稳态。下方开关与节点取自当前传播采样点。",Dim,11.7);
        if(!device.Conducts(m.Local(cell)))return;
        if(cell.M.Auxiliary){TextLine("辅助单元的开关状态与数据通路分开统计。",Dim,11.7);return;}
        if(m.Branch is not DrivePath route){
            TextLine("沟道已开，本次采样未找到经过它、从已知驱动端到输出或内部栅极的通路。",Sub,11.9);
            return;
        }
        string Node(int n)=>m.S.Node(cell,n);
        int end=route.Nodes[^1];
        string role=route.ToOutput?"驱动输出":"驱动内部栅";
        Pair(role,Node(end)+" = "+route.Level,route.Level==1?Gold:Ice,true);
        Op(m.ShowBranch?"隐藏导通支路":$"查看导通支路   ·   {route.Devices.Length} 只管",()=>{
            m.ShowBranch=!m.ShowBranch;
            if(m.ShowBranch){
                m.Mask|=Films.Local;
                m.FrameBox(cell.Bounds.Expand(280),.82);
            }
            Sync();
        },"probe",m.ShowBranch,"从电源轨或外部驱动输入沿实际沟道到输出或内部节点");
        if(!m.ShowBranch)return;
        TextLine("固定此刻各栅电平，"+(route.Alternative?"断开所选管后，终点仍有同电平驱动。":"断开所选管后，终点失去当前电平的驱动。")+"这是局部连通性判断，不代表流过电流或必然改变这条指令的结果。",Sub,11.8);
        void Link(string label,int n){
            Pair(label,Node(n),route.Level==1?Gold:Ice,true,"在真实工艺层上定位此节点",()=>LockGlass(m,m.Cell,m.Mos,cell.PinNet(n),n));
        }
        Link("驱动端",route.Nodes[0]);
        foreach(var (i,t) in route.Devices.Index()){
            int id=cell.FirstDevice+t;
            var fet=cell.M.Mos[t];
            Pair((t==m.Mos?"●  ":"")+"T"+id,fet.Type+"   "+Node(fet.Gate)+" = "+m.Local(cell)[fet.Gate],
                t==m.Mos?Mint:Sub,true,"选中这个沟道，重新查询它的局部作用",()=>PickChannel(id,false));
            Link(i==route.Devices.Length-1?role:"中间节点",route.Nodes[i+1]);
        }
    }
}
