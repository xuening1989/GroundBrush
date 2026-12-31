using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;

namespace GroundBrush {
public enum Tool { Pan, Smart, Flood, Box, Erase, Restore, Include, Exclude, ResidualBox }
public sealed class Review {
    public int Index,Count,Uncertain;
    public int Priority;
    internal int[] Cells;
}
public sealed class Editor {
    public readonly Analysis A;
    public readonly byte[] Pixels;
    internal readonly string Loc;
    public bool High=true;
    public int Changed {get;private set;}
    public int Manual {get;private set;}
    public int Revision {get;private set;}
    public int SavedRevision;
    readonly byte[] savedRoads;
    int delta;
    public bool ScopeDirty => delta!=0 || (A.Range!=null&&A.Range.Imported);
    public bool MapDirty => Revision!=SavedRevision;
    public bool Dirty => MapDirty||ScopeDirty||current.Count!=0;
    public bool LastWasScope { get; private set; }
    public bool CanUndo=>undo.Count>0;
    public bool CanRedo=>redo.Count>0;
    public int W=>A.W;
    public int H=>A.H;
    struct Change {
        public int Index;
        public byte Before,After;
        public bool Road;
    }
    sealed class ActionStep {
        public Change[] Changes;
        public int Previous,Next;
    }
    readonly List<ActionStep> undo=new List<ActionStep>(),redo=new List<ActionStep>();
    readonly List<Change> current=new List<Change>();
    readonly int[] visited;
    readonly Queue<int> queue=new Queue<int>();
    int token,serial;
    public Editor(Analysis a) {
        A=a; Pixels=(byte[])a.Map.Pixels.Clone();
        Loc=a.Map.Layer==0?SlicePair.Open(a.Source).Loc:null;
        visited=new int[Pixels.Length];savedRoads=(byte[])a.Allowed.Clone();
    }
    internal bool OverrideAt(int k)=>!A.InEditArea(k)||!A.Candidate(k);
    void Set(int k,byte value) {
        if(Pixels[k]==value)return;
        int d=value==A.Map.Pixels[k]?-1:1;
        Changed+=d;
        if(OverrideAt(k)) Manual+=d;
        Pixels[k]=value;
    }
    void ApplyRoad(int k,byte value) {
        if(A.Allowed[k]==value)return;
        delta+=savedRoads[k]==value?-1:1;
        // 补选已手擦的范围外地面时，像素不变，但该格不再越过智能工具的限制。
        if(!A.Indoor&&A.Candidate(k)&&Pixels[k]!=A.Map.Pixels[k])Manual+=value==0?1:-1;
        A.SetRoad(k,value);
    }
    void EditRoad(int k,byte value) {
        if(A.Allowed[k]==value)return;
        // 从范围排除时同时撤回该格的擦除，两个变化共用一个撤销操作。
        if(value==0 && Pixels[k]!=A.Map.Pixels[k] && (!A.Indoor||A.Candidate(k)))Edit(k,Tool.Restore);
        current.Add(new Change{Index=k,Before=A.Allowed[k],After=value,Road=true});
        ApplyRoad(k,value);
    }
    void Apply(Change c,bool forward) {
        byte value=forward?c.After:c.Before;
        if(c.Road)ApplyRoad(c.Index,value);else Set(c.Index,value);
    }
    void Edit(int k,Tool mode) {
        if(mode==Tool.Include||mode==Tool.Exclude){EditRoad(k,mode==Tool.Include?(byte)255:(byte)0);return;}
        if(mode!=Tool.Erase&&mode!=Tool.Restore&&(!A.InEditArea(k)||!A.Candidate(k,High)))return;
        byte val=mode==Tool.Restore? A.Map.Pixels[k] : A.Map.Blank;
        if(Pixels[k]==val || (mode!=Tool.Restore && A.Map.IsFree(Pixels[k])))return;
        current.Add(new Change{Index=k,Before=Pixels[k],After=val});
        Set(k,val);
    }
    public int Commit() {
        int count=current.Count;
        if(count>0) {
            LastWasScope=current.Any(c=>c.Road);
            int next=LastWasScope&&!current.Any(c=>!c.Road)?Revision:++serial;
            undo.Add(new ActionStep{Changes=current.ToArray(),Previous=Revision,Next=next});
            Revision=next;current.Clear();redo.Clear();
            while(undo.Count>100 || (undo.Count>1 && undo.Sum(x=>(long)x.Changes.Length)>5000000)) undo.RemoveAt(0);
        }
        return count;
    }
    public void History(bool forward) {
        Commit();
        var from=forward?redo:undo;
        if(from.Count==0)return;
        var action=from[from.Count-1];from.RemoveAt(from.Count-1);
        LastWasScope=action.Changes.Any(c=>c.Road);
        if(forward)foreach(var c in action.Changes)Apply(c,true);
        else for(int i=action.Changes.Length-1;i>=0;i--)Apply(action.Changes[i],false);
        Revision=forward?action.Next:action.Previous;
        (forward?undo:redo).Add(action);
    }
    public int Auto(bool onlyHigh=false) {
        for(int k=0;k<Pixels.Length;k++) if(A.Allowed[k]!=0 && (!onlyHigh || A.Class[k]==Kind.High))Edit(k,Tool.Smart);
        return Commit();
    }
    Rectangle Bounds(Point a,Point b)=>Rectangle.FromLTRB(
        Math.Max(0,Math.Min(a.X,b.X)),Math.Max(0,Math.Min(a.Y,b.Y)),
        Math.Min(W-1,Math.Max(a.X,b.X))+1,Math.Min(H-1,Math.Max(a.Y,b.Y))+1);
    public void Box(Point a,Point b) {
        var box=Bounds(a,b);
        for(int y=box.Top;y<box.Bottom;y++)
            for(int x=box.Left;x<box.Right;x++)Edit(y*W+x,Tool.Box);
    }
    // 框选只生成复核清单。邻域按整幅图检查，不能把框外相连的墙或路沿截成孤点。
    internal Review Residuals(Point a,Point b) {
        var box=Bounds(a,b);
        var cells=new List<int>();
        for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++){
            int k=y*W+x;
            if(!Isolated(k,out int other))continue;
            if(other>=0&&(other<k||!box.Contains(other%W,other/W)||!Isolated(other,out _)))continue;
            cells.Add(k);
            if(other>=0)cells.Add(other);
        }
        return new Review{Count=cells.Count,Cells=cells.ToArray()};

        bool Isolated(int k,out int other){
            other=-1;
            if(!A.Map.IsOccupied(Pixels[k])||A.Region[k]==0||!Analysis.Finite(A.Bottom[k]))return false;
            int x=k%W,y=k/W;
            if(x==0||x==W-1||y==0||y==H-1)return false;
            int aligned=0;
            for(int j=y-1;j<=y+1;j++)for(int i=x-1;i<=x+1;i++){
                int n=j*W+i;
                if(n==k)continue;
                if(A.Region[n]!=A.Region[k]||!Analysis.Finite(A.Bottom[n]))return false;
                if(!A.Map.IsFree(Pixels[n])){
                    if(other>=0||!A.Map.IsOccupied(Pixels[n]))return false;
                    other=n;
                }else if(A.Class[n]==Kind.Ground&&A.Top[n]-A.Floor[n]>.05&&Math.Abs(A.Top[n]-A.Top[k])<=.05)aligned++;
            }
            if(A.Class[k]==Kind.High)return High;
            if(A.Indoor)return A.Class[k]==Kind.Isolated||A.Class[k]==Kind.Ground||A.Class[k]==Kind.Check;
            double bottom=A.Bottom[k]-A.Floor[k],top=A.Top[k]-A.Floor[k];
            // 仅提示贴地小点。重叠回波还要有周围空闲格的同高度支撑。
            return (bottom>=-.07&&bottom<=.04&&top>=-.04&&top<=.07) ||
                   (bottom>=-.16&&bottom<=.10&&top<=.20&&aligned>=5);
        }
    }
    public void Stroke(Point start,Point end,Tool tool,int radius) {
        double dx=end.X-start.X,dy=end.Y-start.Y;
        int steps=tool==Tool.Flood?1:Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)/Math.Max(1,radius*.45)));
        for(int j=1;j<=steps;j++) {
            int x=start.X+(int)Math.Round(j*dx/steps), y=start.Y+(int)Math.Round(j*dy/steps);
            if(x<0||x>=W||y<0||y>=H)continue;
            if(tool==Tool.Smart || tool==Tool.Flood) Grow(x,y,tool==Tool.Smart?(int?)radius:null);
            else for(int v=Math.Max(0,y-radius);v<=Math.Min(H-1,y+radius);v++) {
                int s=(int)Math.Sqrt((double)radius*radius-(v-y)*(v-y));
                for(int u=Math.Max(0,x-s);u<=Math.Min(W-1,x+s);u++) Edit(v*W+u,tool);
            }
        }
    }
    // 单格画笔半径为 0，只有点选连通不限制半径。
    void Grow(int x,int y,int? radius) {
        int seed=y*W+x;
        if(!A.InteriorMask[seed]||!A.InEditArea(seed))return;
        int group=A.Region[seed];
        token++;
        queue.Enqueue(seed);visited[seed]=token;
        while(queue.Count>0) {
            int k=queue.Dequeue(), u=k%W,v=k/W;
            Edit(k,Tool.Smart);
            for(int j=0;j<4;j++) {
                int a=j==0?u-1:j==1?u+1:u,b=j==2?v-1:j==3?v+1:v;
                if(a<0||b<0||a>=W||b>=H)continue;
                int q=b*W+a;
                if(visited[q]==token||!A.InteriorMask[q]||!A.InEditArea(q)||A.Region[q]!=group)continue;
                if(radius is int r && (a-x)*(a-x)+(b-y)*(b-y)>r*r)continue;
                visited[q]=token;queue.Enqueue(q);
            }
        }
    }
    // 同一次复核的高亮和清理共用实测格列表，不擦除包围框内的其他障碍。
    List<Review> IndoorGroups() {
        var groups=new List<Review>();
        bool Pending(int k)=>Pixels[k]==A.Map.Pixels[k] &&
            (A.Class[k]==Kind.Check||A.Class[k]==Kind.Isolated);
        int reach=Math.Max(1,Math.Min(8,(int)Math.Round(.10/A.R)));
        var cells=new List<int>();
        token++;
        for(int i=0;i<Pixels.Length;i++){
            if(visited[i]==token||!Pending(i))continue;
            visited[i]=token;queue.Enqueue(i);cells.Clear();
            int uncertain=0;long sx=0,sy=0;
            while(queue.Count!=0){
                int k=queue.Dequeue(),x=k%W,y=k/W;
                cells.Add(k);sx+=x;sy+=y;
                if(!A.Eligible(k))uncertain++;
                for(int v=Math.Max(0,y-reach);v<=Math.Min(H-1,y+reach);v++)
                    for(int u=Math.Max(0,x-reach);u<=Math.Min(W-1,x+reach);u++){
                        int q=v*W+u;
                        if(visited[q]==token||A.Region[q]!=A.Region[k]||!Pending(q))continue;
                        if((u-x)*(u-x)+(v-y)*(v-y)>reach*reach)continue;
                        visited[q]=token;queue.Enqueue(q);
                    }
            }
            double cx=(double)sx/cells.Count,cy=(double)sy/cells.Count;
            int center=cells.OrderBy(k=>Math.Pow(k%W-cx,2)+Math.Pow(k/W-cy,2)).First();
            groups.Add(new Review{Index=center,Cells=cells.ToArray(),Count=cells.Count,Uncertain=uncertain});
        }
        return groups.OrderByDescending(g=>g.Count).ToList();
    }
    internal int ClearGroup(Review group) {
        foreach(int k in group.Cells)Edit(k,Tool.Erase);
        return Commit();
    }
    // 重新检查当前栅格。独立搜寻空旷区中小点簇，包含没有明确地面证据的点。
    public List<Review> Scan(bool canopy=false) {
        if(A.Indoor&&!canopy)return IndoorGroups();
        int span=Math.Max(3,(int)Math.Round(1.6/A.R));
        int radius=Math.Max(2,(int)Math.Round(.4/A.R));
        var grid=new Dictionary<long,Review>();
        int[] sums=new int[Pixels.Length];
        for(int y=0;y<H;y++){
            int row=0;
            for(int x=0;x<W;x++) {
                int i=y*W+x;
                if(A.Map.IsOccupied(Pixels[i]))row++;
                sums[i]=row+(y==0?0:sums[i-W]);
            }
        }
        for(int k=0;k<Pixels.Length;k++) {
            if(!A.Map.IsOccupied(Pixels[k])||A.Region[k]==0||!A.InEditArea(k))continue;
            int x=k%W,y=k/W, l=Math.Max(0,x-radius),t=Math.Max(0,y-radius),
                r=Math.Min(W-1,x+radius),b=Math.Min(H-1,y+radius);
            int count=sums[b*W+r]-(l>0?sums[b*W+l-1]:0)-(t>0?sums[(t-1)*W+r]:0)+(l>0&&t>0?sums[(t-1)*W+l-1]:0);
            bool sparse=count<=Math.Max(5,(r-l+1)*(b-t+1)*.08);
            bool high=A.Bottom[k]-A.Floor[k]>3 && Analysis.Finite(A.Bottom[k]);
            bool certain=A.Candidate(k,High);
            if(canopy) {
                if(A.Class[k]!=Kind.High && !high)continue;
            } else if(!certain && !sparse && !(A.Class[k]==Kind.Check&&A.InteriorMask[k]))continue;
            long key=(long)(y/span)*W+x/span;
            Review item;
            if(!grid.TryGetValue(key,out item))grid[key]=item=new Review{Index=k};
            int score=(sparse?1000:0)+(certain?500:0)+(A.InteriorMask[k]?300:0)+Math.Max(0,100-count);
            if(score>item.Priority){item.Priority=score;item.Index=k;}
            item.Count++;
            if(!certain)item.Uncertain++;
        }
        return grid.Values.OrderByDescending(p=>p.Priority).ThenByDescending(p=>p.Count).ThenBy(p=>p.Index).ToList();
    }
    public int ResetRoad() {
        for(int k=0;k<A.Generated.Length;k++)EditRoad(k,A.Generated[k]);
        return Commit();
    }
    public void SaveRoad() {
        Commit();
        if(!ScopeDirty)return;
        A.Range.Save(true);
        Buffer.BlockCopy(A.Allowed,0,savedRoads,0,savedRoads.Length);delta=0;
    }
    public void Save(string path) {
        using(var terrain=TerrainMap.Render(A))Save(path,terrain);
    }
    internal void SaveBatch(MapBatch batch,int index) {
        using(var terrain=TerrainMap.Render(A))Save(batch.Stage(batch.Output[index]),terrain,batch.Folder);
    }
    internal void Save(string path,Bitmap terrain,string terrainFolder=null) {
        Commit();
        if(ScopeDirty)SaveRoad();
        A.Map.Save(path,Pixels,A.Source,Loc,terrain,terrainFolder);
        SavedRevision=Revision;
    }
}
}
