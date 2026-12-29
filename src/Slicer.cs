using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GroundBrush {
internal sealed class SliceResult {
    internal Map Map;
    internal int SourcePoints,HeightPoints,Kept;
    internal string Summary=>$"{SourcePoints:N0} 点 → 高度筛选 {HeightPoints:N0} → 邻域过滤 {Kept:N0}　·　{Map.Occupied:N0} 个占用格";
}
// 同名原云和 _loc 视为一组。目录自动选择，命令行直接指定文件时始终使用指定文件。
internal sealed class SlicePair {
    internal string Dense,Loc;
    internal bool Both=>Dense!=null&&Loc!=null;
    internal string Preferred=>Dense??Loc;
    internal static bool Candidate(string path) {
        var name=Path.GetFileNameWithoutExtension(path);
        return name.IndexOf("_crop",StringComparison.OrdinalIgnoreCase)<0&&
            !name.EndsWith("_loc2",StringComparison.OrdinalIgnoreCase);
    }
    internal static string FromFolder(string folder) {
        var files=Directory.EnumerateFiles(folder,"*.pcd").Where(file=>Candidate(file)&&
            !(file.EndsWith("_loc.pcd",StringComparison.OrdinalIgnoreCase)&&
              File.Exists(file.Substring(0,file.Length-8)+".pcd"))).Take(2).ToArray();
        return files.Length==1?files[0]:null;
    }
    internal static SlicePair Open(string input,bool single=false) {
        string source=Path.GetFullPath(input);
        if(Directory.Exists(source))
            source=FromFolder(source)??throw new InvalidDataException("没有唯一的点云组，请直接选择所需场地的 PCD。");
        if(!source.EndsWith(".pcd",StringComparison.OrdinalIgnoreCase)||!File.Exists(source))
            throw new InvalidDataException("制图需要一个可读取的 PCD 文件。");
        bool loc=source.EndsWith("_loc.pcd",StringComparison.OrdinalIgnoreCase);
        var pair=new SlicePair();
        if(loc)pair.Loc=source;else pair.Dense=source;
        if(!single){
            string other=loc?source.Substring(0,source.Length-8)+".pcd":source.Substring(0,source.Length-4)+"_loc.pcd";
            if(File.Exists(other)){if(loc)pair.Dense=other;else pair.Loc=other;}
        }
        return pair;
    }
}
internal static class Slicer {
    internal static string Folder=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"map");
    internal static string InitialPath(string source) {
        string name=Path.GetFileNameWithoutExtension(source);
        string first=Path.Combine(Folder,name+".pgm");
        if(string.Equals(Path.GetDirectoryName(source),Folder,StringComparison.OrdinalIgnoreCase)&&!Map.Taken(first))return first;
        // 保留已存在的初版，重复试切不在 map 根目录堆出第二张地图。
        for(int i=1;;i++){
            var file=Path.Combine(Folder,"初版",name+(i==1?"":"_"+i)+".pgm");
            if(!Map.Taken(file))return file;
        }
    }
    internal static Inputs SaveInitial(SliceResult result,string source,string path,bool single,bool? indoor=null) {
        string file=Path.GetFullPath(path);
        if(!file.EndsWith(".pgm",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("初版文件名需要 .pgm 后缀。");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        // 手动选择跟随地图，重新打开时不按路径或文件名猜场景。
        if(indoor.HasValue)result.Map.Text=SliceSettings.SceneMark+(indoor.Value?"indoor":"outdoor")+"\n"+result.Map.Text;
        result.Map.Save(file,result.Map.Pixels);
        return new Inputs{Pgm=file,Pcd=source,Yaml=Path.ChangeExtension(file,".yaml"),Single=single};
    }
    internal static SliceResult Cut(Cloud cloud,SliceSettings p,Action<string> progress=null,CancellationToken cancel=default(CancellationToken)) {
        p.Check();
        progress?.Invoke("校正坐标，按高度筛选");
        var pc=SliceSettings.Aligned(cloud,p.Pose);
        int n=pc.Count,selected=0;
        float min=(float)p.Low,max=(float)p.High,radius=(float)p.Radius;
        double scale=1.0/radius;
        int Cell(float x)=>(int)Math.Floor(x*scale);
        int need=p.Neighbors;
        var next=need>0?new int[n]:null;
        var valid=new bool[n];
        var head=new Dictionary<(int,int,int),int>();
        // 只在半径相交的空间桶里找邻点；达到数量后提前结束，不对整幅地图建稠密三维数组。
        for(int i=0;i<n;i++){
            if((i&65535)==0)cancel.ThrowIfCancellationRequested();
            float x=pc.X[i],y=pc.Y[i],z=pc.Z[i];
            if(!Analysis.Finite(x)||!Analysis.Finite(y)||!Analysis.Finite(z))continue;
            if((z>=min&&z<=max)==p.Negative)continue;
            selected++;
            if(need==0){valid[i]=true;continue;}
            var key=(Cell(x),Cell(y),Cell(z));
            head.TryGetValue(key,out next[i]);
            head[key]=i+1;
        }
        if(selected<=need)throw new InvalidDataException("高度区间内没有足够的点。请检查点云坐标和 Z 上下限。");
        if(need>0) {
            progress?.Invoke($"半径邻域过滤 · {selected:N0} 个点");
            float limit=radius*radius;
            var offsets=new List<(int x,int y,int z)>{(0,0,0)};
            for(int u=-1;u<=1;u++)for(int v=-1;v<=1;v++)for(int w=-1;w<=1;w++)
                if(u!=0||v!=0||w!=0)offsets.Add((u,v,w));
            var work=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=Math.Min(8,Environment.ProcessorCount)};
            Parallel.For(0,(n+8191)/8192,work,block=>{
                int end=Math.Min(n,(block+1)*8192);
                for(int i=block*8192;i<end;i++){
                    float x=pc.X[i],y=pc.Y[i],z=pc.Z[i];
                    if(!Analysis.Finite(x)||!Analysis.Finite(y)||!Analysis.Finite(z)||(z>=min&&z<=max)==p.Negative)continue;
                    int a=Cell(x),b=Cell(y),c=Cell(z),count=0;
                    for(int j=0;j<offsets.Count&&count<need;j++){
                        var o=offsets[j];
                        if(!head.TryGetValue((a+o.x,b+o.y,c+o.z),out int q))continue;
                        for(int k=q-1;k>=0;k=next[k]-1){
                            if(k==i)continue;
                            float dx=pc.X[k]-x,dy=pc.Y[k]-y,dz=pc.Z[k]-z;
                            // 与当前 WSL PCL 半径查询一致，距离恰好等于半径的点不计入。
                            if(dx*dx+dy*dy+dz*dz<limit && ++count>=need)break;
                        }
                    }
                    valid[i]=count>=need;
                }
            });
        }
        progress?.Invoke("建立占据栅格");
        int kept=0;
        double x0=double.MaxValue,y0=double.MaxValue,x1=double.MinValue,y1=double.MinValue;
        for(int i=0;i<n;i++)if(valid[i]){
            kept++;
            x0=Math.Min(x0,pc.X[i]);x1=Math.Max(x1,pc.X[i]);
            y0=Math.Min(y0,pc.Y[i]);y1=Math.Max(y1,pc.Y[i]);
        }
        if(kept==0)throw new InvalidDataException("过滤后没有有效点，请检查高度、半径和邻点数。");
        // 与制图节点的 float 分辨率、double 原点以及向下取整保持一致。
        double step=(float)p.Resolution;
        double width=Math.Ceiling((x1-x0)/step),height=Math.Ceiling((y1-y0)/step);
        if(width<1||height<1||width*height>40000000)
            throw new InvalidDataException($"预计 {width:N0} × {height:N0} 格，超出支持范围。请调整分辨率或检查点云边界。");
        int w0=(int)width,h0=(int)height;
        var buf=new byte[w0*h0];
        for(int i=0;i<buf.Length;i++)buf[i]=254;
        int occupied=0;
        for(int i=0;i<n;i++)if(valid[i]){
            int x=(int)((pc.X[i]-x0)/step),y=(int)((pc.Y[i]-y0)/step);
            if(x>=w0||y>=h0)continue;
            int k=(h0-1-y)*w0+x;
            if(buf[k]!=0){occupied++;buf[k]=0;}
        }
        if(occupied==0)throw new InvalidDataException("没有落入地图的点。");
        cancel.ThrowIfCancellationRequested();
        var map=new Map{W=w0,H=h0,Resolution=p.Resolution,X=x0,Y=y0,Pixels=buf,Occ=.65,Free=.25,Occupied=occupied};
        string pose=p.Pose.Any(x=>x!=0)?SliceSettings.TransformMark+SliceSettings.Format(p.Pose)+"\n":"";
        map.Text=pose+FormattableString.Invariant($"mode: trinary\nresolution: {p.Resolution:R}\norigin: [{x0:R}, {y0:R}, 0]\nnegate: 0\noccupied_thresh: 0.65\nfree_thresh: 0.25\n");
        return new SliceResult{Map=map,SourcePoints=n,HeightPoints=selected,Kept=kept};
    }
}
}
