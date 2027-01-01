# Original ChipLab stack mark, same 36-unit drawing as Desktop/Controls.cs.
[CmdletBinding()]
param([string]$Destination)
if(-not $Destination){$Destination=Join-Path $PSScriptRoot 'Desktop\ChipLab.ico'}
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
public static class LabStackIcon {
    static void Layer(Graphics g,string hex,params int[] xy){
        var pts=new PointF[xy.Length/2];
        for(int i=0;i<pts.Length;i++)pts[i]=new PointF(xy[2*i],xy[2*i+1]);
        using(var brush=new SolidBrush(ColorTranslator.FromHtml(hex)))g.FillPolygon(brush,pts);
    }
    static byte[] Render(int n){
        using(var src=new Bitmap(n*4,n*4,PixelFormat.Format32bppArgb))
        using(var target=new Bitmap(n,n,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(src)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(n/12f,n/12f);
                using(var p=new GraphicsPath()){
                    p.AddArc(1,1,20,20,180,90);p.AddArc(27,1,20,20,270,90);
                    p.AddArc(27,27,20,20,0,90);p.AddArc(1,27,20,20,90,90);p.CloseFigure();
                    using(var brush=new LinearGradientBrush(new Rectangle(0,0,48,48),Color.FromArgb(23,47,61),Color.FromArgb(8,15,24),60f))g.FillPath(brush,p);
                    using(var pen=new Pen(Color.FromArgb(53,87,99),0.8f))g.DrawPath(pen,p);
                }
                g.TranslateTransform(6,5.5f);
                Layer(g,"#68E4C6",18,1,34,10,18,19,2,10);
                Layer(g,"#4BBCA9",2,15,18,24,34,15,34,20,18,29,2,20);
                Layer(g,"#438E92",2,24,18,33,34,24,34,27,18,36,2,27);
                Layer(g,"#112D30",18,6,25,10,18,14,11,10);
            }
            using(var g=Graphics.FromImage(target)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(src,new Rectangle(0,0,n,n),0,0,src.Width,src.Height,GraphicsUnit.Pixel);
            }
            using(var output=new MemoryStream()){target.Save(output,ImageFormat.Png);return output.ToArray();}
        }
    }
    public static void Export(string to){
        var sizes=new int[]{16,20,24,32,40,48,64,96,128,256};
        var images=Array.ConvertAll(sizes,Render);
        using(var w=new BinaryWriter(File.Create(to))){
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int j=0;j<sizes.Length;j++){
                w.Write((byte)sizes[j]);w.Write((byte)sizes[j]);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);
                w.Write(images[j].Length);w.Write(offset);offset+=images[j].Length;
            }
            foreach(var image in images)w.Write(image);
        }
    }
}
'@ -ReferencedAssemblies 'System.Drawing'
[LabStackIcon]::Export($Destination)
