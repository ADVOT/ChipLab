namespace ChipLab.Silicon;

public enum WatchCondition{Gate,TurnOn,TurnOff,Source,Drain,Body,Terminal}
public readonly record struct DeviceWatch(int Cell,int Mos,WatchCondition Condition)
{
    public int Id(Die d)=>d.Chips[Cell].FirstDevice+Mos;
    public static string Label(WatchCondition mode)=>mode switch{
        WatchCondition.Gate=>"G 翻转",WatchCondition.TurnOn=>"转为导通",WatchCondition.TurnOff=>"转为截止",
        WatchCondition.Source=>"S 改变",WatchCondition.Drain=>"D 改变",WatchCondition.Body=>"B 改变",_=>"任一端改变"
    };
    public string Describe(Die d)=>"T"+Id(d)+" "+Label(Condition);
    public int[] Read(Die d,byte[] levels)=>d.Chips[Cell].State(levels);
    public string? Changed(Die d,int[] before,int[] after){
        var t=d.Chips[Cell].M.Mos[Mos];
        string? Test(string label,int n)=>before[n]==after[n]?null:$"{label} {SwitchSurvey.Symbol(before[n])} → {SwitchSurvey.Symbol(after[n])}";
        return Condition switch{
            WatchCondition.Gate=>Test("G",t.Gate),
            WatchCondition.TurnOn=>!t.Conducts(before)&&t.Conducts(after)?"截止 → 导通":null,
            WatchCondition.TurnOff=>t.Conducts(before)&&!t.Conducts(after)?"导通 → 截止":null,
            WatchCondition.Source=>Test("S",t.Source),
            WatchCondition.Drain=>Test("D",t.Drain),
            WatchCondition.Body=>Test("B",t.Bulk),
            _=>Test("G",t.Gate)??Test("D",t.Drain)??Test("S",t.Source)??Test("B",t.Bulk)
        };
    }
}
