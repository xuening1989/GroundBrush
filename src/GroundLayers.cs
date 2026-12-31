using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace GroundBrush {
// 在米制坐标中找连续的实测面。粗格只用于归层，切图和障碍复核仍用原始点。
internal sealed class GroundLayers {
    internal const string Mark="# GroundBrush layer ";
    const double Tile=.50;
    const float Separation=1.9f;
    sealed class Surface {
        internal int Cell;
        internal float Z;
        internal bool Flat,Seen;
    }
    sealed class Patch {
        internal List<Surface> Cells=new List<Surface>();
        internal float Low,High;
        internal bool Exposed;
    }
    sealed class Level {
        internal float Low,High;
        internal float[] Floor;
    }
    readonly int x0,y0,w,h;
    readonly List<Level> layers=new List<Level>();
    internal int Count=>layers.Count;
    internal string Describe(int i)=>$"L{i+1:D2}   主要地面约 {layers[i].Low:F1} ～ {layers[i].High:F1} m";
    static int Bin(float x)=>(int)Math.Floor(x/Tile);
    int Index(float x,float y) {
        int u=Bin(x)-x0,v=Bin(y)-y0;
        return (uint)u<w&&(uint)v<h?v*w+u:-1;
    }
    internal GroundLayers(Cloud pc,CancellationToken cancel=default) {
        cancel.ThrowIfCancellationRequested();
        // 每列按高度分簇，给交叉位置的桥面和桥下道路各留一个候选。
        int stride=Math.Max(1,pc.Count/3000000);
        int left=int.MaxValue,bottom=int.MaxValue,right=int.MinValue,top=int.MinValue;
        for(int i=0;i<pc.Count;i+=stride) {
            if(!Analysis.Finite(pc.X[i])||!Analysis.Finite(pc.Y[i])||!Analysis.Finite(pc.Z[i]))continue;
            int u=Bin(pc.X[i]),v=Bin(pc.Y[i]);
            left=Math.Min(left,u);right=Math.Max(right,u);bottom=Math.Min(bottom,v);top=Math.Max(top,v);
        }
        if(left>right||(double)right-left+3>40000000/((double)top-bottom+3))return;
        x0=left-1;y0=bottom-1;w=right-left+3;h=top-bottom+3;
        var columns=new List<float>[w*h];
        for(int i=0;i<pc.Count;i+=stride){
            if(!Analysis.Finite(pc.X[i])||!Analysis.Finite(pc.Y[i])||!Analysis.Finite(pc.Z[i]))continue;
            int k=Index(pc.X[i],pc.Y[i]);
            (columns[k]??=new List<float>()).Add(pc.Z[i]);
        }
        var cells=new List<Surface>[w*h];
        int[] around={-w-1,-w,-w+1,-1,1,w-1,w,w+1};
        for(int k=0;k<columns.Length;k++){
            if((k&16383)==0)cancel.ThrowIfCancellationRequested();
            var z=columns[k];if(z==null)continue;
            z.Sort();
            var stack=cells[k]=new List<Surface>();
            for(int j=0;j<z.Count;j++)
                if(j==0||z[j]-z[j-1]>.55f)stack.Add(new Surface{Cell=k,Z=z[j]});
        }
        foreach(var stack in cells)if(stack!=null)foreach(var p in stack){
            int neighbors=0;
            foreach(int d in around){
                var other=cells[p.Cell+d];if(other==null)continue;
                foreach(var q in other)if(Math.Abs(p.Z-q.Z)<=.18f){neighbors++;break;}
            }
            p.Flat=neighbors>=5;
        }
        var patches=new List<Patch>();
        foreach(var stack in cells)if(stack!=null)foreach(var seed in stack){
            if(!seed.Flat||seed.Seen)continue;
            var patch=new Patch();var queue=patch.Cells;
            queue.Add(seed);seed.Seen=true;
            for(int j=0;j<queue.Count;j++){
                var p=queue[j];
                foreach(int d in around){
                    var other=cells[p.Cell+d];if(other==null)continue;
                    foreach(var q in other)if(q.Flat&&!q.Seen&&Math.Abs(q.Z-p.Z)<=.18f){
                        q.Seen=true;queue.Add(q);
                    }
                }
            }
            if(queue.Count*Tile*Tile<4)continue;
            // 只用主体区间归组，局部台阶和坡道末端仍按原连通片保留。
            var heights=queue.Select(p=>p.Z).OrderBy(z=>z).ToArray();
            patch.Low=heights[heights.Length/10];patch.High=heights[heights.Length-1-heights.Length/10];
            // 地板缺测时顶面也会成为列最低点。露天桥面可由交叉区两端延伸的连续实测面确认。
            int exposed=queue.Count(p=>cells[p.Cell][0]==p);
            patch.Exposed=exposed>=queue.Count*.90||(exposed>=queue.Count*.60&&
                (queue.Count(p=>columns[p.Cell].Last()>p.Z+.5f)>=queue.Count*.01||SpansLowerRoad(queue)));
            patches.Add(patch);
        }
        bool SpansLowerRoad(List<Surface> face) {
            var overlap=face.Where(p=>cells[p.Cell][0].Flat&&p.Z-cells[p.Cell][0].Z>=Separation).ToList();
            if(overlap.Count*Tile*Tile<4)return false;
            bool Spans(Func<Surface,int> axis)=>
                (overlap.Min(axis)-face.Min(axis))*Tile>=4 && (face.Max(axis)-overlap.Max(axis))*Tile>=4;
            return Spans(p=>p.Cell%w)||Spans(p=>p.Cell/w);
        }
        if(patches.Count==0)return;
        // 成片坡面按自身高度跨度归层。小平台、树冠或孤立屋面不能独自触发整层导出。
        double min=Math.Max(20/(Tile*Tile),patches.Max(p=>p.Cells.Count)*.06);
        foreach(var p in patches.Where(a=>a.Exposed&&a.Cells.Count>=min).OrderBy(a=>a.Low)){
            var level=layers.LastOrDefault();
            if(level==null||p.Low-level.High>=Separation)layers.Add(new Level{Low=p.Low,High=p.High});
            else level.High=Math.Max(level.High,p.High);
        }
        if(Count<2)return;
        foreach(var level in layers)level.Floor=Enumerable.Repeat(float.NaN,w*h).ToArray();
        foreach(var patch in patches.OrderByDescending(p=>p.Cells.Count)){
            // 只把局部平面分配到最近的主地层。归层不决定车辆能否跨过台阶。
            float Distance(Level a)=>Math.Max(0,Math.Max(a.Low-patch.High,patch.Low-a.High));
            var nearest=layers.OrderBy(Distance).First();
            if(Distance(nearest)>2)continue;
            var z=nearest.Floor;
            foreach(var p in patch.Cells)if(float.IsNaN(z[p.Cell]))z[p.Cell]=p.Z;
        }
        foreach(var level in layers){
            cancel.ThrowIfCancellationRequested();
            var z=level.Floor;
            var queue=new Queue<int>();
            for(int k=0;k<z.Length;k++)if(!float.IsNaN(z[k]))queue.Enqueue(k);
            // 给墙、杆、路缘留出邻域。扩展的是取点窗口，不创建新的空闲格。
            for(int ring=0;ring<8;ring++)for(int n=queue.Count;n>0;n--){
                int k=queue.Dequeue();
                if(k<w||k>=w*(h-1)||k%w==0||k%w==w-1)continue;
                foreach(int d in around)if(float.IsNaN(z[k+d])){
                    z[k+d]=z[k];queue.Enqueue(k+d);
                }
            }
        }
    }
    internal Cloud Extract(Cloud pc,int index,CancellationToken cancel=default) {
        if(Count<2||index<0||index>=Count)throw new InvalidDataException("没有匹配的连续地层，请检查原云或使用普通制图。");
        var ground=layers[index].Floor;
        var upper=index+1<Count?layers[index+1].Floor:null;
        var used=new bool[pc.Count];int n=0;
        for(int i=0;i<pc.Count;i++){
            if((i&65535)==0)cancel.ThrowIfCancellationRequested();
            int k=Index(pc.X[i],pc.Y[i]);float z=pc.Z[i];
            if(k<0||!Analysis.Finite(z)||float.IsNaN(ground[k]))continue;
            if(z<ground[k]-.60f)continue;
            // 上方 3 米内的回波必须留给原障碍分类，即使它同时来自另一层。
            if(upper!=null&&z>=upper[k]-.35f&&z>ground[k]+3.25f)continue;
            used[i]=true;n++;
        }
        if(n==0)throw new InvalidDataException("该层没有有效点。");
        var sub=new Cloud{X=new float[n],Y=new float[n],Z=new float[n],Color=pc.Color==null?null:new int[n]};
        for(int i=0,j=0;i<pc.Count;i++)if(used[i]){
            sub.X[j]=pc.X[i];sub.Y[j]=pc.Y[i];sub.Z[j]=pc.Z[i];
            if(sub.Color!=null)sub.Color[j]=pc.Color[i];
            j++;
        }
        return sub;
    }
    internal string[] Export(Cloud pc,string source,Action<string> progress=null,CancellationToken cancel=default,MapBatch batch=null) {
        if(Count<2)throw new InvalidDataException("未检测到多片高度分离的连续地面。请使用普通制图。");
        string template=SliceSettings.Template(1);
        using var plan=batch??MapBatch.Next(source,Count);
        for(int i=0;i<Count;i++){
            cancel.ThrowIfCancellationRequested();
            void Report(string msg)=>progress?.Invoke($"分层 {i+1}/{Count}　·　"+msg);
            Report("提取本层原始点");
            ExportLayer(pc,i,source,plan,SliceSettings.Parse(template),Report,cancel);
        }
        plan.Commit(cancel);
        return plan.Output;
    }
    void ExportLayer(Cloud full,int i,string source,MapBatch plan,SliceSettings preset,Action<string> progress,CancellationToken cancel) {
        if(preset.Negative||preset.Pose.Any(v=>v!=0))
            throw new InvalidDataException("分层按原始坐标制图，需使用零位姿、未反选的室外模板。");
        var pc=Extract(full,i,cancel);
        var floor=layers[i].Floor.Where(Analysis.Finite);
        preset.Low=Math.Min(preset.Low,Math.Floor(floor.Min()-3));
        preset.High=Math.Max(preset.High,Math.Ceiling(floor.Max()+3));
        var cut=Slicer.Cut(pc,preset,progress,cancel,layered:true);
        cut.Map.Text=Mark+$"{i+1}/{Count}\n"+cut.Map.Text;
        var input=Slicer.SaveInitial(cut,source,plan.Stage(plan.Initial[i]),true,false);
        var editor=new Editor(new Analysis(Map.Load(input.Pgm),source,null,progress,null,pc));
        cancel.ThrowIfCancellationRequested();
        editor.Auto();
        // 127 的占用概率介于默认空闲和占用阈值之间。其他楼层和缺测区不能成为白格捷径。
        for(int k=0;k<editor.Pixels.Length;k++)
            if((editor.A.Allowed[k]==0||!Analysis.Finite(editor.A.Bottom[k]))&&cut.Map.IsFree(editor.Pixels[k]))editor.Pixels[k]=127;
        progress("保存栅格、YAML 和地形图");
        editor.SaveBatch(plan,i);
        RoadFile.SaveNew(editor.A,plan,Map.Load(plan.Stage(plan.Output[i])));
    }
}
}
