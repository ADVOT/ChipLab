using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
namespace ChipLab.Silicon;

public sealed record DeckEntry(string Id,int Line,string Text);
public sealed record ChannelOrigin(string Id,int[] Box,int Marker,string[] Ds,int[] Pins,DeckEntry[] Names);
public sealed record OriginModel(string[] Pins,string[] Nodes,ChannelOrigin[] Devices);
public sealed record ExtractionHeader(int Schema,string Key,string Atlas,string Gds,string Spice,string Extraction,
    int Instances,int Calls,int Nets,int Mos,int Parallel,int Pins,int Unused,int Diodes,int Resistors,Dictionary<string,OriginModel> Masters);
public readonly record struct PlacementSource(int Suffix,int Marker,int Line);

// Resolves a GDS channel to an independently extracted Magic use transform,
// .ext marker and SPICE statements. File order alone cannot distinguish
// fingers sharing all four nets; those retain a set of possible names.
public sealed class MagicTrace
{
    public readonly string Hash;
    public readonly Die Die;
    public readonly ExtractionHeader Header;
    public readonly PlacementSource[] Uses;
    public readonly string[] Alias;
    public MagicTrace(Die die,string file){
        Die=die;
        using var raw=File.OpenRead(file);
        Hash=Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
        raw.Position=0;
        using var zipped=new GZipStream(raw,CompressionMode.Decompress);
        using var r=new BinaryReader(new BufferedStream(zipped,1<<16),Encoding.UTF8);
        void Need(bool b,string what){if(!b)throw new InvalidDataException("Magic "+die.Key+" / "+what);}
        Need(Encoding.ASCII.GetString(r.ReadBytes(8))=="CLMAG001","schema");
        int n=r.ReadInt32();Need(n is >0 and <16000000,"header");
        Header=JsonSerializer.Deserialize<ExtractionHeader>(r.ReadBytes(n),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException("Magic header");
        var h=Header;
        Need(h.Schema==1&&h.Key==die.Key&&h.Atlas==die.Hash&&h.Gds==die.Report.Gds&&h.Spice.Length==64&&
             h.Mos==die.Report.Transistors&&h.Instances==die.Chips.Length&&h.Nets==die.Nets.Length,"revision");
        foreach(var master in die.Header.Library){
            if(!h.Masters.TryGetValue(master.Name,out var q)){
                Need(master.Mos.Length==0&&(master.Name.StartsWith("fill_")||master.Name.StartsWith("tap")),"master "+master.Name);continue;
            }
            Need(q.Pins.Order().SequenceEqual(master.Pins.Order())&&q.Devices.Length==master.Mos.Length,"pins "+master.Name);
            if(q.Devices.Length==0)continue;
            Need(q.Nodes.Length==master.Nodes.Length&&q.Nodes.Distinct().Count()==q.Nodes.Length&&q.Nodes.Take(master.Pins.Length).SequenceEqual(master.Pins),"aliases");
            var records=new HashSet<int>();
            foreach(var (i,refDev) in master.Mos.Index()){
                var t=q.Devices[i];
                Need(t.Id==refDev.Id&&t.Box.SequenceEqual(refDev.Box)&&t.Marker>0&&records.Add(t.Marker)&&t.Names.Length>0,"position "+t.Id);
                Need(t.Pins.Length==4&&t.Ds.SequenceEqual(t.Pins.Select(pin=>q.Nodes[pin]))&&
                     t.Pins[1]==refDev.Gate&&t.Pins[3]==refDev.Bulk&&
                     ((t.Pins[0]==refDev.Drain&&t.Pins[2]==refDev.Source)||(t.Pins[0]==refDev.Source&&t.Pins[2]==refDev.Drain)),"terminals "+t.Id);
                foreach(var statement in t.Names){
                    var a=statement.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                    Need(statement.Line>0&&a[0]==statement.Id&&a[2]==t.Ds[1]&&a[4]==t.Ds[3]&&
                        (a[1]==t.Ds[0]&&a[3]==t.Ds[2]||a[1]==t.Ds[2]&&a[3]==t.Ds[0])&&
                        a[5]=="sky130_fd_pr__"+refDev.Model,"SPICE "+statement.Id);
                }
            }
        }
        Uses=new PlacementSource[h.Instances];int calls=0,pins=0,ambiguous=0;
        foreach(var cell in die.Chips){
            var loc=Uses[cell.Index]=new(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
            Need(loc.Suffix>=0&&loc.Marker>0,"placement "+cell.Name);
            if(!h.Masters.TryGetValue(cell.M.Name,out var q)){Need(loc.Line<0,"fill "+cell.Name);continue;}
            Need(loc.Line>0,"subcircuit "+cell.Name);
            calls++;pins+=cell.Nets.Length;
            foreach(var t in q.Devices)if(t.Names.Length>1)ambiguous++;
        }
        Need(calls==h.Calls&&pins==h.Pins&&ambiguous==h.Parallel,"coverage");
        Alias=new string[h.Nets];
        for(int j=0;j<h.Nets;j++){
            int bytes=r.ReadInt32();Need(bytes is >0 and <4096,"name size");
            Alias[j]=Encoding.UTF8.GetString(r.ReadBytes(bytes));
        }
        Need(Alias[0]=="VGND"&&Alias[1]=="VPWR"&&Alias.Distinct().Count()==Alias.Length,"net names");
        Need(Encoding.ASCII.GetString(r.ReadBytes(4))=="MEND"&&r.BaseStream.ReadByte()==-1,"trailer");
    }
    public string Call(Placement cell)=>"Xsky130_fd_sc_hd__"+cell.M.Name+"_"+Uses[cell.Index].Suffix;
    public ChannelOrigin Device(Placement cell,int index)=>Header.Masters[cell.M.Name].Devices[index];
    public string Term(Placement cell,int k){
        int net=cell.PinNet(k);
        return net>=0?Alias[net]:Header.Masters[cell.M.Name].Nodes[k];
    }
    public int[] Find(string expression){
        string[] parts=expression.Split('/',2);
        if(parts.Length!=2||!parts[1].StartsWith('X'))return [];
        string label=parts[0].TrimStart('X');
        int last=label.LastIndexOf('_');
        if(last<0||!int.TryParse(label[(last+1)..],out int suffix))return [];
        foreach(var cell in Die.Chips){
            if(Uses[cell.Index].Suffix!=suffix||Call(cell)[1..]!=label||cell.M.Mos.Length==0)continue;
            var devices=Header.Masters[cell.M.Name].Devices;
            return Enumerable.Range(0,devices.Length).Where(i=>devices[i].Names.Any(q=>q.Id==parts[1])).Select(i=>cell.FirstDevice+i).ToArray();
        }
        return [];
    }
}
