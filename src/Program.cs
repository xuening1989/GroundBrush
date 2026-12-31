using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Globalization;
[assembly: AssemblyTitle("GroundBrush 地面涂抹")]
[assembly: AssemblyProduct("GroundBrush")]
[assembly: AssemblyVersion("3.5.14.0")]
[assembly: InternalsVisibleTo("GroundBrush.Tests")]

namespace GroundBrush {
public sealed class Inputs {
    public string Pgm, Pcd, Yaml, Detail, Custom, Scope;
    public bool Single;
    internal bool SavedMap;
    internal Cloud Prepared;
    internal static Inputs FromSaved(Map map,string source,bool single) {
        // 分层图不绑定整场的定位云。只在 map 下找到唯一匹配的制图原云时自动选取。
        if(source==null&&map.Layer>0&&Directory.Exists(Slicer.Folder)){
            var paths=new[]{Slicer.Folder}.Concat(Directory.EnumerateDirectories(Slicer.Folder))
                .SelectMany(dir=>Directory.EnumerateFiles(dir,"*.pcd")).Where(map.MatchesSource).Take(2).ToArray();
            if(paths.Length==1)source=paths[0];
        }
        var input=source==null&&map.Layer==0?Parse(new[]{map.FileName}):
            new Inputs{Pgm=map.FileName,Yaml=map.Yaml,Pcd=source};
        input.SavedMap=true;
        input.Single=single||map.Layer>0;
        return input;
    }
    public static Inputs Parse(string[] files) {
        var p=new Inputs{Single=files.Contains("--single")};
        if(p.Single)files=files.Where(s=>s!="--single").ToArray();
        if(files.Length==1 && Directory.Exists(files[0])) {
            var maps=Directory.EnumerateFiles(files[0],"*.pgm")
                .Where(f=>!f.EndsWith(".roi.pgm",StringComparison.OrdinalIgnoreCase)).Take(3).ToArray();
            // 同场地从 loc 改用原云制图时保留旧图。只在两幅图和两份点云严格同名配对时优先原云。
            if(maps.Length==2){
                string dense=maps.OrderBy(s=>s.Length).First();
                if(maps.Contains(Path.ChangeExtension(dense,null)+"_loc.pgm",StringComparer.OrdinalIgnoreCase)&&
                   maps.All(f=>File.Exists(Path.ChangeExtension(f,".pcd"))))maps=new[]{dense};
            }
            if(maps.Length>1)throw new InvalidDataException("此文件夹包含多张地图，请直接选择其中一张 PGM。");
            files=maps.Length==1?maps:new[]{SlicePair.Open(files[0],p.Single).Preferred};
        }
        foreach(string name in files) {
            string file=Path.GetFullPath(name);
            switch(Path.GetExtension(file).ToLowerInvariant()) {
                case ".pgm":
                    if(file.EndsWith(".roi.pgm",StringComparison.OrdinalIgnoreCase)) {
                        if(p.Scope!=null)throw new InvalidDataException("请只选择一份道路范围。");
                        p.Scope=file;break;
                    }
                    if(p.Pgm!=null)throw new InvalidDataException("每次只能选择一张 PGM。");
                    p.Pgm=file;break;
                case ".pcd":
                    if(p.Pcd==null)p.Pcd=file;
                    else if(p.Detail==null)p.Detail=file;
                    else throw new InvalidDataException("最多选择一份制图点云和一份同源密集点云。");
                    break;
                case ".yaml":case ".yml":
                    if(p.Yaml!=null)throw new InvalidDataException("请只选择一份 YAML。");
                    p.Yaml=file;break;
                default:throw new InvalidDataException("请选择 PGM、PCD 和可选的 YAML。");
            }
        }
        if(p.Pgm==null&&p.Pcd!=null)p.Pgm=Map.Sibling(p.Pcd,".pgm")??(p.Detail==null?null:Map.Sibling(p.Detail,".pgm"));
        if(p.Pgm!=null){
            if(p.Pcd==null)p.Pcd=Map.Sibling(p.Pgm,".pcd");
            if(p.Yaml==null)p.Yaml=Map.Sibling(p.Pgm,".yaml");
        }
        if(p.Detail!=null && (p.Pcd.Equals(p.Detail,StringComparison.OrdinalIgnoreCase)||p.Single))
            throw new InvalidDataException("请检查重复点云或单点云选项。");
        if(p.Detail!=null){
            bool Matches(string f)=>p.Pgm!=null&&string.Equals(Path.GetFileNameWithoutExtension(f),
                Path.GetFileNameWithoutExtension(p.Pgm),StringComparison.OrdinalIgnoreCase);
            if(Matches(p.Detail)||(!Matches(p.Pcd)&&new FileInfo(p.Detail).Length<new FileInfo(p.Pcd).Length)){
                string t=p.Detail;p.Detail=p.Pcd;p.Pcd=t;
            }
            if(Matches(p.Pcd)&&string.Equals(Path.ChangeExtension(p.Pcd,null)+"_loc.pcd",p.Detail,StringComparison.OrdinalIgnoreCase))
                p.Detail=null;
        }
        if(p.Yaml!=null&&p.Pgm!=null&&string.Equals(p.Pcd,Path.ChangeExtension(p.Pgm,".pcd"),StringComparison.OrdinalIgnoreCase)){
            var mark=File.ReadLines(p.Yaml,Encoding.UTF8).FirstOrDefault(s=>s.StartsWith(Map.SourceMark,StringComparison.Ordinal));
            if(mark!=null){
                string name=mark.Substring(Map.SourceMark.Length);
                p.Pcd=string.Equals(Path.GetFileName(p.Detail),name,StringComparison.OrdinalIgnoreCase)?p.Detail:OriginalCloud(name,p.Pcd);
                p.Detail=null;
            }
        }
        return p;
    }
    bool InMapFolder => string.Equals(Path.GetFileName(Path.GetDirectoryName(Pgm)),"map",StringComparison.OrdinalIgnoreCase);
    // 只匹配常用制图目录内的同一份定位点云，不能按文件时间或尺寸猜场地。
    string FindDetail() {
        string dir=Path.GetDirectoryName(Pcd);
        if(Pcd.EndsWith("_loc.pcd",StringComparison.OrdinalIgnoreCase)) {
            string other=Pcd.Substring(0,Pcd.Length-8)+".pcd";
            if(File.Exists(other))return other;
        }
        if(InMapFolder && string.Equals(Path.GetDirectoryName(Pgm),dir,StringComparison.OrdinalIgnoreCase)) {
            // 便携目录中的 map 与上级制图项目共享同源点云，仍逐字节核对定位文件。
            string local=MatchDetail(dir);
            if(local!=null)return local;
            dir=Path.GetDirectoryName(dir);
        } else if(!string.Equals(Path.GetFileName(dir),"output",StringComparison.OrdinalIgnoreCase))return null;
        return MatchDetail(dir);
    }
    string MatchDetail(string dir) {
        if(string.IsNullOrEmpty(dir)||string.IsNullOrEmpty(Path.GetDirectoryName(dir)))return null;
        string input=Path.Combine(Path.GetDirectoryName(dir),"input");
        if(!Directory.Exists(input))return null;
        foreach(string loc in Directory.EnumerateFiles(input,"*_loc.pcd")) {
            string full=loc.Substring(0,loc.Length-8)+".pcd";
            if(File.Exists(full)&&SameCloud(loc,Pcd))return full;
        }
        return null;
    }
    internal static bool SameCloud(string loc,string copy) {
        if(new FileInfo(loc).Length!=new FileInfo(copy).Length)return false;
        using(var s=File.OpenRead(loc))using(var t=File.OpenRead(copy)){
            byte[] a=new byte[65536],b=new byte[65536];
            int n;
            while((n=s.Read(a,0,a.Length))>0){
                if(n!=t.Read(b,0,n))return false;
                for(int i=0;i<n;i++)if(a[i]!=b[i])return false;
            }
            return true;
        }
    }
    // 导出的同名 PCD 用于定位。重开时按原制图文件名和定位云内容找回原云。
    static string OriginalCloud(string name,string locCopy) {
        var root=Slicer.Folder;
        if(!Directory.Exists(root)||name!=Path.GetFileName(name)||!name.EndsWith(".pcd",StringComparison.OrdinalIgnoreCase))return null;
        foreach(string dir in new[]{root}.Concat(Directory.EnumerateDirectories(root))){
            string file=Path.Combine(dir,name);
            if(!File.Exists(file))continue;
            var loc=SlicePair.Open(file).Loc;
            if(loc!=null&&SameCloud(loc,locCopy))return file;
        }
        return null;
    }
    public Analysis Analyze(Action<string> report=null)=>Analyze(report,null);
    internal Analysis Analyze(Action<string> report,MapBatch batch) {
        if(Pcd==null||Pgm==null)throw new InvalidDataException("需要同时提供 PGM 和 PCD。");
        var map=batch==null?Map.Load(Pgm,Yaml,Custom):Map.Load(batch.Stage(Pgm));
        if(batch!=null){map.FileName=Pgm;map.Yaml=Yaml;}
        if(map.Layer>0)Detail=null;
        else if(Detail==null&&!Single)Detail=FindDetail();
        var prepared=Prepared;
        Prepared=null;
        var result=new Analysis(map,Pcd,Detail,report,null,prepared);
        report?.Invoke(SavedMap?"核对已有道路范围":"核对并保存道路范围");
        result.Range=batch==null?RoadFile.Open(result,Scope,!SavedMap):RoadFile.SaveNew(result,batch);
        return result;
    }
}
static class Program {
    internal static readonly string VersionText=typeof(Program).Assembly.GetName().Version.ToString(3);
    [STAThread] static int Main(string[] args) {
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
        if(args.Length>=1 && (args[0]=="--auto"||args[0]=="--slice"||args[0]=="--html"||args[0]=="--layers")) {
            string output=args.Length>1?args[1]:null;
            try {
                if(args[0]=="--html") {
                    if(args.Length!=2)throw new InvalidDataException("用法：--html 原始点云.pcd");
                    HtmlExport.Save(args[1]);return 0;
                }
                if(args[0]=="--layers"){
                    if(args.Length!=2)throw new InvalidDataException("用法：--layers 原始点云.pcd 或点云目录");
                    string source=SlicePair.Open(args[1]).Preferred;
                    var pc=Cloud.Load(source);
                    new GroundLayers(pc).Export(pc,source);
                    return 0;
                }
                if(args[0]=="--slice")return SliceCommand.Run(args);
                if(args.Length<3)throw new InvalidDataException("用法：--auto 输出.pgm 主点云.pcd 输入.pgm [地图.yaml] [密集点云.pcd] [可选范围.roi.pgm] [--single] [--no-high 或 --only-high]");
                output=string.IsNullOrEmpty(Path.GetDirectoryName(output))?
                    Path.Combine(Map.OutputFolder,output):Path.GetFullPath(output);
                if(!output.EndsWith(".pgm",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("指定 .pgm 输出文件。");
                bool onlyHigh=args.Contains("--only-high");
                if(onlyHigh&&args.Contains("--no-high"))throw new InvalidDataException("高处投影选项冲突。");
                var input=Inputs.Parse(args.Skip(2).Where(s=>s!="--no-high"&&s!="--only-high").ToArray());
                var ed=new Editor(input.Analyze()){High=!args.Contains("--no-high")};
                ed.Auto(onlyHigh);
                ed.Save(output);
                return 0;
            } catch(Exception ex) {
                if(args.Length>1) {
                    if(args[0]!="--auto")output=Path.Combine(Path.GetTempPath(),"GroundBrush-"+args[0].Substring(2));
                    string log=output+".error-"+Guid.NewGuid().ToString("N").Substring(0,8)+".txt";
                    try{File.WriteAllText(log,ex.ToString(),new UTF8Encoding(false));}
                    catch(IOException){return 3;}
                    catch(UnauthorizedAccessException){return 3;}
                }
                return 2;
            }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(args));
        return 0;
    }
}
}
