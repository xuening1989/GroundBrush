using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace GroundBrush {
// 一次完整制图只选一个批次名。先在同盘生成整套文件，全部成功后再替换正式结果。
internal sealed class MapBatch : IDisposable {
    internal readonly string Name;
    internal readonly string[] Initial,Output;
    internal readonly bool Replace,HasLoc;
    readonly Dictionary<string,(long size,long time)> targets=new Dictionary<string,(long,long)>(StringComparer.OrdinalIgnoreCase);
    string work;
    bool keepBackup;

    static (long,long) Stamp(string file) {
        var f=new FileInfo(file);
        return f.Exists?(f.Length,f.LastWriteTimeUtc.Ticks):(-1L,0L);
    }
    MapBatch(string source,int layers,string name,bool replace){
        Name=name;Replace=replace;
        HasLoc=layers==0&&SlicePair.Open(source).Loc!=null;
        Initial=new string[Math.Max(1,layers)];Output=new string[Initial.Length];
        void Add(string path)=>targets.Add(path,Stamp(path));
        for(int i=0;i<Initial.Length;i++){
            string stem=layers==0?name:name+$"_L{i+1:D2}";
            string root=Path.Combine(Slicer.Folder,stem+".pgm");
            string sub=Path.Combine(Slicer.Folder,"初版",stem+".pgm");
            bool atRoot=layers==0&&string.Equals(stem,Path.GetFileNameWithoutExtension(source),StringComparison.OrdinalIgnoreCase)
                &&(replace?File.Exists(root)&&!File.Exists(sub):string.Equals(Path.GetDirectoryName(source),Slicer.Folder,StringComparison.OrdinalIgnoreCase));
            string initial=Initial[i]=atRoot?root:sub;
            string output=Output[i]=Path.Combine(Map.OutputFolder,stem+"_ground.pgm");
            Add(initial);Add(Path.ChangeExtension(initial,".yaml"));
            Add(RoadFile.PathFor(layers==0?initial:output));
            Add(output);Add(TerrainMap.PathFor(output));
            if(HasLoc)Add(Path.ChangeExtension(output,".pcd"));
            Add(Path.ChangeExtension(output,".yaml"));
        }
    }
    internal bool Includes(string file)=>file!=null&&targets.ContainsKey(file);
    internal static MapBatch Next(string source,int layers){
        string stem=Path.GetFileNameWithoutExtension(source);
        for(int n=1;;n++){
            var batch=new MapBatch(source,layers,stem+(n==1?"":"_"+n),false);
            if(batch.Initial.Any(p=>Map.Taken(p))||batch.Output.Any(p=>Map.Taken(p,true)))continue;
            if(layers==0){
                string other=Path.GetDirectoryName(batch.Initial[0])==Slicer.Folder?Path.Combine(Slicer.Folder,"初版"):Slicer.Folder;
                if(Map.Taken(Path.Combine(other,batch.Name+".pgm")))continue;
            }
            if(!(layers==0?batch.Initial:batch.Output).Select(RoadFile.PathFor).Any(p=>File.Exists(p)||Directory.Exists(p)))return batch;
        }
    }
    internal static MapBatch Previous(string source,int layers,Map selected){
        string stem=Regex.Escape(Path.GetFileNameWithoutExtension(source));
        if(selected==null||!selected.MatchesSource(source)||(selected.Layer>0)!=(layers>0))
            selected=Map.Saved(source).FirstOrDefault(m=>(m.Layer>0)==(layers>0));
        if(selected==null||!string.Equals(Path.GetDirectoryName(selected.FileName),Map.OutputFolder,StringComparison.OrdinalIgnoreCase))return null;
        string suffix=layers>0?$"_L{selected.Layer:D2}_ground":"_ground";
        string id=Path.GetFileNameWithoutExtension(selected.FileName);
        if(!Regex.IsMatch(id,"^"+stem+@"(?:_\d+)?"+suffix+"$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return null;
        return new MapBatch(source,layers,id.Substring(0,id.Length-suffix.Length),true);
    }
    internal string Conflict(string source,int layers){
        for(int i=0;i<Output.Length;i++){
            string file=Output[i];
            if(!File.Exists(file)||!File.Exists(Path.ChangeExtension(file,".yaml"))||
               File.Exists(Path.ChangeExtension(file,".yml"))||File.Exists(Path.ChangeExtension(Initial[i],".yml")))
                return "现有地图不完整或有重复 YAML，请另存。";
            var map=Map.Metadata(file);
            if(map.LayerCount!=layers||map.Layer!=(layers==0?0:i+1)||!map.MatchesSource(source))
                return "地层数量或点云来源不同，请另存。";
            string copy=Path.ChangeExtension(file,".pcd");
            bool hasCopy=File.Exists(copy);
            if(hasCopy&&(!HasLoc||map.SourceName==null))
                return "无法确认已有定位云的来源，请另存。";
            if(!File.Exists(RoadFile.PathFor(layers==0?Initial[i]:file))&&
               (!hasCopy||!Inputs.SameCloud(SlicePair.Open(source).Loc,copy)))
                return "缺少原道路范围且无法通过定位云核对来源，请另存。";
            if(File.Exists(Initial[i])!=File.Exists(Path.ChangeExtension(Initial[i],".yaml")))
                return "初版文件不完整，请另存。";
            if(File.Exists(Initial[i])){
                var initial=Map.Metadata(Initial[i]);
                if(initial.Layer!=map.Layer||initial.LayerCount!=layers||initial.X!=map.X||initial.Y!=map.Y||
                   initial.Resolution!=map.Resolution||initial.Yaw!=map.Yaw)return "初版与优化图不配套，请另存。";
            }
        }
        return null;
    }
    internal string Folder=>work??(work=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
        ".GroundBrush-"+Guid.NewGuid().ToString("N"))).FullName);
    internal string Stage(string file)=>Path.Combine(Folder,Path.GetFileName(file));

    internal (Inputs input,Editor editor) Generate(SliceResult cut,string source,Cloud pc,bool single,bool? indoor,
            Action<string> progress,CancellationToken cancel) {
        var input=Slicer.SaveInitial(cut,source,Stage(Initial[0]),single,indoor);
        input.Prepared=pc;
        input.Pgm=Initial[0];input.Yaml=Path.ChangeExtension(input.Pgm,".yaml");
        var editor=new Editor(input.Analyze(progress,this));
        cancel.ThrowIfCancellationRequested();
        editor.Auto();
        progress?.Invoke("保存优化地图和地形图");
        editor.SaveBatch(this,0);
        Commit(cancel);
        return (input,editor);
    }

    internal void Commit(CancellationToken cancel){
        if(!HasLoc&&Output.Any(p=>File.Exists(Path.ChangeExtension(p,".pcd"))))
            throw new IOException("目标位置已有其他定位云，请另存。");
        foreach(var item in targets){
            string f=item.Key;
            if(!File.Exists(Stage(f)))throw new IOException("本次未生成 "+Path.GetFileName(f)+"，已取消保存。");
            if(Stamp(f)!=item.Value||(!Replace&&File.Exists(f)))throw new IOException("目标文件已变化，请重新选择批次。");
            Directory.CreateDirectory(Path.GetDirectoryName(f));
        }
        cancel.ThrowIfCancellationRequested();
        var written=new Stack<string>();
        try{
            foreach(var item in targets){
                string f=item.Key,tmp=Stage(f);
                if(item.Value.size<0)File.Move(tmp,f);
                else File.Replace(tmp,f,tmp+".old");
                written.Push(f);
            }
        }catch(Exception error){
            try{
                foreach(string f in written){
                    string old=Stage(f)+".old";
                    if(File.Exists(old))File.Replace(old,f,null);
                    else File.Delete(f);
                }
            }catch(Exception restore){
                keepBackup=true;
                throw new IOException("恢复未完成，请保留备份目录 "+work,new AggregateException(error,restore));
            }
            throw;
        }
    }
    public void Dispose(){
        if(work!=null&&!keepBackup&&Directory.Exists(work))Directory.Delete(work,true);
    }
}
}
