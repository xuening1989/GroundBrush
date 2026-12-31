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
    internal int Layer,LayerCount;
    internal string SourceName;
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
    internal static Map Metadata(string file, string yaml = null, string meta = null) {
        var a = new Map { FileName = Path.GetFullPath(file), Yaml = yaml ?? Sibling(file, ".yaml") };
        if (meta == null && a.Yaml == null) throw new InvalidDataException("未找到同名 YAML。请同时选择对应 YAML 或输入地图参数。");
        a.Text = (meta ?? File.ReadAllText(a.Yaml, new UTF8Encoding(false,true))).Replace("\r\n","\n");
        var fields = new Dictionary<string,string>();
        foreach (string line in a.Text.Split('\n')) {
            if(line.StartsWith(SourceMark,StringComparison.Ordinal))a.SourceName=line.Substring(SourceMark.Length);
            if(line==SliceSettings.SceneMark+"indoor")a.Indoor=true;
            if(line==SliceSettings.SceneMark+"outdoor")a.Indoor=false;
            if(line.StartsWith(GroundLayers.Mark,StringComparison.Ordinal)){
                var id=line.Substring(GroundLayers.Mark.Length).Split('/');
                if(id.Length!=2||!int.TryParse(id[0],out a.Layer)||!int.TryParse(id[1],out a.LayerCount)||
                   a.Layer<=0||a.Layer>a.LayerCount||a.LayerCount<2)throw new InvalidDataException("分层地图标记无效。");
            }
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
        return a;
    }
    public static Map Load(string file, string yaml = null, string meta = null) {
        var a=Metadata(file,yaml,meta);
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
    // 旧分层图只带层号。完整匹配批次和层号，避免把相似场地名当作同一份原云。
    internal bool MatchesSource(string source) {
        if(SourceName!=null)return string.Equals(SourceName,Path.GetFileName(source),StringComparison.OrdinalIgnoreCase);
        string stem=Regex.Escape(Path.GetFileNameWithoutExtension(source));
        string level=Layer>0?$"_L{Layer:D2}":"";
        return Regex.IsMatch(Path.GetFileNameWithoutExtension(FileName),
            "^"+stem+@"(?:_\d+)?"+level+@"(?:_ground(?:_\d+)?)+$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    internal string Batch {
        get {
            string name=Path.GetFileNameWithoutExtension(FileName),suffix=$"_L{Layer:D2}_ground";
            return Layer>0&&name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-suffix.Length):name;
        }
    }
    internal static Map[] Saved(string source,string current=null) {
        var folders=new[]{OutputFolder,current==null?null:Path.GetDirectoryName(current)}.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        var saved=new List<Map>();
        foreach(string folder in folders)foreach(string file in Directory.EnumerateFiles(folder,"*.pgm")){
            if(file.EndsWith(".roi.pgm",StringComparison.OrdinalIgnoreCase))continue;
            string yaml=Sibling(file,".yaml");
            if(yaml==null)continue;
            Map m;
            try{m=Metadata(file,yaml);}
            catch(Exception e)when(e is InvalidDataException||e is IOException||e is UnauthorizedAccessException||
                                   e is FormatException||e is DecoderFallbackException){continue;}
            if(source==null||string.Equals(file,current,StringComparison.OrdinalIgnoreCase)||m.MatchesSource(source))
                saved.Add(m);
        }
        // 修改时间只用于显示顺序。每一批从低到高，返回时按当前路径选中。
        return saved.GroupBy(m=>Path.Combine(Path.GetDirectoryName(m.FileName),m.Batch),StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(batch=>batch.Max(m=>File.GetLastWriteTimeUtc(m.FileName)))
            .SelectMany(batch=>batch.OrderBy(m=>m.Layer)).ToArray();
    }
    // 初版允许与制图 PCD 同名。导出时即使没有定位云，也不能和旧 PCD 凑成一套。
    internal static bool Taken(string pgm,bool export=false,string terrainFolder=null) {
        bool Exists(string path)=>File.Exists(path)||Directory.Exists(path);
        return Exists(pgm)||Exists(Path.ChangeExtension(pgm,".yaml"))||Exists(Path.ChangeExtension(pgm,".yml"))
            ||(export&&(Exists(Path.ChangeExtension(pgm,".pcd"))||Exists(TerrainMap.PathFor(pgm,terrainFolder))));
    }
    internal string NextOutput() {
        string name=Path.GetFileNameWithoutExtension(FileName)+"_ground";
        for(int n=1;;n++){
            string path=Path.Combine(OutputFolder,name+(n==1?"":"_"+n)+".pgm");
            if(!Taken(path,true))return path;
        }
    }
    public void Save(string path,byte[] pixels,string source=null,string loc=null,System.Drawing.Bitmap terrain=null,string terrainFolder=null) {
        string pgm=Path.ChangeExtension(Path.GetFullPath(path),".pgm"), yaml=Path.ChangeExtension(pgm,".yaml");
        string pcd=Path.ChangeExtension(pgm,".pcd");
        if (pgm.EndsWith(".roi.pgm",StringComparison.OrdinalIgnoreCase))
            throw new IOException(".roi.pgm 是道路范围文件，请选择普通的 .pgm 文件名。");
        if(string.Equals(Path.GetDirectoryName(pgm),OutputFolder,StringComparison.OrdinalIgnoreCase))
            Directory.CreateDirectory(OutputFolder);
        if(Taken(pgm,source!=null,terrainFolder))
            throw new IOException("同名地图或定位点云已存在。请另选新名称，原文件不会被覆盖。");
        if (pixels.Length!=Pixels.Length) throw new InvalidDataException("地图尺寸已改变。");
        string link="image: '"+Path.GetFileName(pgm).Replace("'","''")+"'";
        var re=new Regex(@"(?m)^[ \t]*image[ \t]*:[^\n]*");
        string text=re.IsMatch(Text)?re.Replace(Text,m=>link):link+"\n"+Text;
        // 只记录制图文件名，不带本机路径。重开优化图时不能把同名定位云误当原云。
        text=Regex.Replace(text,"(?m)^"+Regex.Escape(SourceMark)+@"[^\n]*\n?","");
        if(loc!=null||source!=null&&(Layer>0||terrainFolder!=null))text=SourceMark+Path.GetFileName(source)+"\n"+text;
        string suffix="."+Guid.NewGuid().ToString("N")+".tmp";
        string tmp=pgm+suffix,png=terrain==null?null:TerrainMap.PathFor(pgm,terrainFolder);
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
            if(png!=null) {
                Directory.CreateDirectory(Path.GetDirectoryName(png));
                terrain.Save(png+suffix,System.Drawing.Imaging.ImageFormat.Png);
            }
            // 分目录写临时文件，最后发布 YAML。失败只撤回本次成功改名的文件。
            bool movedCloud=false,movedImage=false;
            File.Move(tmp,pgm);
            try {
                if(loc!=null){File.Move(tmp+".pcd",pcd);movedCloud=true;}
                if(png!=null){File.Move(png+suffix,png);movedImage=true;}
                File.Move(tmp+".yaml",yaml);
            }catch{
                if(movedImage)File.Delete(png);
                if(movedCloud)File.Delete(pcd);
                File.Delete(pgm);
                throw;
            }
        } finally {
            File.Delete(tmp);File.Delete(tmp+".yaml");File.Delete(tmp+".pcd");
            if(png!=null&&File.Exists(png+suffix))File.Delete(png+suffix);
        }
    }
}
public class Cloud {
    public float[] X,Y,Z;
    public int[] Color;
    public int Count => X.Length;
    // LZF 的回溯距离最多 8192 字节，最长一次引用为 264 字节。跨字段也要保留这段历史。
    sealed class Lzf {
        const int Back=8192, Chunk=65536;
        readonly Stream stream;
        readonly byte[] input=new byte[Chunk],window=new byte[Back+Chunk+264];
        long remaining;
        int pos,limit,first=Back,last=Back;
        internal Lzf(Stream s,uint compressed){stream=s;remaining=compressed;}
        internal bool Done=>remaining==0&&pos==limit&&first==last;
        int Next(){
            if(pos==limit){
                limit=stream.Read(input,0,(int)Math.Min(remaining,input.Length));
                if(limit==0)throw new InvalidDataException("PCD 压缩数据提前结束，请检查文件是否完整。");
                remaining-=limit;pos=0;
            }
            return input[pos++];
        }
        void Decode(){
            // 首块没有历史字节。后续块开始前，上一个窗口已经包含至少 Back 字节。
            int earliest=last==Back?Back:0;
            Buffer.BlockCopy(window,last-Back,window,0,Back);
            first=last=Back;
            do{
                int ctrl=Next();
                if(ctrl<32){
                    for(int j=0;j<=ctrl;j++)window[last++]=(byte)Next();
                }else{
                    int len=ctrl>>5;
                    if(len==7)len+=Next();
                    int start=last-1-((ctrl&31)<<8)-Next();
                    if(start<earliest)throw new InvalidDataException("PCD 压缩引用无效，请检查文件是否损坏。");
                    for(int j=0;j<len+2;j++)window[last++]=window[start++];
                }
            }while(last<Back+Chunk&&(pos<limit||remaining>0));
        }
        internal void Read(byte[] dst,int count){
            for(int i=0;i<count;){
                if(first==last)Decode();
                int take=Math.Min(count-i,last-first);
                Buffer.BlockCopy(window,first,dst,i,take);
                i+=take;first+=take;
            }
        }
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
    internal byte[] Intensity;
    string source;
    long fileLength;
    DateTime modified;
    bool viewerFields;

    public static Cloud Load(string path)=>Load(path,false);
    // 只在同一次制图流程内传递原云。文件有变化、使用变换坐标或需要补读强度时重新读取。
    internal static Cloud Load(string path,bool forViewer,Cloud prepared=null) {
        var file=new FileInfo(path);
        using(var fs=file.OpenRead())
        using(var rd=new BinaryReader(fs)) {
            if(prepared!=null&&string.Equals(prepared.source,file.FullName,StringComparison.OrdinalIgnoreCase)&&
                prepared.fileLength==fs.Length&&prepared.modified==file.LastWriteTimeUtc&&(!forViewer||prepared.viewerFields))
                return prepared;
            var header=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            while(!header.ContainsKey("DATA")){
                string l=Line(fs);
                if(l==""||l.StartsWith("#"))continue;
                var row=l.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                header[row[0]]=row.Skip(1).ToArray();
            }
            foreach(string field in new[]{"FIELDS","SIZE","TYPE","DATA"})
                if(!header.ContainsKey(field)||header[field].Length==0)throw new InvalidDataException("PCD 缺少 "+field);
            int Positive(string value,string key) {
                if(!long.TryParse(value,NumberStyles.Integer,Map.Inv,out long i)||i<1)
                    throw new InvalidDataException($"PCD {key} 需要有效的正整数，实际为 {value}。");
                if(i>int.MaxValue)throw new InvalidDataException($"PCD {key} 为 {i:N0}，超出单云索引范围，请分区导出。");
                return (int)i;
            }
            int Dimension(string key){
                if(!header.TryGetValue(key,out var items)||items.Length!=1)
                    throw new InvalidDataException($"PCD 缺少有效的 {key}。");
                return Positive(items[0],key);
            }
            long count=header.ContainsKey("POINTS")?Dimension("POINTS"):(long)Dimension("WIDTH")*Dimension("HEIGHT");
            if(count>int.MaxValue)throw new InvalidDataException($"PCD 共 {count:N0} 点，超出单云索引范围，请按区域分割。");
            int n=(int)count;
            var names=header["FIELDS"];var types=header["TYPE"];
            var sz=header["SIZE"].Select(s=>Positive(s,"SIZE")).ToArray();
            var lengths=header.ContainsKey("COUNT")?header["COUNT"].Select(s=>Positive(s,"COUNT")).ToArray():Enumerable.Repeat(1,names.Length).ToArray();
            if(types.Length!=names.Length||sz.Length!=names.Length||lengths.Length!=names.Length)
                throw new InvalidDataException($"PCD 字段数量不匹配，FIELDS {names.Length}、SIZE {sz.Length}、TYPE {types.Length}、COUNT {lengths.Length}。");
            if(sz.Any(s=>s!=1&&s!=2&&s!=4&&s!=8))throw new InvalidDataException("PCD SIZE 仅支持 1、2、4 或 8 字节。");
            int x=Array.IndexOf(names,"x"),y=Array.IndexOf(names,"y"),z=Array.IndexOf(names,"z");
            if(new[]{x,y,z}.Any(k=>k<0||types[k]!="F"||(sz[k]!=4&&sz[k]!=8)||lengths[k]!=1))
                throw new InvalidDataException("需要浮点 x、y、z 字段。");
            int color=Array.FindIndex(names,s=>s=="rgb"||s=="rgba");
            if(color>=0&&sz[color]!=4)color=-1;
            int intensity=forViewer?Array.IndexOf(names,"intensity"):-1;
            bool reflect=intensity>=0&&lengths[intensity]==1&&
                (types[intensity]=="F"&&(sz[intensity]==4||sz[intensity]==8)||
                 (types[intensity]=="U"||types[intensity]=="I")&&sz[intensity]<=4);
            string mode=header["DATA"][0].ToLowerInvariant();
            bool ascii=mode=="ascii",packed=mode=="binary_compressed";
            var offsets=new int[names.Length];
            int stride=0;
            for(int k=0;k<names.Length;k++){
                offsets[k]=stride;
                long end=stride+(long)lengths[k]*(ascii?1:sz[k]);
                if(end>int.MaxValue)throw new InvalidDataException("PCD 单点字段过长，请检查 SIZE 和 COUNT。");
                stride=(int)end;
            }
            // 必须先核对实际负载再分配数组。PCD 压缩头的两个长度都是无符号 32 位数。
            long total=(long)stride*n,available=fs.Length-fs.Position;
            Lzf decoder=null;
            if(packed){
                if(total>uint.MaxValue)throw new InvalidDataException($"PCD 解压后需要 {total:N0} 字节，超出 binary_compressed 长度字段。请用原始数据导出为 binary 或分区保存。");
                if(available<8)throw new InvalidDataException("PCD 压缩长度头不完整。");
                uint compressed=rd.ReadUInt32(),unpacked=rd.ReadUInt32();
                // 最长的引用用 3 字节生成 264 字节，先排除不可能的长度，避免错误头部耗尽内存。
                if(compressed==0||compressed>available-8||total!=unpacked||total>88L*compressed)
                    throw new InvalidDataException($"PCD 压缩长度与点数不符。{n:N0} 点应解压为 {total:N0} 字节，头部声明 {unpacked:N0} 字节，压缩段声明 {compressed:N0} 字节，实际可读 {available-8:N0} 字节。");
                decoder=new Lzf(fs,compressed);
            }else if(mode=="binary"){
                if(available<total)throw new InvalidDataException($"PCD 二进制数据不完整。{n:N0} 点需要 {total:N0} 字节，实际只有 {available:N0} 字节。");
            }else if(ascii){
                if(available<total*2-1)throw new InvalidDataException($"PCD 文本数据不足，请核对声明的 {n:N0} 点和列数。");
            }else throw new InvalidDataException("不支持的 PCD 编码 "+mode+"。请使用 ascii、binary 或 binary_compressed。");

            long bytes=(long)n*(12+(color>=0?4:0)+(reflect?1:0));
            Cloud pc;
            try {
                using(var memory=new System.Runtime.MemoryFailPoint((int)((bytes+1048575)/1048576)))
                    pc=new Cloud{X=new float[n],Y=new float[n],Z=new float[n],Color=color<0?null:new int[n],
                        Intensity=reflect?new byte[n]:null,source=file.FullName,fileLength=fs.Length,
                        modified=file.LastWriteTimeUtc,viewerFields=forViewer};
            }catch(OutOfMemoryException e){
                throw new InvalidDataException($"无法为 {file.Name} 分配内存。{n:N0} 点仅点数组就需要 {bytes/1073741824.0:F2} GiB。请关闭其他程序或将原云按区域分割。",e);
            }
            byte Reflect(double value)=>(byte)(value>=255?255:value>0?Math.Round(value):0);
            if(ascii){
                for(int i=0;i<n;){
                    string l=Line(fs);
                    if(l==""||l.StartsWith("#"))continue;
                    string[] f=l.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if(f.Length!=stride)throw new InvalidDataException($"PCD 第 {i+1:N0} 点应有 {stride} 列，实际为 {f.Length} 列。");
                    float Value(int field){
                        string s=f[offsets[field]];
                        if(s.Equals("nan",StringComparison.OrdinalIgnoreCase))return float.NaN;
                        if(float.TryParse(s,NumberStyles.Float,Map.Inv,out float value))return value;
                        throw new InvalidDataException($"PCD 第 {i+1:N0} 点的 {names[field]} 数值无效。");
                    }
                    pc.X[i]=Value(x);pc.Y[i]=Value(y);pc.Z[i]=Value(z);
                    if(reflect)pc.Intensity[i]=Reflect(Value(intensity));
                    if(color>=0){
                        if(types[color]=="F")pc.Color[i]=BitConverter.ToInt32(BitConverter.GetBytes(Value(color)),0)&0xffffff;
                        else if(uint.TryParse(f[offsets[color]],NumberStyles.Integer,Map.Inv,out uint rgb))pc.Color[i]=(int)rgb&0xffffff;
                        else throw new InvalidDataException($"PCD 第 {i+1:N0} 点的颜色值无效。");
                    }
                    i++;
                }
                return pc;
            }

            // binary 按点交错，压缩数据按字段排列。两者共用一个块，块内偏移不随文件长度增长。
            var data=new byte[(int)Math.Min(total,Math.Max(1024*1024,stride))];
            for(int field=0;field<(packed?names.Length:1);field++){
                int step=packed?sz[field]*lengths[field]:stride;
                int Offset(int k)=>packed?0:offsets[k];
                for(int first=0;first<n;){
                    int take=Math.Min(n-first,data.Length/step),size=take*step;
                    if(packed)decoder.Read(data,size);
                    else for(int i=0;i<size;){
                        int got=fs.Read(data,i,size-i);
                        if(got==0)throw new EndOfStreamException("PCD 二进制数据提前结束。");
                        i+=got;
                    }
                    void CopyAxis(int k,float[] target) {
                        if(packed&&field!=k)return;
                        if(step==4&&sz[k]==4)Buffer.BlockCopy(data,0,target,first*4,size);
                        else for(int i=0,j=Offset(k);i<take;i++,j+=step)
                            target[first+i]=sz[k]==4?BitConverter.ToSingle(data,j):(float)BitConverter.ToDouble(data,j);
                    }
                    CopyAxis(x,pc.X);CopyAxis(y,pc.Y);CopyAxis(z,pc.Z);
                    if(color>=0&&(!packed||field==color))
                        for(int i=0,j=Offset(color);i<take;i++,j+=step)pc.Color[first+i]=BitConverter.ToInt32(data,j)&0xffffff;
                    if(reflect&&(!packed||field==intensity)){
                        int k=intensity;
                        bool signed=types[k]=="I";
                        for(int i=0,j=Offset(k);i<take;i++,j+=step){
                            double v;
                            if(types[k]=="F")v=sz[k]==4?BitConverter.ToSingle(data,j):BitConverter.ToDouble(data,j);
                            else if(sz[k]==1)v=signed?(int)(sbyte)data[j]:data[j];
                            else if(sz[k]==2)v=signed?(int)BitConverter.ToInt16(data,j):BitConverter.ToUInt16(data,j);
                            else v=signed?(double)BitConverter.ToInt32(data,j):BitConverter.ToUInt32(data,j);
                            pc.Intensity[first+i]=Reflect(v);
                        }
                    }
                    first+=take;
                }
            }
            if(packed&&!decoder.Done)throw new InvalidDataException("PCD 解压数据比字段声明的长度更长。");
            return pc;
        }
    }
}
}
