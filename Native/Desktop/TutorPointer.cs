using System.Windows.Automation;
using System.Windows.Media.Media3D;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    Canvas? pointerSheet;
    sealed record PointerNote(string Title,string Detail,Rect Focus,string Key="");
    static string ZoneGroup(string key)=>key switch{
        "map-legend"=>"图例","map-home"=>"全图","map-upstream"=>"上游","map-downstream"=>"下游",
        "space-follow"=>"锁定与跟随","space-trace"=>"三种高亮","space-mode-0"=>"四层总览",
        "space-mode-1"=>"主视图","space-mode-2"=>"双层对照","space-mode-3"=>"沉浸","space-mode-4"=>"展开",
        "step-path"=>"逐步看路径","walk"=>"查看当前指令","track"=>"追踪一条指令","timeline"=>"逐拍时空图",
        "hardware"=>"时钟来源","open-Cpu"=>"CPU","open-Cache"=>"Cache","open-Ram"=>"数据存储器",
        "board-practice"=>"写回练习","board-variants"=>"练习变式",_ when key.StartsWith("pc")=>"取指断点",
        _ when key.StartsWith("map-")=>"Logisim 原图",_ when key.StartsWith("storage-")=>"采样与保持",
        _ when key.StartsWith("quad-")=>"四层联动",_ when key.StartsWith("space-volume")=>"三维工具",
        _ when key.StartsWith("space-")=>"视图操作",_=>"当前位置"
    };
    string PointerButtonTip(string id,string original)=>id switch{
        "transport-unit"=>StepExplanation(playUnit)+" 点文字切到「"+increments[(playUnit+1)%increments.Length]+"」，点旁边箭头比较四种步长。",
        "transport-unit-list"=>"只改变默认步长。选择逐步后用播放或 → 顺着线路看，逐条会跳到提交。",
        "transport-back"=>"按当前步长返回。想退一整拍，请用左边的回退一拍，或 Ctrl+←。",
        "transport-reset"=>"复位当前机器，保留程序和断点，运行历史从头开始。Ctrl+R。",
        "nav-Cpu"=>"进入 CPU 的四层视图。Ctrl+L 直达 Logisim 原图，Q 切换联动。独立 Cache 模式没有 CPU。",
        "nav-Cache"=>"查看 Cache 的分组、标签、读写与排名。左上角的机器菜单还可以切到独立请求队列。",
        "nav-Time"=>"查看执行历史和每拍记录。用「跳到」定位历史，再执行时会重新计算后面的拍。",
        "nav-Ram"=>"按字节地址查找对应的字。可让主存视图跟随访存。",
        "nav-Board"=>"回到主板，时钟保持不变。拖动旋转，滚轮缩放。把鼠标移到部件标牌上看参数。",
        _=>original
    };
    PointerNote InspectPointer(Point point){
        DependencyObject? hit=null;
        foreach(var surface in GuideSurfaces()){
            hit=surface.InputHitTest(content.TranslatePoint(point,surface)) as DependencyObject;
            if(hit!=null)break;
        }
        for(var d=hit;d!=null&&d!=main;d=d is Visual or Visual3D?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d)){
            if(d is Button button)return ButtonMeaning(button);
            if(d is not Sketch canvas)continue;
            var local=content.TranslatePoint(point,canvas);
            if(canvas.Hit(local) is {} z)return SketchMeaning(canvas,z);
            if(canvas==scene&&PointHelp(local) is {Length:>0} tipHere)
                return new("当前位置",tipHere,new Rect(point.X-8,point.Y-8,16,16));
            if(canvas==watch)return new("读数栏","切换寄存器、Cache 和信号。待写值要到有效上升沿才写入。",OnScreen(watch,new Rect(watch.RenderSize)));
        }
        return new("指哪讲哪",area==Area.Board?"移到按钮、指令或观察点查看用法。主板可以拖动旋转、滚轮缩放。":
            "移到播放栏、观察点、指令或可选元件查看用法。这里不会执行按钮动作。",Rect.Empty);
    }
    PointerNote SketchMeaning(Sketch canvas,Zone z){
        var (title,text)=ZoneMeaning(z);
        if(canvas==stageStrip&&z.Key.StartsWith("stage")&&int.TryParse(z.Key[5..],out int stage)&&stage is >=0 and <=5){
            title=stage==5?"上升沿观察点":C.Isolated?cachePhases[stage]:Computer.Stages[stage]+"  "+Computer.StagesZh[stage];
            text=stage==5?"点击只定位到采样位置。要推动边沿，按 F9。":C.Piped?"点一下查看这一级，双击跟踪同一条动态指令。":
                C.Isolated?"同一次访问的不同位置。用 F12 完成请求。":
                new[]{"PC 给出取指地址，IM 读出机器码。","解码指令，检查源寄存器和控制信号。","ALU 执行运算，或为访存计算地址。","检查读写是否有效、地址和数据。","检查目标寄存器、写使能和待写值。"}[stage]+" 换观察点不推进时钟。";
        }
        if(string.IsNullOrWhiteSpace(text))text="单击选取这个位置。查看说明、当前值和相邻连接。";
        var r=OnScreen(canvas,z.Area);
        if(canvas==listing)r.Intersect(OnScreen(sourceScroll,new Rect(sourceScroll.RenderSize)));
        return new(title,text,r,z.Key);
    }
    void StartPointerHelp(){
        Stop();PausePracticeShow();CloseSheet();
        if(pointerSheet!=null)return;
        var layer=pointerSheet=new Canvas{Background=Brushes.Transparent,ClipToBounds=true,Cursor=Cursors.Help,Focusable=true};
        if(training is {} t)FrameTutorTarget(t);
        Grid.SetRowSpan(layer,2);content.Children.Add(layer);layer.Focus();
        var outline=TutorOutline();layer.Children.Add(outline);
        var body=new StackPanel();var title=Txt("",14,Mint,true);var note=Para("",13,Bright);
        note.MaxHeight=160;note.TextTrimming=TextTrimming.CharacterEllipsis;
        body.Children.Add(title);body.Children.Add(note.Margin(0,6,0,8));body.Children.Add(Rule());
        body.Children.Add(Txt("指哪讲哪    /    单击或 Esc 退出    ·    F1 目录",11.7,Sub).Margin(0,7));
        var box=Box(body,Chrome,NavLine,5,new(15,12,15,11));box.Width=338;
        box.IsHitTestVisible=false;layer.Children.Add(box);
        void Update(Point pos){
            var n=InspectPointer(pos);
            if(title.Text!=n.Title||note.Text!=n.Detail){
                title.Text=n.Title;note.Text=n.Detail;box.Measure(new Size(338,double.PositiveInfinity));
            }
            MoveOutline(outline,n.Focus);
            double x=pos.X+box.Width+28>content.ActualWidth?pos.X-box.Width-18:pos.X+18;
            double y=pos.Y+box.DesiredSize.Height+24>content.ActualHeight?pos.Y-box.DesiredSize.Height-16:pos.Y+16;
            System.Windows.Controls.Canvas.SetLeft(box,Math.Max(5,x));System.Windows.Controls.Canvas.SetTop(box,Math.Max(5,y));
        }
        layer.MouseMove+=(_,e)=>Update(e.GetPosition(content));
        layer.MouseDown+=(_,e)=>e.Handled=true;
        layer.MouseUp+=(_,e)=>{e.Handled=true;StopPointerHelp();};
        layer.MouseWheel+=(_,e)=>e.Handled=true;
        Update(new Point(22,Math.Max(90,content.ActualHeight/2)));
    }
    void StopPointerHelp(){
        if(pointerSheet==null)return;
        buttonWalk=null;
        content.Children.Remove(pointerSheet);pointerSheet=null;
        if(overlay!=null){
            var first=LiveWidgets<Button>(overlay).FirstOrDefault(b=>b.IsVisible&&b.IsEnabled);
            first?.Focus();
        }else scene.Focus();
        if(training is {Disposed:false} t)FrameTutorTarget(t);
    }
}
