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
    internal static string PathFor(string pgm)=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
        "roi",Path.GetFileNameWithoutExtension(pgm)+".roi.pgm");
    RoadFile(Analysis a,Map exported=null,MapBatch batch=null) {
        data=a;
        // 在 PGM 注释中绑定生成依据。换场地、改坐标或更换点云后不会套用同名旧范围。
        using(var hash=SHA256.Create()) {
            string Id(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
            string Input(string path) {
                if(path==null)return "-";
                using(var stream=File.OpenRead(path))return Id(hash.ComputeHash(stream));
            }
            string clouds=Input(a.Source)+" "+Input(a.Detail);
            string Key(Map map){
                string geometry=FormattableString.Invariant($"{map.W} {map.H} {map.Resolution:R} {map.X:R} {map.Y:R} {map.Yaw:R} {map.Negate} {map.Free:R} {map.Occ:R}");
                if(map.SensorPose!=null)geometry+=" "+SliceSettings.Format(map.SensorPose);
                if(map.Layer>0)geometry+=$" layer {map.Layer}/{map.LayerCount}";
                return Id(hash.ComputeHash(Encoding.ASCII.GetBytes(geometry+" "+Id(hash.ComputeHash(map.Pixels))+" "+clouds)));
            }
            var m=exported??a.Map;
            string key=Key(m);
            mark=Prefix+key;
            FileName=PathFor(m.FileName);
            if(batch!=null){
                // 重新切图允许栅格尺寸变化，用旧图和本次点云核对原范围的来源。
                if(batch.Replace&&File.Exists(FileName)){
                    string previous=exported==null?batch.Initial[0]:batch.Output[m.Layer-1];
                    if(!File.Exists(previous)||!Tag(FileName).StartsWith(Prefix+Key(Map.Load(previous))+" ",StringComparison.Ordinal))
                        throw new InvalidDataException("旧范围与制图点云或地图不符。请核对原云或选择另存一份。");
                }
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            if(File.Exists(FileName)&&!Matches(Tag(FileName))){
                FileName=FileName.Substring(0,FileName.Length-".roi.pgm".Length)+"_"+key.Substring(0,12)+".roi.pgm";
                if(m.Layer>0&&exported==null&&!File.Exists(FileName))
                    throw new InvalidDataException("原始点云或分层地图与已保存的道路范围不符。请核对 PCD、PGM 和 YAML。");
            }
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
    // 分层导出先在初版上判路。范围绑定到最终像素，重开时不依赖已擦掉的地面回波重新判路。
    internal static RoadFile SaveNew(Analysis a,MapBatch batch,Map exported=null) {
        var file=new RoadFile(a,exported,batch);
        string target=file.FileName;
        file.FileName=batch.Stage(target);
        file.Save(false,null,exported!=null);
        file.FileName=target;
        return file;
    }
    public static RoadFile Open(Analysis a,string imported,bool saveAutomatic=true) {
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
            }else if(a.Map.Layer>0&&tag==file.mark+" layer"){
                file.Read(file.FileName).CopyTo(a.Generated,0);
                a.SetRange(a.Generated);
                file.source=Source.Existing;
            }else if(tag==file.AutoTag&&file.Read(file.FileName).SequenceEqual(a.Generated)){
                file.source=Source.Existing;
            }else if(tag==file.mark+" auto"||tag==file.mark+" indoor auto"){
                // 车身变化可能改变补清结果。只刷新自动范围，保留手改和显式导入。
                if(saveAutomatic)file.Save(false,tag);
            }else throw new IOException("未识别的范围标记，未覆盖。");
        } else if(saveAutomatic)file.Save(false);
        return file;
    }
    // 自动蒙版按场景生成。旧版未标场景的自动范围属于室外，手改和显式导入仍优先。
    string AutoTag=>mark+(data.Indoor?" indoor auto":" auto");
    public void Save(bool edited) => Save(edited,null);
    void Save(bool edited,string previousTag,bool layer=false) {
        string tmp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var f=new FileStream(tmp,FileMode.CreateNew)) {
                string tag=edited?mark+" manual":layer?mark+" layer":AutoTag;
                byte[] h=Encoding.ASCII.GetBytes($"P5\n{tag}\n{data.W} {data.H}\n255\n");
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
