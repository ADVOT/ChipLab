using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed record CommandNote(string Group,string Title,string Keys,string How,string Course="");
    static readonly CommandNote[] Notes=[
        new("播放与回退","播放、暂停、重播","F5 / 空格","底部中央开始或暂停。已结束时变成重播，会从头计算。焦点在按钮时空格触发该按钮，F5 更直接。","stop"),
        new("播放与回退","看起来卡住了","为什么没动","先看 CLK、已提交数和 PC。逐条时经常停在 IF。已结束就重播，镜头锁定就检查跟随。打开教程会暂停。","path"),
        new("播放与回退","更换步长","右下角箭头","点步长文字循环切换，点旁边箭头看四个选择。影响播放、下一步和左右键，不会复位。","path"),
        new("播放与回退","逐步走线路","← / →","先选逐步。单周期依次看 IF、ID、EX、MEM、WB 和沿前采样，之后才走时钟。点观察点能直接定位。","path"),
        new("播放与回退","单周期为什么叫每拍一条指令？","观察点 / 下一拍","基础核正常执行时，在同一拍里完成取指、译码、执行、访存和写回。点击底部各观察点，CLK 不变。按 F10，再看 CLK 和已提交数。系统核等待总线或处理异常时可能不提交。","time"),
        new("播放与回退","逐拍走时钟","F10 / Ctrl+→","下一拍一次推进一个完整时钟。Ctrl+← 回退一拍。普通左右键按当前步长走。","time"),
        new("播放与回退","单沿与反向单沿","F9 / Shift+F9","前进或回看一个时钟边沿。上升沿更新存储，下降沿不再次提交。点击「上升沿」观察点只定位。","time"),
        new("播放与回退","逐条与提交","F12","直接运行到下一次有效提交，或完成一次独立 Cache 请求。可能先遇到断点、追踪结束或 64 拍上限。","stop"),
        new("播放与回退","速度与倍速","1×","点倍速数字循环调整播放间隔。加快速度不会改变步长，也不会修改真实时序参数。","stop"),
        new("播放与回退","复位、保留程序","Ctrl+R","回到第一拍，程序和取指断点保留。要看刚才的画面，先用回退，不要复位。","time"),
        new("播放与回退","地址断点","点左栏地址","取指经过红点地址时自动播放暂停。再点同一地址取消。点指令正文可看解码。","stop"),
        new("播放与回退","时序、跳到、导出记录","顶部或右下角","进入时序，按拍号回看。继续运行会重算后续状态。「导出记录」可保存本次历史。","views"),
        new("播放与回退","查看当前指令","J / 底栏 J ↗","查看本条指令的实际信号与提交位置。预演使用独立教学副本。","path"),

        new("机器与程序","选择机器","左上角机器名","单周期、五级流水线、Cache 独立实验各自保留执行位置。载入新程序会重新装载相应 CPU。","pipe"),
        new("机器与程序","选择核心、CP0","P / 基础核","基础核可切换到带异常、中断、TLB 的系统核。系统核按 P 切换数据通路与系统逻辑。"),
        new("机器与程序","中断和总线等待","I","系统核中打开引脚设置，指定 IP2 至 IP7 或总线忙信号，核对受影响的拍。"),
        new("机器与程序","程序栏与寄存器","Ctrl+Shift+B","窄窗口会收起左栏。打开后可在底部切换寄存器、Cache 和信号。寄存器区用箭头翻页，紫色区分待写与已写。","path"),
        new("机器与程序","实验库、示例与请求","顶部实验库","载入样例、进入专题实验，或在独立 Cache 中换请求模板。载入样例会替换当前程序，先保存自己的源码。"),
        new("机器与程序","写代码、汇编与回编","Ctrl+E","点左栏铅笔编辑汇编，可预览回编。beq 和 bne 的数字操作数是有符号字偏移，目标地址另列。独立 Cache 这里编辑队列。"),
        new("机器与程序","切换存储路径","设置","联机使用课程 Cache 和 4 KiB 主存。基础核原电路模式走 128 B 私有 DM，Cache 不接收这些读写。","cache"),
        new("机器与程序","独立 Cache 请求","左栏访问请求","独立模式使用按字对齐的字节地址。点一项可回到对应请求，逐步看拆地址、查标签、选路、读写和更新排名。","cache"),
        new("机器与程序","主存定位","主存 → 转到","输入十进制或 0x 开头的字节地址。开启跟随访存可自动定位。进入某个字进一步看位。","views"),
        new("机器与程序","流水线与追踪","T / 双击流水级","点击非空级，按 T 按取指编号追同一条指令。提交或冲刷会暂停。再按 T 可取消当前追踪。","pipe"),
        new("机器与程序","气泡、停顿和冲刷","逐拍时空图","流水线点左下时空图。按列看同一拍，按行看同一条动态指令。保持会让某级多停一拍。","pipe"),
        new("机器与程序","时钟由谁驱动","H","选择教学门级、分片或整片网表。以当前设计提供的选择为准。不同物理设计间没有虚构的跨片导线。"),

        new("视图与导航","主板、CPU、Cache","顶部设备栏","在主板拖动旋转，滚轮缩放。点 CPU 或 Cache 展开四层。顶部返回箭头和 Esc 用于逐级返回。","views"),
        new("视图与导航","教学示意和真实版图","主板 / 第 04 层","主板说明 CPU、Cache 和主存的关系。四层展开时，虚线连接同一个实例。要找芯片内部的实际位置，打开 04 晶体管版图。","views"),
        new("视图与导航","主板参数与读数","悬停标牌","联机时，Cache 有 4 组，每组 4 路，每块 16 B。主存为 4 KiB，每字 32 位。原图 DM 为 128 B，此时 Cache 会显示已旁路。","cache"),
        new("视图与导航","单层与四窗联动","Q / 数字 1–4","Q 开关联动。进入 CPU 或 Cache 后按 1 至 4 进入对应的独立层，独立层和联动层的按键有区别。","views"),
        new("视图与导航","总览与主视图","Ctrl+1 / Ctrl+2","总览同时看四层。点标题让该层成为主视图，点右侧缩略图换主位，其他视图继续联动。","views"),
        new("视图与导航","双层对照","Ctrl+3","点左、右标题分别选层。对照原图和版图时，先查对应关系和实际选中的单元。","views"),
        new("视图与导航","沉浸与退出","F11 / Ctrl+4","双击主视图标题或按 F11 进入沉浸，再按 F11 返回。观赏播放中移动鼠标唤回工具。三维沉浸用 WASD 平移。","views"),
        new("视图与导航","爆炸展开","Ctrl+5","拖动旋转四个切片，滚轮缩放，点切片进入主视图。","views"),
        new("视图与导航","观赏、教学、调试","Ctrl+6 / Ctrl+7 / Ctrl+8","观赏默认逐拍看翻转，教学默认逐步看依赖，调试保留多窗与编号。各预设记住这次会话的调整。","traces"),
        new("视图与导航","观看设置与固定镜头","Ctrl+9","调整当前预设、归属、范围、触点、图例、工具与编号。锁定目标限制自动选点，固定镜头限制移动，两者分开控制。","traces"),
        new("视图与导航","跟随或已锁定","顶部跟随","手选元件会锁定。点已锁定恢复自动选点。锁定时指令可以继续执行，浏览中的指令与实际选点会分开显示。","traces"),
        new("视图与导航","适应、旋转、返回","Home / R / Esc","Home 适应当前窗，R 旋转，Esc 关闭工具或逐层返回。三维直接拖动旋转。","views"),
        new("视图与导航","浅色和深色主题","Ctrl+Shift+T","右上角切换外观。保留时钟、选择与观察位置，练习退出后恢复原窗口主题。"),
        new("视图与导航","用键盘选画布按钮","Tab / Alt+方向键","Tab 聚焦画布后，用 Alt 加方向键移动焦点框，Enter 执行。键盘焦点与仿真选点是两件事。"),

        new("原图与连线","Logisim 原图","Ctrl+L","直达第三层。五级可切「模块图」和「明线图」，系统核有「整机图」。点模块进入，滚轮缩放，拖动平移，点面包屑返回。","map"),
        new("原图与连线","隧道、数值与详情","原图上方","明线图用「隧道」显示跨图连接，「数值」开关读数。模块里点「找 MUX」查看选择位，再点「定位原图」查源门。","map"),
        new("原图与连线","颜色与图例","原图下方","绿色是数据，橙色是控制，蓝色是时钟，紫色是写入，黄色是选中。空心圆标出电平变化。","map"),
        new("原图与连线","沿线选位与端子","点导线 → 选位","选总线后在详情中点二进制位，查看端子方向和位宽。上游找驱动，下游查负载。","map"),
        new("原图与连线","跟线、写到哪","原图下方","按当拍选通条件追一位或回查上次写入。写到哪给出能接收这位数据的寄存器候选。","map"),
        new("原图与连线","信号断点","原图 → 断点","选择线或寄存器，再按支持的条件设置翻转或写入断点。断点和选中的高亮是两件事。"),
        new("原图与连线","局部门、原图与版图","看门级 / 看原图","切换局部门级连接和原图。用「对照」看物理位置。可能是一对多、多对一或缺少精确映射。","map"),
        new("原图与连线","查找与定位","Ctrl+F","按当前层查元件、端口或编号。模块图可搜「前递 MUX」，整机图可搜「源门 U019202」。版图可查 T 管号、P 焊盘、实例或坐标。"),
        new("原图与连线","模块分布","Ctrl+M","按功能为放置单元着色，选择模块后可追踪跨组信号和端口。"),
        new("原图与连线","数据依赖、实际翻转、开关导通","顶部高亮方式","依赖看参与计算的路径，翻转比较两份数字样本，导通看当前栅极逻辑。导通不能直接说明电流。","traces"),
        new("原图与连线","传播事件、延迟","D / [ / ]","联动或独立版图里选择传播精度。用方括号走事件，返回稳态结束。等门延迟的步数不能直接换算为纳秒。"),
        new("版图与器件","载板与触点","第一层 / Ctrl+F","开盖后拖动旋转，Shift 加拖动平移。翻到底面可双击触点进入对应开口。触点索引可按信号和编号查。"),
        new("版图与器件","焊盘与端子","K / O","在支持探针的第一层或独立版图用 K 切换焊盘框。O 查看可用端口与连接。"),
        new("版图与器件","三维与平面版图","U","在第四层切换 2D 和 3D。拖动旋转，Shift 加拖动平移，滚轮缩放。点器件可查放置和连接。","die"),
        new("版图与器件","制造层、通孔和金属","L","三维版图打开制造层列表。改变可见高度或单层开关，检查扩散、多晶硅、接触孔和互连。","die"),
        new("版图与器件","工艺观赏与教学标记","Ctrl+I","在三维版图比较材料、原色与教学标记。再按一次恢复原有显示。工艺色不能代表电压或电流。","die"),
        new("版图与器件","剖面与剖切位置","C / Shift+滚轮","三维里切到剖面，Shift 加滚轮移动截面。独立版图按 Z 查看局部工艺剖面。","die"),
        new("版图与器件","测距与吸附","M / Shift+点击","三维中按 M，点两处读距离，按住 Shift 可吸附角点。再按 M 退出。","die"),
        new("版图与器件","触点标记与版图菜单","G","三维里切换触点标记。独立平面版图中 G 打开设计菜单。采样页中 G 查看详情。"),
        new("版图与器件","从寄存器堆追到一只管","双击 GRF","沿 GRF、R8、Register、第 5 位、MUX 进入真实单元。选中 MOS 后点「到第四层」查栅区。","drill"),
        new("版图与器件","T 管号与教学编号","索引","T 号随当前物理版图编号。M 是教学开关，U 是逻辑序号。核对版本和映射说明后再对照。"),
        new("版图与器件","布线、寄生与出处","B / E / M","独立物理版图中 B 查连线，E 查 SPEF 电阻电容和延时，M 看器件出处。三维视图中的 M 是测距。"),
        new("版图与器件","一位写回与同栅互补管","追一位 / Ctrl+G","在四层联动里选中可追踪位，沿网查放置和器件。Ctrl+G 查看互补管。检查选中框与驱动支路的区别。","hold"),
        new("版图与器件","采样与保持","Ctrl+Shift+G","在寄存器位上进入输入 D、传输门、保持回路和输出 Q。Ctrl+F 选位，F9 走边沿，沿前和沿后仅切换快照。","hold"),
        new("版图与器件","局部与全片取景","Home / Shift+Home / Ctrl+Home","在采样页分别看当前管对、四处位置或全片。Esc 返回来源，已走过的时钟保留。","hold"),
        new("版图与器件","器件断点","Ctrl+B","在四窗或独立版图切换选中管的栅极断点。程序侧栏统一用 Ctrl+Shift+B，以免混淆。"),
        new("版图与器件","单管调试与故障注入","Ctrl+X","在四窗或版图查看四端和断点。选择开路或固定导通后，查故障影响，按方括号逐处追踪。未知值为 X。"),
        new("版图与器件","开关求解和影响","V / X","在联动或独立版图按 V 打开开关实验。独立版图按 X 查影响。结果由具体模型和当前输入决定。"),
        new("版图与器件","加法器与进位","A / Y","在含有加法器的逻辑或物理视图，A 跟随进位，Y 打开加法器测量。沉浸三维里 A 用于平移。"),

        new("实验与验证","课程与讲义","Ctrl+K","按讲次、知识点或页码搜索，例如 05-2/89。先读任务，再进电路。预测练习与掌握程度分开记录。"),
        new("实验与验证","读回与写回导览","Ctrl+J","在独立示例里从同址读写跟到写回。可自动演示、切换观察点或进入采样与保持。","hold"),
        new("实验与验证","基础逻辑实验","Ctrl+F1","打开基础逻辑实验台，先从小电路观察真值，再与 CPU 内的逻辑门对照。"),
        new("实验与验证","时钟采样","F2","检查本地时钟到达时各触发器实际取到的 D。可查看主存输入时刻改变后的反例。"),
        new("实验与验证","时钟树与静态时序","Ctrl+F2 / Shift+F2","前者追接收端和沿途缓冲器，后者检查静态路径和时序裕量。两者回答的问题不同。"),
        new("实验与验证","局部电压","F3","四窗或独立版图中先用 F9 取得一个边沿，选择单元和输出线查看局部电压。这不是全芯片模拟波形。"),
        new("实验与验证","器件复演","F4","在四窗或版图选一只 MOS，回看使它导通或截止的样本。留意复演与载入程序的区别。"),
        new("实验与验证","中断返回与 EPC","Shift+F4","比较 EXL 解除前后的 EPC，复演 IP7 的输入时序。"),
        new("实验与验证","数字示波器","F6","四窗或版图选中器件后查看驱动、接收及事件，导出 VCD 或分组 CSV。"),
        new("实验与验证","芯片与验证档案","F7 / 验证","核对当前设计、GDS、网表版本、时序结果与尚未验证的范围。"),
        new("实验与验证","形式验证与金属跳线","Ctrl+F7 / Shift+F7","前者查看性质、假设和求解日志，后者对照天线效应与金属跳线，按管脚定位。"),
        new("实验与验证","双核提交对照","F8 / Ctrl+F8","F8 打开程序对照。Ctrl+F8 对照自编程序，按提交序号比较两颗核，不要直接拿同一拍号比较。","pipe"),
        new("播放与回退","认识按钮、指哪讲哪","? / F1","按 ? 在原界面查看亮框。点任意按钮只看说明，左右键逐个看，Tab 换组，Esc 退出。F1 的「指哪讲哪」也可直接悬停查看。"),
        new("播放与回退","全部写回、只看 lw","回看","第几次提交按有效指令计数，包含 sw 等没有写寄存器的指令。取指编号可能跳号。写入拍表示寄存器实际采样的上升沿，筛选不改变编号。"),
        new("原图与连线","前递来源、接收方与写回","找 MUX","在五级基础核打开前递模块，找到 MUX。选提供或接收数据的指令，观察点会切换，位号和时钟不变。RegWrite 为 0 时，RegData 有值也不会写寄存器。","pipe"),
        new("原图与连线","定位原图、撤回定位","写回总线","在 02 选写回总线再看原图，沿 RegData 回线找到 GRF.WD。撤回定位能回到先前选中的线和倍率，不回退时钟。","pipe"),
        new("实验与验证","第一课之后，21 怎样变成 42？","Ctrl+J","第一课结尾可以选做。看 addu 如何同时读两次 $t2，再写回 $s0。点返回第一课或按 Esc 恢复结课位置。在普通实验里 Ctrl+J 从存储步骤开始。","path"),
        new("实验与验证","新手教程与操作手册","F1 / Shift+F1","F1 打开就地练习、诊断、速查和指哪讲哪。Shift+F1 打开操作手册。在对话框中先按 Esc 返回。")
    ];
    static string KeyText(string s)=>string.Concat(s.Where(c=>!char.IsWhiteSpace(c)&&c!='+'&&c!='＋')).ToLowerInvariant();
    static IEnumerable<CommandNote> SearchCommands(string q,string group){
        var terms=q.Split([' ','　','\t'],StringSplitOptions.RemoveEmptyEntries).Select(KeyText).ToArray();
        return Notes.Where(row=>{
            if(group!=""&&row.Group!=group)return false;
            var full=KeyText(row.Title+" "+row.Keys+" "+row.How+" "+row.Group);
            return terms.All(full.Contains);
        }).OrderByDescending(row=>KeyText(row.Keys).Split('/').Contains(KeyText(q)))
          .ThenByDescending(row=>KeyText(row.Title).Contains(KeyText(q)));
    }
    UIElement ActionIndex(){
        var root=GridOf([-1],[0,-1]);root.Margin=new(0,13,0,0);
        var line=GridOf([0,328,0,-1,0],[0]);
        var query=new TextBox{FontSize=13.5,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="搜索操作或快捷键，例如 逐条、锁定、F9"};
        AutomationProperties.SetName(query,"搜索操作或快捷键");AutomationProperties.SetAutomationId(query,"command-search");
        var total=Txt("",12.4,Dim);
        line.Add(Txt("查操作或按键",13,Sub,true).Margin(0,0,13));line.Add(query,1);
        var clear=Btn("",()=>{query.Clear();query.Focus();},"close","清空搜索",flat:true);
        line.Add(clear.Margin(4),2);line.Add(Txt("如  逐条  /  锁定  /  F9",12.2,Dim).Margin(10),3);line.Add(total.Margin(0,0,8),4);
        root.Add(line);
        var split=GridOf([147,-1],[-1]);root.Add(split.Margin(0,15),0,1);
        var groups=new StackPanel();var matches=new StackPanel();
        var scroll=TutorScroll(matches);
        split.Add(TutorScroll(groups));split.Add(scroll.Margin(14),1);
        string filter="";
        void Render(){
            matches.Children.Clear();scroll.ScrollToTop();groups.Children.Clear();
            foreach(var name in Notes.Select(row=>row.Group).Distinct().Prepend("")){
                var b=Choice(name.Length==0?"全部操作":name,name==filter,()=>{filter=name;Render();});
                groups.Children.Add(b.Margin(0,0,4,4));
            }
            var records=SearchCommands(query.Text,filter).ToList();
            total.Text=records.Count+" / "+Notes.Length+" 项";
            if(records.Count==0){
                matches.Children.Add(Txt("没找到匹配的操作",15,Bright,true).Margin(7,15));
                matches.Children.Add(Para("可以试试「上升沿」「跟随」「版图」，或回到当前画面用「指哪讲哪」。").Margin(7,8));
                matches.Children.Add(Row(Btn("显示全部",()=>{filter="";query.Clear();Render();}),Btn("指哪讲哪",StartPointerHelp,"probe",flat:true).Margin(9)).Margin(7,15));
            }
            foreach(var note in records){
                var block=GridOf([-1,0],[0,0]);
                var head=Row(Txt(note.Title,13.6,Bright,true),Txt(note.Keys,12.5,Nav,true).Margin(13));
                block.Add(head);block.Add(Para(note.How,12.6,Sub).Margin(0,4,15),0,1);
                if(note.Course!=""&&Array.FindIndex(Lessons,l=>l.Id==note.Course) is int k and >=0){
                    var tryIt=Btn("去练习",()=>BeginPractice(k,0),tip:"在此练习  ·  "+Lessons[k].Title,flat:true);
                    tryIt.VerticalAlignment=VerticalAlignment.Center;block.Add(tryIt,1,0,1,2);
                }
                matches.Children.Add(block.Margin(4,9,6,11));matches.Children.Add(Rule());
            }
        }
        query.TextChanged+=(_,_)=>{filter="";Render();};
        query.Loaded+=(_,_)=>query.Focus();Render();return root;
    }
}
