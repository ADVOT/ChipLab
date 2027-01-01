using System.Security.Cryptography;
using System.Text.Json;
using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Independent check: reverse, from each currently enabled D pin. No
    // fan-out table, UI search parents, wire names or physical coordinates.
    object AuditDestinations(Action<bool,string> require){
        var d=new CircuitDestinations(F);
        var v=F.Values;
        var targets=F.Storage.Where(u=>Flow.Captures[u]!=0&&v[F.Units[u].C]==0&&v[F.Units[u].B]!=0&&
            (!C.Linked||F.Owner(u).Parent.Name!="DM")).ToArray();
        var sample=new HashSet<int>{F.Source.Clk};
        foreach(int u in targets.Take(10)){var g=F.Units[u];sample.Add(g.A);sample.Add(g.Y);}
        int examined=0;
        foreach(var g in F.Units){
            if(g.Kind!=Kind.Mux||Flow.Nodes[g.Y]==0)continue;
            foreach(int k in new[]{g.A,g.B,g.C,g.Y})sample.Add(k);
            if(++examined>=10)break;
        }
        foreach(int n in Enumerable.Range(0,v.Length).Where(k=>Flow.Nodes[k]!=0).TakeLast(10))sample.Add(n);
        var expect=sample.ToDictionary(k=>k,_=>new Dictionary<int,int>());
        var seen=new int[v.Length];var todo=new Queue<(int node,int dist)>();
        int visited=0,verified=0;
        foreach(int u in targets){
            void Put(int n,int dist){
                if(seen[n]==u+1)return;
                seen[n]=u+1;todo.Enqueue((n,dist));
            }
            Put(F.Units[u].A,0);
            while(todo.TryDequeue(out var step)){
                int n=step.node;visited++;
                if(expect.TryGetValue(n,out var hits))hits.Add(u,step.dist);
                int source=F.Drivers[n];if(source<0)continue;
                var g=F.Units[source];
                switch(g.Kind){
                    case Kind.FlipFlop:break;
                    case Kind.Mux:Put(v[g.C]==1?g.B:g.A,step.dist+1);break;
                    case Kind.Buffer:case Kind.Invert:Put(g.A,step.dist+1);break;
                    default:Put(g.A,step.dist+1);Put(g.B,step.dist+1);break;
                }
            }
        }
        foreach(int n in sample){
            foreach(int mask in new[]{31,1<<Flow.SelectedStage}.Distinct()){
                d.Query(Flow,n,mask);
                int wanted=expect[n].Keys.Count(u=>(Flow.Captures[u]&mask)!=0);
                require(d.Stops.Count==wanted&&d.Stops.Select(p=>p.Unit).Distinct().Count()==wanted,"写入端数量 N"+n);
                foreach(var hit in d.Stops){
                    require((Flow.Captures[hit.Unit]&mask)!=0&&expect[n].TryGetValue(hit.Unit,out int len)&&hit.Hops==len,
                        "有效选通与最短门数 N"+n);
                    d.Pick(hit.Unit);
                    int wire=n;
                    foreach(int u in d.Path){
                        var g=F.Units[u];
                        bool valid=g.Kind switch{
                            Kind.FlipFlop=>u==hit.Unit&&g.A==wire&&F.Preview[g.Y]==v[wire],
                            Kind.Mux=>wire==(v[g.C]==1?g.B:g.A)&&v[wire]==v[g.Y],
                            Kind.Buffer or Kind.Invert=>wire==g.A,
                            _=>wire==g.A||wire==g.B
                        };
                        require(valid&&d.Visible.Contains(wire),"逐段数据端复核 N"+wire);wire=g.Y;
                    }
                    require(wire==F.Units[hit.Unit].Y,"终点 Q");verified++;
                }
            }
        }
        return new{samples=sample.Count,targets=targets.Length,reverseVisits=visited,verified,focus=Flow.SelectedStage,cycle=C.Cycle};
    }
    // Called only by --capture-map, against the model and geometry loaded by
    // this running copy. Counts below describe mappings, not analog coverage.
    void AuditCircuitMap(Action<bool,string> check){
        var j=ChartIndex()??throw new InvalidOperationException("缺少版图");
        var d=j.Die;
        string key=d.Key;
        void Require(bool ok,string what){if(!ok)throw new InvalidDataException(key+" 原图核对失败 · "+what);}
        static string Digest(string name){
            using var stream=File.OpenRead(name);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        int contacts=0,portBits=0,wires=0,wireBits=0,arcs=0,directed=0,sinks=0;
        foreach(var b in F.Source.Blocks){
            var page=Book[b];
            Require(page.Wires.Length==b.Sheet().Wires.Length,b.Path);
            foreach(var part in b.Drawn()){
                Require(part.Symbol.Ports.Length==part.Pins.Length,part.Path);
                for(int pin=0;pin<part.Pins.Length;pin++){
                    var p=new CircuitBook.Port(part,pin);
                    Require(p.End.Bits.Select(n=>b.Nets[n]).SequenceEqual(p.Bits),part.Path);
                    foreach(int n in p.Bits){
                        Require(page.Contacts.TryGetValue(n,out var all)&&all.Contains(p),part.Path);
                        portBits++;
                    }
                    contacts++;
                }
            }
            foreach(var span in page.Wires){
                Require(span.Segment.Bits.Select(n=>b.Nets[n]).SequenceEqual(span.Bits),b.Path);
                foreach(int n in span.Bits){
                    Require(page.Segments.TryGetValue(n,out var all)&&all.Contains(span),b.Path);
                    wireBits++;
                }
                wires++;
            }
            foreach(var arc in page.Bridges){
                var a=arc.From;var z=arc.To;
                Require(a!=z&&a.Parent==b&&z.Parent==b&&a.Label==arc.Label&&a.Label==z.Label&&
                    a.Symbol.Ports[0].Bits.SequenceEqual(z.Symbol.Ports[0].Bits)&&a.Pins[0].SequenceEqual(arc.Bits)&&z.Pins[0].SequenceEqual(arc.Bits),arc.Label);
                if(arc.Directed){
                    Require(page.Endpoints(arc.Bits).Count(p=>p.Source&&p.Part.Name is not ("Splitter" or "Tunnel" or "Probe")&&
                        p.End.Bits.SequenceEqual(a.Symbol.Ports[0].Bits)&&p.Bits.SequenceEqual(arc.Bits))==1,arc.Label);
                    directed++;
                }
                foreach(var end in arc.Receivers){
                    Require(end.Load&&end.Part.Parent==b&&end.Bits.SequenceEqual(arc.Bits)&&end.End.Bits.SequenceEqual(z.Symbol.Ports[0].Bits),arc.Label);
                    sinks++;
                }
                arcs++;
            }
        }
        var proofs=F.Source.Blocks.Select(b=>Book[b].Direction).Distinct().ToArray();
        int edgeBits=proofs.Sum(p=>p.Parts),directions=proofs.Sum(p=>p.Proved);
        Require(directions>0&&proofs.All(p=>p.Checked==p.Proved),"方向断线核对");
        int linkedPorts=0;
        foreach(var pin in F.Source.Connections){
            Require(pin.External.SequenceEqual(pin.Internal),pin.Symbol.Path);linkedPorts+=pin.External.Length;
        }
        int reg=0,feedback=0,bufferCount=0,collapsed=0,absent=0,storage=0;
        foreach(int u in j.State.Plan.Indices){
            int k=j.Main(u);
            if(k<0){absent++;continue;}
            Require(j.Teacher(k)==u&&j.Matches(u).Contains(k),"U"+u);
            if(j.State.Plan.Bound(u)!=F.Units[u])collapsed++;
            if(F.Units[u].Kind!=Kind.FlipFlop)continue;
            reg++;
            if(j.Loop(u) is not {} loop)continue;
            Require(loop.Dff==k&&j.Teacher(loop.Mux)==u&&loop.HoldPin!=loop.DataPin,"反馈 U"+u);
            var mux=d.Chips[loop.Mux];var ff=d.Chips[loop.Dff];
            void Reconnect(int source,int[] chain,int target){
                foreach(int b in chain){
                    var via=d.Chips[b];Require(via.Nets[via.M.InPins.Single()]==source,via.Name);
                    source=via.Nets[via.M.OutPins.Single()];bufferCount++;
                }
                Require(source>=2&&source==target,ff.Name);
            }
            Reconnect(mux.Nets[loop.OutPin],loop.ToData,ff.Nets[loop.DPin]);
            Reconnect(ff.Nets[loop.QPin],loop.Return,mux.Nets[loop.HoldPin]);
            feedback++;
        }
        Require(absent==j.Missing&&reg>=feedback,"实例总数");
        int sourceBits=0;
        foreach(var m in F.Design.Arrays)foreach(var (r,row) in m.Rows.Index())foreach(var (bit,n) in row.Index()){
            sourceBits++;
            Require(Book.Storage(n,out var item)&&item.Memory==m&&item.Row==r&&item.Bit==bit,"存储位 "+n);
            int u=F.Drivers[n];int k=u>=0?j.Main(u):j.Memory(n);
            if(k<0)continue;
            Require(d.Chips[k].M.Sequential&&j.State.Qwire[k]==n,"存储位 Q "+n);
            if(m.ReadOnly)Require(j.ProgramWire(k)==n&&j.MemoryGroup(n).Contains(k),"装载位 "+n);
            else Require(u>=0&&F.Owner(u)==m.Part&&j.Teacher(k)==u,"存储位归属 "+n);
            storage++;
        }
        Require(sourceBits==Book.StorageCount,"存储位数");
        int channels=0,masters=0,devices=0,drawn=0,decap=0,states=0,paths=0,checks=0,aux=0,unowned=0,program=0,teacher=0;
        var fallback=new List<string>();
        foreach(var m in d.Header.Library){
            if(m.Mos.Length==0)continue;
            masters++;var plan=ChannelDrawing(m);
            foreach(var t in m.Mos)
                Require(new[]{t.Source,t.Gate,t.Drain,t.Bulk}.All(n=>n>=0&&n<m.Nodes.Length),m.Name+"."+t.Id);
            if(plan.Decap){
                Require(m.States.Length==1&&m.Mos.All(t=>t.Drain==t.Source&&m.States[0][t.Gate]!=m.States[0][t.Drain]&&
                    m.States[0][t.Bulk]==m.States[0][t.Source]),m.Name+" 去耦端子");
                continue;
            }
            if(!plan.Valid){fallback.Add(m.Name);continue;}
            Require(plan.Edges.Length==m.Mos.Length,m.Name);
            channels+=m.Mos.Length;
            foreach(var levels in m.States){
                states++;
                foreach(var (index,t) in m.Mos.Index()){
                    checks++;
                    if(DrivePath.Find(m,levels,index) is not {} path)continue;
                    Require(path.Devices.Length+1==path.Nodes.Length&&path.Devices.Contains(index)&&
                        path.Nodes.All(k=>levels[k]==path.Level)&&path.Level is 0 or 1&&
                        (!path.ToOutput||m.OutPins.Contains(path.Nodes[^1])),m.Name);
                    foreach(var (k,ch) in path.Devices.Index()){
                        var e=m.Mos[ch];int a=path.Nodes[k],b=path.Nodes[k+1];
                        Require(e.Conducts(levels)&&(e.Source==a&&e.Drain==b||e.Source==b&&e.Drain==a),m.Name);
                    }
                    paths++;
                }
            }
        }
        foreach(var c in d.Chips){
            int count=c.M.Mos.Length;
            if(count==0)continue;
            Require(c.FirstDevice==devices+1&&d.LocateDevice(c.FirstDevice)==c.Index&&
                d.LocateDevice(c.FirstDevice+count-1)==c.Index,c.Name);
            devices+=count;
            if(ChannelDrawing(c.M).Valid)drawn+=count;
            if(ChannelDrawing(c.M).Decap)decap+=count;
            if(c.M.Auxiliary)aux+=count;
            else if(j.Teacher(c.Index)>=0)teacher+=count;
            else if(j.ProgramWire(c.Index)>=0)program+=count;
            else unowned+=count;
        }
        Require(devices==d.Report.Transistors&&devices==teacher+program+aux+unowned&&drawn+decap==devices&&decap==aux,"整片管号");
        var models=F.Source.Blocks.Select(b=>b.SheetFile()).DistinctBy(file=>file.Id).ToList();
        if(C.Extended)models.Add(SystemMap.File);
        var sources=models.Select(file=>{
            string Hash(string suffix)=>Digest(Path.Combine(App.ModelFolder,file.Id+suffix));
            var art=CircuitArt.Load(file);
            return new{file.Id,file.Original,source=file.Sha256,topology=Hash(".json"),vectors=Hash(".vectors.gz"),
                sheets=art.Pages.Count,art.Components,art.Shapes,art.Labels,art.Wires};
        }).ToArray();
        var result=new{
            schema=1,key,app=Digest(typeof(Shell).Assembly.Location),engine=Digest(typeof(Fabric).Assembly.Location),
            layout=Digest(typeof(Die).Assembly.Location),gds=d.Report.Gds,atlas=d.Hash,sources,
            destinations=AuditDestinations(Require),
            instances=new{blocks=F.Source.Blocks.Count,contacts,portBits,wires,wireBits,linkedPorts,arcs,directed,sinks,edgeBits,directions},
            extension=C.Extended?new{outputs=SystemMap.Gate.Count,inputs=SystemMap.Inputs,wires=SystemMap.Wires.Length}:null,
            mapping=new{j.Owned,j.Helpers,absent,collapsed,reg,feedback,bufferCount,sourceBits,storage,im=j.StorageBits},
            silicon=new{devices,teacher,program,aux,unowned,drawn,decap,masters,channels,states,checks,paths,fallback},
            scope="Stable digital samples. Local S/D reachability is not current. Missing and unmapped instances have no inferred direct correspondence."
        };
        File.WriteAllText(Path.Combine(App.Capture!,key+".map.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        check(true,$"{key} / {contacts} ordered pins, {arcs} tunnel hops, {directions} cut-checked arrows, {feedback} feedback loops, {storage} resident bits, {drawn} channel MOS + {decap} decap MOS, {paths} connected static paths");
    }
}
