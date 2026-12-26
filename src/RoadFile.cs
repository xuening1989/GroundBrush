using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
namespace GroundBrush {
public sealed class RoadFile {
    public string FileName { get; private set; }
    enum Source { Generated, Existing, Imported, Edited, Saved }
    Source source;
    public string Origin=>source switch {
        Source.Generated=>"自动生成",Source.Existing=>"已有范围",Source.Imported=>"已导入",
        Source.Edited=>"手改范围",Source.Saved=>"已保存",_=>throw new InvalidOperationException()
    };
    public bool Imported=>source==Source.Imported;
    internal bool Automatic=>source==Source.Generated||source==Source.Existing;
    readonly Analysis data;
    readonly string mark;
    const string Prefix="# GroundBrushROI 2 ";
    RoadFile(Analysis a) {
        data=a;
        // 在 PGM 注释中绑定生成依据。换场地、改坐标或更换点云后不会套用同名旧范围。
        using(var hash=SHA256.Create()) {
            string Id(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
            string Input(string path) {
                if(path==null)return "-";
                using(var stream=File.OpenRead(path))return Id(hash.ComputeHash(stream));
            }
            var m=a.Map;
            string geometry=FormattableString.Invariant($"{m.W} {m.H} {m.Resolution:R} {m.X:R} {m.Y:R} {m.Yaw:R} {m.Negate} {m.Free:R} {m.Occ:R}");
            if(m.SensorPose!=null)geometry+=" "+SliceSettings.Format(m.SensorPose);
            string key=Id(hash.ComputeHash(Encoding.ASCII.GetBytes(geometry+" "+Id(hash.ComputeHash(m.Pixels))+" "+Input(a.Source)+" "+Input(a.Detail))));
            mark=Prefix+key;
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"roi");
            Directory.CreateDirectory(folder);
            string stem=Path.Combine(folder,Path.GetFileNameWithoutExtension(m.FileName));
            FileName=stem+".roi.pgm";
            if(File.Exists(FileName)&&!Matches(Tag(FileName)))FileName=stem+"_"+key.Substring(0,12)+".roi.pgm";
        }
    }
    static string Tag(string file) {
        using(var reader=new StreamReader(file,Encoding.ASCII,false,256)) {
            if(reader.ReadLine()!="P5")return "";
            int i=0;
            var b=new StringBuilder();
            while(i++<160) {
                int c=reader.Read();
                if(c<0||c==10||c==13)break;
                b.Append((char)c);
            }
            return b.ToString();
        }
    }
    bool Matches(string tag)=>tag.StartsWith(mark+" ",StringComparison.Ordinal);
    byte[] Read(string file) {
        var m=Map.Load(file,null,data.Map.Text);
        if(m.W!=data.W||m.H!=data.H||m.Pixels.Any(v=>v!=0&&v!=255))
            throw new InvalidDataException("道路范围必须与地图尺寸一致，白色 255 允许，黑色 0 保留。");
        return m.Pixels;
    }
    public static RoadFile Open(Analysis a,string imported) {
        var file=new RoadFile(a);
        if(imported!=null) {
            string tag=Tag(imported);
            if(tag.StartsWith(Prefix,StringComparison.Ordinal)&&!file.Matches(tag))
                throw new InvalidDataException("该范围的地图、坐标或点云与当前输入不同。请打开对应地图或重新生成范围。");
            a.SetRange(file.Read(imported));
            file.source=Source.Imported;
        } else if(File.Exists(file.FileName)) {
            string tag=Tag(file.FileName);
            if(!file.Matches(tag))throw new InvalidDataException("同名范围文件不匹配，未覆盖。请保留并改名后重新打开。");
            if(tag.EndsWith(" manual",StringComparison.Ordinal)){
                a.SetRange(file.Read(file.FileName));
                file.source=Source.Edited;
            }else if(tag==file.AutoTag&&file.Read(file.FileName).SequenceEqual(a.Generated)){
                file.source=Source.Existing;
            }else if(tag==file.mark+" auto"||tag==file.mark+" indoor auto"){
                // 车身变化可能改变补清结果。只刷新自动范围，保留手改和显式导入。
                file.Save(false,tag);
            }else throw new IOException("未识别的范围标记，未覆盖。");
        } else file.Save(false);
        return file;
    }
    // 自动蒙版按场景生成。旧版未标场景的自动范围属于室外，手改和显式导入仍优先。
    string AutoTag=>mark+(data.Indoor?" indoor auto":" auto");
    public void Save(bool edited) => Save(edited,null);
    void Save(bool edited,string previousTag) {
        string tmp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var f=new FileStream(tmp,FileMode.CreateNew)) {
                byte[] h=Encoding.ASCII.GetBytes($"P5\n{(edited?mark+" manual":AutoTag)}\n{data.W} {data.H}\n255\n");
                f.Write(h,0,h.Length);f.Write(data.Allowed,0,data.Allowed.Length);
            }
            if(File.Exists(FileName)){
                string old=Tag(FileName);
                if(!Matches(old)||(!edited&&old!=previousTag))throw new IOException("道路范围文件已变化，请重新打开核对。");
                File.Replace(tmp,FileName,null);
            }else File.Move(tmp,FileName);
            source=edited?Source.Saved:Source.Generated;
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
}
}
