using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GroundBrush {
public class Map {
    public int W, H, Occupied;
    public byte[] Pixels;
    public double X, Y, Yaw, Resolution, Free, Occ;
    public string FileName, Yaml, Text;
    public bool Negate;
    internal double[] SensorPose;
    internal bool? Indoor;
    public byte Blank => Negate ? (byte)1 : (byte)254;
    public double Probability(byte g) => (Negate ? g : 255 - g) / 255.0;
    public bool IsOccupied(byte g) => Probability(g) > Occ;
    public bool IsFree(byte g) => Probability(g) < Free;
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static double Number(string s) {
        double d;
        if (!double.TryParse(s.Trim(), NumberStyles.Float, Inv, out d) || double.IsNaN(d) || double.IsInfinity(d))
            throw new InvalidDataException("无效数值 " + s);
        return d;
    }
    public static string Sibling(string file, string ext) {
        string stem = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file));
        string[] stems = { stem, Regex.Replace(stem, @"_(bak|backup)$", "", RegexOptions.IgnoreCase) };
        foreach (string name in stems.Distinct()) {
            if (File.Exists(name + ext)) return name + ext;
            if (ext == ".yaml" && File.Exists(name + ".yml")) return name + ".yml";
        }
        return null;
    }
    static string Token(byte[] data, ref int pos) {
        while (pos < data.Length) {
            if (data[pos] == '#') { while (pos < data.Length && data[pos] != 10 && data[pos] != 13) pos++; }
            else if (data[pos] <= 32) pos++;
            else break;
        }
        int start = pos;
        while (pos < data.Length && data[pos] > 32 && data[pos] != '#') pos++;
        if (pos == start) throw new InvalidDataException("PGM 数据不足");
        return Encoding.ASCII.GetString(data, start, pos - start);
    }
    public static Map Load(string file, string yaml = null, string meta = null) {
        var a = new Map { FileName = Path.GetFullPath(file), Yaml = yaml ?? Sibling(file, ".yaml") };
        if (meta == null && a.Yaml == null) throw new InvalidDataException("未找到同名 YAML。请同时选择对应 YAML 或输入地图参数。");
        a.Text = (meta ?? File.ReadAllText(a.Yaml, new UTF8Encoding(false,true))).Replace("\r\n","\n");
        var fields = new Dictionary<string,string>();
        foreach (string line in a.Text.Split('\n')) {
            if(line==SliceSettings.SceneMark+"indoor")a.Indoor=true;
            if(line==SliceSettings.SceneMark+"outdoor")a.Indoor=false;
            if(line.StartsWith(SliceSettings.TransformMark,StringComparison.Ordinal))
                a.SensorPose=SliceSettings.Vector(line.Substring(SliceSettings.TransformMark.Length));
            int k = line.IndexOf(':');
            if (k < 1 || line.TrimStart().StartsWith("#")) continue;
            string key = line.Substring(0,k).Trim();
            if (fields.ContainsKey(key)) throw new InvalidDataException("YAML 重复字段 " + key);
            fields[key] = line.Substring(k+1).Split('#')[0].Trim().Trim('"','\'');
        }
        foreach (var key in new[]{"resolution","origin","occupied_thresh","free_thresh","negate"})
            if (!fields.ContainsKey(key)) throw new InvalidDataException("YAML 缺少 " + key);
        if (fields.ContainsKey("mode") && fields["mode"] != "trinary") throw new InvalidDataException("仅支持 trinary 占据地图。");
        a.Resolution = Number(fields["resolution"]);
        a.Free = Number(fields["free_thresh"]); a.Occ = Number(fields["occupied_thresh"]);
        var xyz = fields["origin"].Trim('[',']').Split(',').Select(Number).ToArray();
        if (xyz.Length!=3 || a.Resolution<=0 || !(0<a.Free && a.Free<a.Occ && a.Occ<1))
            throw new InvalidDataException("请检查 YAML 原点、分辨率和阈值。");
        a.X=xyz[0]; a.Y=xyz[1]; a.Yaw=xyz[2];
        string neg=fields["negate"].ToLowerInvariant();
        if (!new[]{"0","1","true","false"}.Contains(neg)) throw new InvalidDataException("无效的 negate");
        a.Negate=neg=="1" || neg=="true";
        if (!a.IsFree(a.Blank)) throw new InvalidDataException("当前 free_thresh 不支持常规空闲灰度。");
        var bytes = File.ReadAllBytes(file);
        int p=0;
        string type=Token(bytes,ref p);
        a.W=int.Parse(Token(bytes,ref p),Inv); a.H=int.Parse(Token(bytes,ref p),Inv);
        int max=int.Parse(Token(bytes,ref p),Inv);
        if (a.W<=0 || a.H<=0 || (long)a.W*a.H>40000000 || max!=255 || (type!="P5" && type!="P2"))
            throw new InvalidDataException("需要 8 位 P5 或 P2 PGM，最多 4000 万格。");
        int n=a.W*a.H;
        a.Pixels=new byte[n];
        if (type=="P5") {
            if (p+1<bytes.Length && bytes[p]==13 && bytes[p+1]==10 && bytes.Length-p==n+2) p++;
            if (p>=bytes.Length || bytes[p]>32 || bytes.Length-p!=n+1) throw new InvalidDataException("PGM 像素数与尺寸不符。");
            Buffer.BlockCopy(bytes,p+1,a.Pixels,0,n);
        } else {
            for(int i=0;i<n;i++) a.Pixels[i]=byte.Parse(Token(bytes,ref p),Inv);
        }
        a.Occupied=a.Pixels.Count(a.IsOccupied);
        return a;
    }
    internal static string OutputFolder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"output");
    internal const string SourceMark="# GroundBrush map_source ";
    // 初版允许与制图 PCD 同名。导出时即使没有定位云，也不能和旧 PCD 凑成一套。
    internal static bool Taken(string pgm,bool export=false) {
        bool Exists(string path)=>File.Exists(path)||Directory.Exists(path);
        return Exists(pgm)||Exists(Path.ChangeExtension(pgm,".yaml"))||Exists(Path.ChangeExtension(pgm,".yml"))
            ||(export&&Exists(Path.ChangeExtension(pgm,".pcd")));
    }
    internal string NextOutput() {
        string name=Path.GetFileNameWithoutExtension(FileName)+"_ground";
        for(int n=1;;n++){
            string path=Path.Combine(OutputFolder,name+(n==1?"":"_"+n)+".pgm");
            if(!Taken(path,true))return path;
        }
    }
    public void Save(string path,byte[] pixels,string source=null,string loc=null) {
        string pgm=Path.ChangeExtension(Path.GetFullPath(path),".pgm"), yaml=Path.ChangeExtension(pgm,".yaml");
        string pcd=Path.ChangeExtension(pgm,".pcd");
        if (pgm.EndsWith(".roi.pgm",StringComparison.OrdinalIgnoreCase))
            throw new IOException(".roi.pgm 是道路范围文件，请选择普通的 .pgm 文件名。");
        if(string.Equals(Path.GetDirectoryName(pgm),OutputFolder,StringComparison.OrdinalIgnoreCase))
            Directory.CreateDirectory(OutputFolder);
        if(Taken(pgm,source!=null))
            throw new IOException("同名地图或定位点云已存在。请另选新名称，原文件不会被覆盖。");
        if (pixels.Length!=Pixels.Length) throw new InvalidDataException("地图尺寸已改变。");
        string link="image: '"+Path.GetFileName(pgm).Replace("'","''")+"'";
        var re=new Regex(@"(?m)^[ \t]*image[ \t]*:[^\n]*");
        string text=re.IsMatch(Text)?re.Replace(Text,m=>link):link+"\n"+Text;
        // 只记录制图文件名，不带本机路径。重开优化图时不能把同名定位云误当原云。
        text=Regex.Replace(text,"(?m)^"+Regex.Escape(SourceMark)+@"[^\n]*\n?","");
        if(loc!=null)text=SourceMark+Path.GetFileName(source)+"\n"+text;
        string tmp=pgm+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using (var fs=new FileStream(tmp,FileMode.CreateNew)) {
                byte[] head=Encoding.ASCII.GetBytes($"P5\n{W} {H}\n255\n");
                fs.Write(head,0,head.Length); fs.Write(pixels,0,pixels.Length);
            }
            File.WriteAllText(tmp+".yaml",text,new UTF8Encoding(false));
            if(loc!=null){
                File.Copy(loc,tmp+".pcd");
                if(new FileInfo(tmp+".pcd").Length==0)throw new InvalidDataException("定位点云为空，未导出。");
            }
            // 三份文件先写完，最后发布 YAML。失败只撤回本次成功改名的文件。
            bool movedCloud=false;
            File.Move(tmp,pgm);
            try {
                if(loc!=null){File.Move(tmp+".pcd",pcd);movedCloud=true;}
                File.Move(tmp+".yaml",yaml);
            }catch{
                if(movedCloud)File.Delete(pcd);
                File.Delete(pgm);
                throw;
            }
        } finally {
            File.Delete(tmp);File.Delete(tmp+".yaml");File.Delete(tmp+".pcd");
        }
    }
}
public class Cloud {
    public float[] X,Y,Z;
    public int[] Color;
    public int Count => X.Length;
    static byte[] Inflate(byte[] data, int size) {
        var output = new byte[size];
        int i=0,j=0;
        while(i<data.Length) {
            int ctrl=data[i++];
            if(ctrl<32) {
                int len=ctrl+1;
                if(i+len>data.Length || j+len>size) throw new InvalidDataException("PCD 压缩段越界");
                for(int k=0;k<len;k++) output[j++]=data[i++];
            } else {
                int len=ctrl>>5;
                if(len==7 && i<data.Length) len+=data[i++];
                if(i>=data.Length) throw new InvalidDataException("PCD 压缩段缺失");
                int start=j-1-((ctrl&31)<<8)-data[i++]; len+=2;
                if(start<0 || j+len>size) throw new InvalidDataException("PCD 压缩引用无效");
                for(int k=0;k<len;k++) output[j++]=output[start++];
            }
        }
        if(j!=size) throw new InvalidDataException("PCD 解压长度不符");
        return output;
    }
    static string Line(Stream s) {
        var sb=new StringBuilder();
        int b;
        while ((b=s.ReadByte())>=0 && b!=10) {
            if(sb.Length>=65536) throw new InvalidDataException("PCD 行过长");
            sb.Append((char)b);
        }
        if(b<0&&sb.Length==0) throw new EndOfStreamException("PCD 文件不完整");
        return sb.ToString().Trim();
    }
    // 仅展示导出需要反射强度，地图处理仍按原路径读取 XYZ 与颜色。
    internal byte[] Intensity;
    public static Cloud Load(string path) => Load(path,false);
    internal static Cloud Load(string path,bool forViewer) {
        using (var fs=File.OpenRead(path))
        using (var rd=new BinaryReader(fs)) {
            var header=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            while (!header.ContainsKey("DATA")) {
                string l=Line(fs);
                if(l=="" || l.StartsWith("#")) continue;
                var row=l.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                header[row[0]]=row.Skip(1).ToArray();
            }
            foreach (string field in new[]{"FIELDS","SIZE","TYPE","DATA"})
                if (!header.ContainsKey(field)||header[field].Length==0) throw new InvalidDataException("PCD 缺少 "+field);
            int n;
            if(header.ContainsKey("POINTS")&&header["POINTS"].Length==1) n=int.Parse(header["POINTS"][0],Map.Inv);
            else if (header.ContainsKey("WIDTH")&&header.ContainsKey("HEIGHT"))
                n=checked(int.Parse(header["WIDTH"].Single())*int.Parse(header["HEIGHT"].Single()));
            else throw new InvalidDataException("PCD 缺少点数");
            var names=header["FIELDS"]; var types=header["TYPE"];
            var sz=header["SIZE"].Select(int.Parse).ToArray();
            var lengths=header.ContainsKey("COUNT") ? header["COUNT"].Select(int.Parse).ToArray() : Enumerable.Repeat(1,names.Length).ToArray();
            if(n<=0 || n>50000000 || types.Length!=names.Length || sz.Length!=names.Length || lengths.Length!=names.Length ||
               lengths.Any(x=>x<1)||sz.Any(x=>x!=1&&x!=2&&x!=4&&x!=8)) throw new InvalidDataException("PCD 数量或字段规格无效");
            int x=Array.IndexOf(names,"x"),y=Array.IndexOf(names,"y"),z=Array.IndexOf(names,"z");
            if(new[]{x,y,z}.Any(k=>k<0||types[k]!="F"||(sz[k]!=4&&sz[k]!=8)||lengths[k]!=1))
                throw new InvalidDataException("需要浮点 x、y、z 字段。");
            int color=Array.FindIndex(names,s=>s=="rgb"||s=="rgba");
            if(color>=0 && sz[color]!=4) color=-1;
            var offsets=new int[names.Length]; int stride=0;
            string mode=header["DATA"][0].ToLowerInvariant();
            bool ascii=mode=="ascii",packed=mode=="binary_compressed";
            for(int k=0;k<names.Length;k++) {
                offsets[k]=stride;
                stride=checked(stride+lengths[k]*(ascii?1:sz[k]));
            }
            int total=checked(stride*n);
            var pc=new Cloud { X=new float[n],Y=new float[n],Z=new float[n],Color=color<0?null:new int[n] };
            int intensity=forViewer?Array.IndexOf(names,"intensity"):-1;
            if(intensity>=0&&lengths[intensity]==1&&
               (types[intensity]=="F"&&(sz[intensity]==4||sz[intensity]==8)||
                (types[intensity]=="U"||types[intensity]=="I")&&sz[intensity]<=4))pc.Intensity=new byte[n];
            byte Reflect(double value)=>(byte)(value>=255?255:value>0?Math.Round(value):0);
            if (ascii) {
                float parse(string s) => s.Equals("nan",StringComparison.OrdinalIgnoreCase) ? float.NaN : float.Parse(s,Map.Inv);
                for(int i=0;i<n;) {
                    string l=Line(fs);
                    if(l==""||l.StartsWith("#")) continue;
                    string[] f=l.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if(f.Length!=stride) throw new InvalidDataException("PCD 文本列数错误");
                    pc.X[i]=parse(f[offsets[x]]);pc.Y[i]=parse(f[offsets[y]]);pc.Z[i]=parse(f[offsets[z]]);
                    if(pc.Intensity!=null)pc.Intensity[i]=Reflect(parse(f[offsets[intensity]]));
                    if(color>=0) {
                        string value=f[offsets[color]];
                        pc.Color[i]=(types[color]=="F"?BitConverter.ToInt32(BitConverter.GetBytes(parse(value)),0):(int)uint.Parse(value,Map.Inv))&0xffffff;
                    }
                    i++;
                }
            } else {
                byte[] data;
                if(packed) {
                    int compressed=rd.ReadInt32(), unpacked=rd.ReadInt32();
                    if(compressed<=0 || unpacked!=total || compressed>fs.Length-fs.Position)
                        throw new InvalidDataException("PCD 压缩包长与点数不一致");
                    data=Inflate(rd.ReadBytes(compressed),total);
                } else if(mode=="binary") {
                    if(fs.Length-fs.Position<total) throw new InvalidDataException("PCD 数据不足");
                    data=rd.ReadBytes(total);
                } else throw new InvalidDataException("不支持该 PCD 编码");
                void copy(int k, float[] target) {
                    if(packed && sz[k]==4) Buffer.BlockCopy(data,offsets[k]*n,target,0,n*4);
                    else {
                        int j=packed?offsets[k]*n:offsets[k], step=packed?sz[k]:stride;
                        for(int i=0;i<n;i++,j+=step) target[i]=sz[k]==4 ? BitConverter.ToSingle(data,j) : (float)BitConverter.ToDouble(data,j);
                    }
                }
                copy(x,pc.X);copy(y,pc.Y);copy(z,pc.Z);
                if(pc.Intensity!=null) {
                    int k=intensity,j=packed?offsets[k]*n:offsets[k],step=packed?sz[k]:stride;
                    bool signed=types[k]=="I";
                    for(int i=0;i<n;i++,j+=step) {
                        double v;
                        if(types[k]=="F")v=sz[k]==4?BitConverter.ToSingle(data,j):BitConverter.ToDouble(data,j);
                        else if(sz[k]==1)v=signed?(int)(sbyte)data[j]:data[j];
                        else if(sz[k]==2)v=signed?(int)BitConverter.ToInt16(data,j):BitConverter.ToUInt16(data,j);
                        else v=signed?(double)BitConverter.ToInt32(data,j):BitConverter.ToUInt32(data,j);
                        pc.Intensity[i]=Reflect(v);
                    }
                }
                if(color>=0) {
                    int j=packed?offsets[color]*n:offsets[color], step=packed?4*lengths[color]:stride;
                    for(int i=0;i<n;i++,j+=step) pc.Color[i]=BitConverter.ToInt32(data,j)&0xffffff;
                }
            }
            return pc;
        }
    }
}
}
