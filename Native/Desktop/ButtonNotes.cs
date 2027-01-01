using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Static controls and sketch actions share the same descriptions for
    // direct inspection and the guided walk. Never trigger the action here.
    static Button GuideButton(string id,Button button){
        AutomationProperties.SetAutomationId(button,id);
        return button;
    }

    static string ButtonKey(Button button){
        var id=AutomationProperties.GetAutomationId(button);
        if(id.Length==0&&VisualTreeHelper.GetParent(button) is Border host)id=AutomationProperties.GetAutomationId(host);
        return id;
    }
    static string ButtonName(Button button,string id){
        var raw=AutomationProperties.GetName(button);
        string name=id switch{
            "coach-index"=>"练习目录","coach-retry"=>"重置本步","coach-prev"=>"上一步",
            "lab-machine"=>"选择机器","lab-profile"=>"选择处理器核","lab-sidebar"=>"程序与寄存器",
            "lab-theme"=>"切换明暗主题","lab-settings"=>"实验设置","nav-Back"=>"返回上一视图",
            "tools-fit"=>"适应窗口","source-list"=>"选择实验","source-edit"=>"编辑程序或请求",
            "transport-back"=>"上一步","transport-undo"=>"回退一拍","transport-unit"=>"当前步长",
            "transport-unit-list"=>"选择步长","transport-reset"=>"复位","transport-speed"=>"播放速度",
            _=>raw
        };
        // An icon-only action uses its tooltip as its accessible name.
        if(name==button.ToolTip as string||name.Length>30)name=name.Split(['·','。','，','\n'],2)[0].Trim();
        return name.Length==0?"查看当前操作":name;
    }
    PointerNote ButtonMeaning(Button button){
        string id=ButtonKey(button),name=ButtonName(button,id);
        string original=button.ToolTip as string??"";
        // Sheet links often have a descriptive second line instead of a tooltip.
        if(original.Length==0&&button.Content is Grid info)
            original=LiveWidgets<TextBlock>(info).Skip(1).Select(t=>t.Text).FirstOrDefault(s=>s.Length>0)??"";
        string help=id switch{
            "history-loads"=>"只列出 lw 写回。提交序号来自完整执行历史，筛选不会重编号，也不会执行指令。",
            "history-all"=>"显示有寄存器写入的提交。sw、分支等可能完成但没有写回，所以提交序号不一定连续。",
            "history-list"=>"查看原实验里已经完成的寄存器写入，按提交顺序回看上升沿。",
            "history-return" or "sum-return"=>"回到第一课结束的位置。原练习的时钟、寄存器和选择保持不变。Esc。",
            "history-other"=>"打开另一次已验证的写入快照。原实验保持暂停。",
            _ when id.StartsWith("history-cycle-")=>"按该次提交查看写回沿前和沿后。取指编号用于区别循环中多次执行的同一地址。"+original,
            "coach-index"=>"返回练习目录，选择其他章节，或查找当前按钮和快捷键。F1。",
            "coach-buttons"=>"点亮真实按钮并读说明，点按不会执行。左右键逐项切换，Tab 换组，Esc 返回练习。",
            "coach-explore"=>training?.Explore==true?"恢复当前步骤的起点和亮框。自由操作期间的更改不会写入原实验。":
                "暂时解除亮框限制，自己试一试。点「恢复引导」回到本步起点。原实验仍保留。",
            "coach-show"=>"只演示眼前这一步。会真的操作练习用的机器，演示完成后可以继续跟着亮框做。",
            "coach-auto"=>"自动完成本章后面的操作。点击工作区或按空格接管，原实验的机器保持不变。",
            "coach-add"=>"从两个 21 相加开始，下一步查看 $s0 写入 42。按 Esc 回到第一课的 C5，原记录保留。",
            "coach-revisit"=>"在只读快照中对照 R10[0] 的沿前和沿后，退出时仍停在已提交 4 条的原练习。",
            "coach-exit"=>"退出练习，回到开始前的实验。已完成的教学进度单独保留。Esc。",
            "lab-machine"=>"切换单周期、五级流水线或独立 Cache。每台机器保留各自的程序和进度。",
            "lab-profile"=>"基础核用于观察课程数据通路。系统核还能检查 CP0、异常和地址转换。按 P 打开选择。",
            "lab-sidebar"=>"展开或收起左栏，查看当前指令、寄存器和信号。只改布局。Ctrl+Shift+B。",
            "lab-demos" or "source-list"=>"先选示例程序或请求模板。载入新实验会从头运行，原来的提交历史会重置。",
            "lab-course"=>"按讲义或问题找实验，查看需要观察的信号和验证办法。Ctrl+K。",
            "lab-proof"=>"核对当前核、版图的编号和验证范围。这里可以查证屏幕上的数据来自哪份设计。",
            "lab-theme"=>"在石墨和图纸之间切换，保留时钟、选点和镜头。Ctrl+Shift+T。",
            "lab-settings"=>"打开实验设置。先检查当前机器、显示和运行选项，再决定要改哪一项。",
            "onboarding"=>"F1 打开动手练习、按钮说明和操作速查。遇到画面不动，可以选「为什么没动？」。",
            "source-edit"=>C.Isolated?"编辑 Cache 的读写请求，载入后从第一项重新开始。Ctrl+E。":
                "查看或修改汇编，编译并载入后从头开始。只想看指令含义时，点左栏指令正文。Ctrl+E。",
            "source-tab-0"=>"查看寄存器的当前值和待写值。点名称定位，点读数查看写入依据。切换标签不走时钟。",
            "source-tab-1"=>"查看当前 Cache 的访问和组内状态，对照命中、缺失和替换。切换标签不走时钟。",
            "source-tab-2"=>"查看当前信号值，对照数据通路上的高亮。切换标签不走时钟。",
            "tools-in" or "tools-out"=>"调整当前画面的倍率。滚轮也能缩放，Home 让整个对象重新入画。",
            "tools-fit"=>"找不到目标时，按 Home 让当前视图重新适应窗口。程序继续保留在这一拍。",
            "tools-chart"=>"Ctrl+L 打开当前程序的 Logisim 视图。基础五级核可从模块图进入明线图，时钟不变。",
            "tools-memory"=>"开启后主存定位到当前访问。关闭后可以单独查看某个地址，CPU 仍能继续运行。",
            "tools-address"=>"输入字节地址，在主存里定位对应的字。只移动观察位置。",
            "tools-export"=>"把已有执行记录保存到文件，便于对照每拍的变化。",
            "tools-seek"=>"按时钟拍号定位到执行历史。随后继续运行会重新计算后面的各拍。",
            "transport-time"=>"打开时序视图，逐拍检查停顿、提交和历史记录。和顶部「时序」是同一个入口。",
            "transport-speed"=>$"每次点击切换播放间隔，当前每步 {speeds[speed]} ms。它不改变每步的内容或电路时序。",
            "transport-undo"=>"每次撤回一整拍，寄存器和存储状态一起恢复。回到起点后无法再退。Ctrl+←。",
            "transport-next"=>"按右下角的「"+increments[playUnit]+"」向前一步。"+StepAdvice()+" 快捷键 →。",
            "transport-clock"=>StepExplanation(1)+" F10 或 Ctrl+→，不受右下角步长影响。",
            "transport-edge"=>F.High?"下一沿是下降沿，不会再次提交。F9 走一沿，Shift+F9 退一沿。":
                "下一沿是上升沿，写使能有效才更新。再按一次走下降沿。F9 前进，Shift+F9 回看。",
            "transport-commit"=>StepExplanation(3)+" F12。",
            "transport-play"=>C.End&&!(playUnit==2&&F.High)?"程序已结束。重播会从头计算，保留程序和断点。F5。":
                "按「"+increments[playUnit]+"」连续前进，再点一次暂停。F5 也能启停。想看一条指令内部的路径，先选逐步。",
            "nav-Back"=>"回到上一处浏览位置，时钟和寄存器值保持不变。",
            _=>PointerButtonTip(id,original)
        };
        if(help.Length==0)help="点「"+name+"」切换到相应内容。按 F1 在操作速查里搜索名称。";
        return new(name,help,OnScreen(button,new Rect(button.RenderSize)),id);
    }

    (string Title,string Text) ZoneMeaning(Zone z){
        string key=z.Key;
        string title=key switch{
            "map-forward-from"=>"前递来源 · "+z.Caption,"map-forward-to"=>"接收方 · "+z.Caption,
            "map-module-bit"=>"切换总线位","map-module-next"=>"下一位","map-module-prev"=>"上一位",
            "map-module-up"=>"返回上层模块","map-module-trace"=>"定位原图",
            "map-up"=>"上一级电路","map-next"=>"下一页","map-prev"=>"上一页","map-close"=>"收起侧栏",
            "map-levels"=>"完整电路层级","map-write-port"=>"寄存器写口",
            "map-return"=>"撤回定位","map-module-find-mux"=>"找 MUX","play-preset"=>"观看方式",
            "play-recent"=>"回看已写入的结果","play-receipts"=>"全部写回","play-guide-quit"=>"关闭导览",
            "regs-up"=>"上一页寄存器","regs-dn"=>"下一页寄存器","space-dock-4"=>"收起右栏",
            "space-trace"=>"切换高亮方式","space-follow"=>"锁定与跟随","space-unfold"=>"展开右栏",
            "hardware"=>"时钟来源","walk"=>"当前指令","timeline"=>"逐拍时空图","track"=>"跟踪一条指令",
            "open-Ram"=>"主存","board-practice"=>"写回练习","board-variants"=>"练习变式",
            _ when key.StartsWith("program")=>"读懂这条指令",
            _ when key.StartsWith("why-reg-")=>"查看写入依据",
            _ when key.StartsWith("request")=>"回到这次访问",
            _ when key.StartsWith("map-module-device-")=>"查看电路元件",
            _ when key.StartsWith("map-module-wire-")||key.StartsWith("map-wire-")=>"导线与总线",
            _ when key.StartsWith("map-pin-")||key.StartsWith("map-module-pin-")=>"读端口值",
            _ when key.StartsWith("map-part-")||key.StartsWith("map-caption-")=>"原图元件",
            _ when key.StartsWith("map-bit-")=>"寄存器或数据位",
            _ when key.StartsWith("map-channel-")=>"CMOS 晶体管",
            _ when key.StartsWith("space-thumb-")=>"切换主视图",
            _ when key.StartsWith("space-plate-")=>"放大这一层",
            _ when key.StartsWith("storage-page-")=>"采样与保持 · "+z.Tip.Split('·')[0].Trim(),
            _=>string.IsNullOrWhiteSpace(z.Caption)?ZoneGroup(key):z.Caption
        };
        string tip=key switch{
            "hardware"=>"按 H 查看当前运行所用的电路、时钟来源和指令装载链。切换前可以先检查模型的验证范围。",
            "space-trace"=>"依赖看计算用到哪条路径，翻转比较前后电平，导通看栅极是否让晶体管打开。点击切换，保留时钟。",
            "space-follow"=>following?"当前会随指令切换目标。点击锁定这个元件，走时钟时继续看它。":"目标已锁定。点击恢复跟随，镜头就能跟着新指令切换目标。",
            "quad-event-start"=>"展开最近一个边沿的网表事件，按先后查看哪些节点翻转。事件次序与实际延迟要分开读。",
            "map-return"=>"返回上次选中的元件或信号。原图会恢复保存的视野，时钟仍留在当前拍。",
            "map-module-trace"=>"按当前端口和位号找到原始连线。找不到可核实的对应时会提示，时钟保持不变。",
            "map-module-bit"=>"点位号或右箭头选下一位，左箭头回上一位。位号从 0 开始，切换时不走时钟。",
            "map-module-find-mux"=>"在当前模块依次定位多路选择器。看选择信号 S 决定哪路输入接到输出。",
            "quad-2-original"=>"沿选中的模块或总线回到 Logisim 电路。选写回总线可看数据从 WB 怎样到达 GRF 的写口。",
            "play-receipts"=>"按提交顺序列出有寄存器写入的指令。只看 lw 保留原序号，取指编号用于区分循环里的多次执行。",
            "regs-up" or "regs-dn"=>"翻动左栏寄存器列表。也可以将滚轮移到这里翻页，时钟不变。",
            _ when key.StartsWith("pc")=>"点地址设置或取消取指断点。运行到该地址会暂停，点右侧指令正文可看译码。",
            _ when key.StartsWith("storage-page-")=>"只切换观察位置。沿前看 D 端和原来的 Q，沿后看采样结果。当前时钟不变。",
            _=>z.Tip
        };
        return (title,tip);
    }
}
