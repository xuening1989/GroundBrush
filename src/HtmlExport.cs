using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace GroundBrush {
// 只读制图输入和已保存结果。展示失败不能进入地图保存的回滚路径。
internal static class HtmlExport {
    internal static string Folder=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"html");
    const string Signature="<!doctype html><!-- GroundBrush RGB -->";
    const int Block=1200000;
    internal static bool IsOriginal(string path)=>path!=null&&SlicePair.Candidate(path)&&
        (path.EndsWith("_align.pcd",StringComparison.OrdinalIgnoreCase)||path.EndsWith("_origin.pcd",StringComparison.OrdinalIgnoreCase));
    internal static string Save(string input,string savedMap=null,Action<string> report=null,Cloud prepared=null) {
        var pair=SlicePair.Open(input);
        string source=pair.Dense;
        if(!IsOriginal(source))
            throw new InvalidDataException("请选取 *_align.pcd 或 *_origin.pcd 原始点云。单独的 loc、loc2 和 crop 不能代替原云。");
        string stem=Path.GetFileNameWithoutExtension(source);
        Directory.CreateDirectory(Folder);
        string dest=Path.Combine(Folder,stem+".html");
        if(File.Exists(dest)){
            using(var r=File.OpenText(dest)){
                var header=new char[Signature.Length];
                if(r.ReadBlock(header,0,header.Length)!=header.Length||new string(header)!=Signature)
                    throw new IOException("已存在其他同名 HTML，未覆盖："+dest);
            }
        }
        string temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            report?.Invoke("读取原版 RGB 点云");
            var raw=new Layer(source,Cloud.Load(source,true,prepared));
            var advice=SliceAdvice.Estimate(raw.Points,false);
            report?.Invoke("核对配套图层");
            var grid=Grid(savedMap,pair);
            Layer loc=null;
            if(pair.Loc!=null){
                var cloud=Cloud.Load(pair.Loc,true);
                if(cloud.Color!=null)loc=new Layer(pair.Loc,cloud);
            }
            bool indoor=grid?.Indoor??(advice.Preset==0);
            double ceiling=advice.Floor+(raw.High[2]-advice.Floor>6.2?4.35:2.42);
            var label=stem.Substring(0,stem.LastIndexOf('_'));
            if(label.Length==0)label=stem;
            var info=new {
                label,file=Path.GetFileName(source),original=raw.Count,indoor,cut=Math.Round(ceiling,2),
                extent=raw.Extent,raw=raw.Info,loc=loc?.Info,locFile=Path.GetFileName(pair.Loc),
                grid=grid==null?null:new {w=grid.W,h=grid.H,x=grid.X,y=grid.Y,r=grid.Resolution,
                    occ=grid.Occupied,file=Path.GetFileName(grid.FileName)}
            };
            string manifest=new JavaScriptSerializer().Serialize(info).Replace("<","\\u003c");
            string template=Resource("viewer.html").Replace("@@STYLE@@",Resource("style.css"))
                .Replace("@@LOGIC@@",Resource("gl.js")+"\n"+Resource("logic.js")+"\n"+Resource("actions.js"));
            int pos=template.IndexOf("@@DATA@@",StringComparison.Ordinal);
            using(var output=new StreamWriter(temp,false,new UTF8Encoding(false),65536))
            using(var stream=new MemoryStream()){
                // 每块单独压缩，复用缓冲区。按 3 字节的整倍数编码，只有最后一段可能有填充。
                var text=new char[32768];
                void Embed(string key,byte[] bytes,int length) {
                    output.Write("<script type=\"application/octet-stream\" id=\"bin-"+key+"\">");
                    stream.SetLength(0);
                    using(var zip=new GZipStream(stream,CompressionLevel.Optimal,true))zip.Write(bytes,0,length);
                    for(int i=0;i<stream.Length;){
                        int n=Math.Min(text.Length/4*3,(int)stream.Length-i);
                        output.Write(text,0,Convert.ToBase64CharArray(stream.GetBuffer(),i,n,text,0));
                        i+=n;
                    }
                    output.WriteLine("</script>");
                    if(key=="raw0")output.WriteLine("<script>boot().catch(failed);</script>");
                }
                output.WriteLine(Signature);
                output.Write(template.Substring(0,pos).Replace("@@MANIFEST@@",manifest).Replace("@@NAME@@",WebUtility.HtmlEncode(label)));
                if(grid!=null){
                    var bits=new byte[(grid.Pixels.Length+7)/8];
                    for(int i=0;i<grid.Pixels.Length;i++)
                        if(!grid.IsOccupied(grid.Pixels[i]))bits[i>>3]|=(byte)(1<<(i&7));
                    Embed("grid",bits,bits.Length);
                }
                raw.Write(Embed,true,report);
                loc?.Write(Embed,false,report);
                output.Write(template.Substring(pos+8));
            }
            if(File.Exists(dest))File.Replace(temp,dest,null);
            else File.Move(temp,dest);
            return dest;
        }finally{File.Delete(temp);}
    }
    static string Resource(string name) {
        using(var r=new StreamReader(typeof(HtmlExport).Assembly.GetManifestResourceStream("Viewer."+name),Encoding.UTF8))
            return r.ReadToEnd();
    }
    // 同步生成使用这一次的地图。单独生成只自动纳入来源与定位云均匹配的标准三件套。
    static Map Grid(string file,SlicePair pair) {
        if(file==null){
            if(pair.Loc==null)return null;
            file=Path.Combine(Map.OutputFolder,Path.GetFileNameWithoutExtension(pair.Dense)+"_ground.pgm");
            string yaml=Path.ChangeExtension(file,".yaml"),loc=Path.ChangeExtension(file,".pcd");
            if(!File.Exists(file)||!File.Exists(yaml)||!File.Exists(loc)||
               !File.ReadLines(yaml,Encoding.UTF8).Contains(Map.SourceMark+Path.GetFileName(pair.Dense),StringComparer.OrdinalIgnoreCase)||
               !Inputs.SameCloud(pair.Loc,loc))return null;
        }
        var m=Map.Load(file);
        // 原版展示保留 PCD 坐标，不把姿态变换后的栅格错叠到原云。
        return m.SensorPose==null&&m.Yaw==0&&m.W<=16384&&m.H<=16384?m:null;
    }
    sealed class Layer {
        internal readonly Cloud Points;
        internal readonly float[] Low={float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity};
        internal readonly float[] High={float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity};
        internal float[][] Extent=>new[]{Low,High};
        readonly bool cm;
        readonly int[] parts;
        internal int Count=>Points.Count;
        internal object Info=>new {n=Count,parts,cm,intensity=Points.Intensity!=null,extent=Extent};
        internal Layer(string path,Cloud cloud) {
            Points=cloud;
            if(Points.Color==null)throw new InvalidDataException(Path.GetFileName(path)+" 缺少 rgb 或 rgba，无法生成融合真彩展示。");
            var axes=new[]{Points.X,Points.Y,Points.Z};
            cm=true;
            for(int k=0;k<3;k++){
                var values=axes[k];
                for(int i=0;i<values.Length;i++){
                    var x=values[i];
                    if(!Analysis.Finite(x))throw new InvalidDataException("存在无效 XYZ 坐标，无法完整展示："+Path.GetFileName(path));
                    if(x<Low[k])Low[k]=x;
                    if(x>High[k])High[k]=x;
                    // 仅在能逐点无损还原输入浮点数时使用紧凑厘米编码。
                    if(cm){
                        double v=Math.Round(x*100.0);
                        if(v<short.MinValue||v>short.MaxValue||(float)(v/100.0)!=x)cm=false;
                    }
                }
            }
            int first=Math.Min(Count,Block);
            var sizes=new List<int>{first};
            for(int i=first;i<Count;i+=Block)sizes.Add(Math.Min(Block,Count-i));
            parts=sizes.ToArray();
        }
        static uint Spread(uint x) {
            x=(x|(x<<16))&0x030000ff;
            x=(x|(x<<8))&0x0300f00f;
            x=(x|(x<<4))&0x030c30c3;
            return (x|(x<<2))&0x09249249;
        }
        // Morton 排序只改变写入顺序。首块均匀抽取用于交互，后续块不重复也不丢点。
        int[] Order() {
            var order=new int[Count];
            var keys=new uint[Count];
            var axes=new[]{Points.X,Points.Y,Points.Z};
            for(int i=0;i<Count;i++)order[i]=i;
            for(int k=0;k<3;k++){
                var a=axes[k];
                double scale=High[k]==Low[k]?0:1023.0/((double)High[k]-Low[k]);
                for(int i=0;i<Count;i++)keys[i]|=Spread((uint)(((double)a[i]-Low[k])*scale))<<k;
            }
            Array.Sort(keys,order);
            if(parts.Length==1)return order;
            // 倒序将其余点原地移到末尾。首块借用已排完序的键数组，保持同键点的原有次序。
            int first=parts[0]-1,rest=Count-1;
            for(int i=Count-1;i>=0;i--){
                if(i==(long)first*Count/parts[0])keys[first--]=(uint)order[i];
                else order[rest--]=order[i];
            }
            Buffer.BlockCopy(keys,0,order,0,parts[0]*sizeof(int));
            return order;
        }
        internal void Write(Action<string,byte[],int> embed,bool raw,Action<string> report) {
            report?.Invoke(raw?"整理原始点云":"整理定位点云");
            var order=Order();
            int size=cm?2:4;
            var bytes=new byte[(size*3+4)*parts[0]];
            var axes=new[]{Points.X,Points.Y,Points.Z};
            for(int b=0,start=0;b<parts.Length;b++) {
                report?.Invoke((raw?"原始点云":"定位点云")+$" {b+1}/{parts.Length}");
                int n=parts[b];
                for(int k=0;k<3;k++){
                    var a=axes[k];
                    int prev=0;
                    for(int i=0;i<n;i++){
                        float v=a[order[start+i]];
                        int q=cm?(int)Math.Round(v*100.0):new FloatBits{Value=v}.Bits;
                        int d=unchecked(q-prev);
                        for(int j=0;j<size;j++)bytes[(j*3+k)*n+i]=(byte)(d>>(8*j));
                        prev=q;
                    }
                }
                int rgbOffset=size*3*n,r=0,g=0,blue=0;
                for(int i=0;i<n;i++){
                    int index=order[start+i],rgb=Points.Color[index];
                    int red=rgb>>16,green=(rgb>>8)&255,value=rgb&255;
                    bytes[rgbOffset+i]=(byte)(red-r);
                    bytes[rgbOffset+n+i]=(byte)(green-g);
                    bytes[rgbOffset+2*n+i]=(byte)(value-blue);
                    bytes[rgbOffset+3*n+i]=Points.Intensity?[index]??0;
                    r=red;g=green;blue=value;
                }
                embed((raw?"raw":"loc")+b,bytes,rgbOffset+4*n);
                start+=n;
            }
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FloatBits {
            [System.Runtime.InteropServices.FieldOffset(0)]public float Value;
            [System.Runtime.InteropServices.FieldOffset(0)]public int Bits;
        }
    }
}
}
