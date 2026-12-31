using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GroundBrush {
public enum Kind : byte { Empty, Solid, Ground, High, Check, Isolated }
public sealed partial class Analysis {
    public readonly Map Map;
    public readonly bool Indoor;
    public Cloud Points;
    public readonly int[] Cell, Colors;
    public readonly float[] Bottom, Top, Floor;
    public readonly int[] Region;
    public readonly Kind[] Class;
    public int BeforeHits, Hits, AutoCount, HighCount, ReviewCount, OriginalCount;
    public bool[] InteriorMask;
    public readonly byte[] Allowed, Generated;
    public int RoadCells {get;private set;}
    public RoadFile Range {get;internal set;}
    public double OriginX, OriginY;
    public string Source, Detail;
    public int W=>Map.W;
    public int H=>Map.H;
    public double R=>Map.Resolution;
    readonly double step, cs, sn;
    int tile, nx, ny;
    Patch[] patches;
    struct Patch {
        public double Mid, Z, Dx, Dy;
        public int Group;
        public bool Good;
    }
    public Analysis(Map map, string path, string detail=null, Action<string> progress=null,byte[] allowed=null)
        :this(map,path,detail,progress,allowed,null){}
    internal Analysis(Map map,string path,string detail,Action<string> progress,byte[] allowed,Cloud prepared) {
        Allowed=new byte[map.W*map.H];
        Map=map; Source=path; Detail=detail;
        cs=Math.Cos(map.Yaw); sn=Math.Sin(map.Yaw); step=map.Layer>0?map.Resolution:(float)map.Resolution;
        progress?.Invoke("读取三维点云");
        Cloud pc;
        if(map.Layer==0)pc=SliceSettings.Aligned(Cloud.Load(path,false,prepared),map.SensorPose);
        else if(prepared!=null)pc=prepared;
        else {
            var full=Cloud.Load(path);
            var layers=new GroundLayers(full);
            if(layers.Count!=map.LayerCount)throw new InvalidDataException("点云地层与地图不符，请选择原始制图点云。");
            pc=layers.Extract(full,map.Layer-1);
        }
        OriginalCount=pc.Count;
        int n=W*H;
        Bottom=new float[n]; Top=new float[n]; Floor=new float[n];
        Class=new Kind[n]; Region=new int[n]; Colors=new int[n];
        for(int i=0;i<n;i++) {Bottom[i]=float.PositiveInfinity;Top[i]=float.NegativeInfinity;Floor[i]=float.NaN;}
        Points=pc;
        if(!string.IsNullOrEmpty(detail)) {
            progress?.Invoke("读取补充点云");
            Points=SliceSettings.Aligned(Cloud.Load(detail),map.SensorPose);
        }
        var advice=SliceAdvice.Estimate(Points,false);
        Indoor=map.Indoor??advice.Planes;
        progress?.Invoke("核对地图原点与投影");
        Match(pc);
        Cell=new int[pc.Count];
        Project(pc,Cell);
        if (Hits<map.Occupied*.70 || Hits<1)
            throw new InvalidDataException($"点云只覆盖 {Hits:N0} / {map.Occupied:N0} 个占用格，无法可靠对齐。请核对地图版本、坐标系、分辨率和 YAML。");
        if(Points!=pc) {
            progress?.Invoke("核对补充点云");
            var idx=new int[Points.Count];
            int common=Project(Points,idx);
            if(common<Hits*.92 || !HeightMatches(pc,Points,idx))
                throw new InvalidDataException("补充点云的覆盖或高度不匹配。请使用同源、同坐标的未降采样 PCD，或在首页选择仅用制图 PCD。");
            Cell=idx;
        }
        progress?.Invoke("拟合局部坡面与连续地面");
        FindSurface();
        progress?.Invoke(Indoor?"核对室内地板、连续结构与孤点":"逐格复核低障碍与高处投影");
        Generated=Indoor?IndoorSurface(pc,advice.Floor):Classify(pc);
        SetRange(allowed??Generated);
    }
    // 同一场地的点云也可能使用不同的高度基准。抽样核对同格是否有接近的回波。
    bool HeightMatches(Cloud pc,Cloud dense,int[] idx) {
        var sample=new int[W*H];
        int n=0, hits=0;
        for(int i=0;i<Cell.Length;i+=Math.Max(1,Cell.Length/5000)) {
            int k=Cell[i];
            if(k<0||sample[k]!=0||!Map.IsOccupied(Map.Pixels[k]))continue;
            sample[k]=i+1;n++;
        }
        for(int i=0;i<idx.Length;i++) {
            int k=idx[i];
            if(k<0||sample[k]==0)continue;
            if(Math.Abs(pc.Z[sample[k]-1]-dense.Z[i])<=.055){hits++;sample[k]=0;}
        }
        return n>0 && hits>=n*.80;
    }
    public static bool Finite(float a) => !float.IsNaN(a) && !float.IsInfinity(a);
    public double ShiftX => OriginX-Map.X;
    public double ShiftY => OriginY-Map.Y;
    // 保存器可能舍入 YAML 原点。仅在局部邻域按占用重合度校验，绝不平移实际栅格。
    void Match(Cloud pc) {
        OriginX=Map.X; OriginY=Map.Y;
        int hop=Math.Max(1,pc.Count/260000);
        var filled=new bool[W*H];var stamp=new int[W*H];int attempt=0;
        for(int i=0;i<filled.Length;i++) filled[i]=Map.IsOccupied(Map.Pixels[i]);
        int score(double ox,double oy,int stride) {
            int hits=0;attempt++;
            for(int i=0;i<pc.Count;i+=stride) {
                if(!Finite(pc.Z[i]))continue;
                double x=pc.X[i]-ox,y=pc.Y[i]-oy;
                double u=(x*cs+y*sn)/step, v=(y*cs-x*sn)/step;
                if(!(u>=0&&u<W&&v>=0&&v<H))continue;
                int k=(H-1-(int)v)*W+(int)u;
                if(filled[k] && stamp[k]!=attempt) {stamp[k]=attempt;hits++;}
            }
            return hits;
        }
        Hits=BeforeHits=score(Map.X,Map.Y,1);
        // 室内地板、顶面覆盖整片房间。为少数缺测格平移会让薄墙落到邻格。
        if(Indoor || Hits==Map.Occupied || Math.Abs(Map.Yaw)>1e-8) return;
        int best=score(Map.X,Map.Y,hop);
        double bx=Map.X,by=Map.Y;
        for(int pass=0;pass<2;pass++) for(int axis=0;axis<2;axis++) {
            double orig=axis==0?Map.X:Map.Y;
            double stepSize=pass==0?R/8:R/64;
            double start=axis==0?bx:by;
            int half=pass==0?10:7;
            var candidates=new HashSet<double>();
            for(int i=-half;i<=half;i++) {
                double v=start+i*stepSize;
                candidates.Add((double)(float)v);
                candidates.Add((double)(float)Math.Round(v,pass==0?2:3));
            }
            foreach(double v in candidates) {
                if (Math.Abs(v-orig)>R*1.26) continue;
                double x=axis==0?v:bx,y=axis==0?by:v;
                int s=score(x,y,hop);
                if(s>best) {best=s;bx=x;by=y;}
            }
        }
        int checkedHits=score(bx,by,1);
        if(checkedHits-BeforeHits>Map.Occupied*.003 || checkedHits==Map.Occupied) {
            OriginX=bx;OriginY=by;Hits=checkedHits;
        }
    }
    public int Index(float px,float py) {
        double x=px-OriginX,y=py-OriginY;
        double u=(x*cs+y*sn)/step,v=(y*cs-x*sn)/step;
        return u>=0&&v>=0&&u<W&&v<H ? (H-1-(int)v)*W+(int)u : -1;
    }
    int Project(Cloud pc,int[] cell) {
        int common=0;
        var matched=new bool[W*H];
        for(int i=0;i<pc.Count;i++) {
            float z=pc.Z[i];int k=cell[i]=Finite(z)?Index(pc.X[i],pc.Y[i]):-1;
            if(k<0)continue;
            if(!matched[k] && Map.IsOccupied(Map.Pixels[k])) {matched[k]=true;common++;}
            if(z<Bottom[k]) {
                Bottom[k]=z;
                Colors[k]=pc.Color==null?-1:pc.Color[i];
            }
            if(z>Top[k])Top[k]=z;
        }
        return common;
    }
    // 在物理尺度相近的小块上拟合斜平面，剔除离群点。中位偏低值减小树冠和车身的干扰。
    void FindSurface() {
        // 室内用较小的拟合块，避免坡脚和上层平台的高度被相邻地板拉低。
        tile=Math.Max(1,(int)Math.Min(128,Math.Round((Indoor ? .16 : .255)/R)));
        nx=(W+tile-1)/tile;ny=(H+tile-1)/tile;
        double size=tile*R;
        patches=new Patch[nx*ny];
        float[] samples=new float[tile*tile];
        for(int y=0;y<ny;y++)for(int x=0;x<nx;x++) {
            int m=0;
            for(int j=y*tile;j<Math.Min(H,(y+1)*tile);j++)
                for(int i=x*tile;i<Math.Min(W,(x+1)*tile);i++) {
                    float val=Bottom[j*W+i];
                    if(Finite(val))samples[m++]=val;
                }
            if(m>0)Array.Sort(samples,0,m);
            patches[y*nx+x].Mid=m==0 ? double.NaN : samples[(int)((m-1)*.40+.499)];
        }
        var dx=new double[49];var dy=new double[49];var h=new double[49];var median=new double[49];
        for(int y=0;y<ny;y++)for(int x=0;x<nx;x++) {
            int center=y*nx+x;
            int n=0;
            for(int j=Math.Max(0,y-3);j<=Math.Min(ny-1,y+3);j++)
                for(int i=Math.Max(0,x-3);i<=Math.Min(nx-1,x+3);i++) {
                    double a=patches[j*nx+i].Mid;
                    if(double.IsNaN(a))continue;
                    dx[n]=i-x;dy[n]=j-y;h[n]=median[n]=a;n++;
                }
            if(n<12)continue;
            Array.Sort(median,0,n);
            double z=median[(n-1)*2/5], a1=0,a2=0;
            int used=0;
            for(int pass=0;pass<4;pass++) {
                double sx=0,sy=0,sz=0,xx=0,yy=0,xy=0,xz=0,yz=0;
                used=0;
                for(int k=0;k<n;k++) {
                    double u=dx[k],v=dy[k],w=h[k];
                    double tol=pass==0?.06+.19*size*Math.Sqrt(u*u+v*v):pass==1?.082:pass==2?.048:.032;
                    if(Math.Abs(w-z-u*a1-v*a2)>tol)continue;
                    used++;sx+=u;sy+=v;sz+=w;xx+=u*u;yy+=v*v;xy+=u*v;xz+=u*w;yz+=v*w;
                }
                if(used<12)break;
                xx-=sx*sx/used;xy-=sx*sy/used;yy-=sy*sy/used;xz-=sx*sz/used;yz-=sy*sz/used;
                double det=xx*yy-xy*xy;
                if(det<1) {used=0;break;}
                a1=(xz*yy-yz*xy)/det;a2=(yz*xx-xz*xy)/det;z=(sz-sx*a1-sy*a2)/used;
            }
            if (used<12 || a1*a1+a2*a2>size*size*.22*.22) continue;
            int close=0,ok=0;
            for(int k=0;k<n;k++) {
                double err=h[k]-z-a1*dx[k]-a2*dy[k];
                if(Math.Abs(err)>.036)continue;
                ok++;if(Math.Abs(dx[k])<=1&&Math.Abs(dy[k])<=1)close++;
            }
            if(ok<Math.Max(12,n*.52)||close<3)continue;
            patches[center].Good=true;patches[center].Z=z;
            patches[center].Dx=a1;patches[center].Dy=a2;
        }
        // 对齐斜率后再比较相邻块，防止爬到车顶、台阶或平台。
        int[] todo=new int[patches.Length];
        var sizes=new List<int>{0};
        for(int t=0;t<patches.Length;t++) {
            if(!patches[t].Good || patches[t].Group!=0)continue;
            int group=sizes.Count, count=1;
            todo[0]=t;patches[t].Group=group;
            for(int k=0;k<count;k++) {
                int i=todo[k], x=i%nx, y=i/nx;
                var p=patches[i];
                for(int dir=0;dir<4;dir++) {
                    int du=dir==0?-1:dir==1?1:0,dv=dir==2?-1:dir==3?1:0;
                    if(x+du<0||x+du>=nx||y+dv<0||y+dv>=ny)continue;
                    int j=i+du+dv*nx;var q=patches[j];
                    if(!q.Good||q.Group!=0)continue;
                    double dz=q.Z-p.Z;
                    if(Math.Abs(dz)>.22*size+.014 || Math.Abs(dz-(du*(p.Dx+q.Dx)+dv*(p.Dy+q.Dy))*.5)>.033)continue;
                    patches[j].Group=group;todo[count++]=j;
                }
            }
            sizes.Add(count);
        }
        int largest=sizes.Max();
        int min=Math.Max(12,(int)Math.Ceiling(Math.Min(14.0/(size*size),largest*.33)));
        for(int i=0;i<patches.Length;i++) {
            if(sizes[patches[i].Group]<min)patches[i].Group=0;
        }
        // 路缘两侧同时进入拟合窗口时，靠道路一侧也可能丢掉一条平地。
        // 仅从原有坡面向外核对一块。用另外两排的实测落差保留路缘本身。
        if(!Indoor&&tile>=2)FitCurbEdges();
        for(int y=0;y<H;y++) for(int x=0;x<W;x++) {
            int k=y*W+x, u=x/tile,v=y/tile;
            var p=patches[v*nx+u];
            if(p.Group==0)continue;
            float z=(float)(p.Z+p.Dx*((x+.5)/tile-u-.5)+p.Dy*((y+.5)/tile-v-.5));
            if(!p.Good && (!Finite(Bottom[k])||Bottom[k]<z-.025||Top[k]>z+.025||Top[k]-Bottom[k]>.030))continue;
            Region[k]=p.Group;
            Floor[k]=z;
        }
    }

    void FitCurbEdges() {
        int[] directions={1,-1,nx,-nx};
        for(int y=4;y<ny-4;y++)for(int x=4;x<nx-4;x++){
            int k=y*nx+x;
            if(patches[k].Group!=0||double.IsNaN(patches[k].Mid))continue;
            foreach(int d in directions) {
                var p=patches[k-d];
                if(!p.Good||p.Group==0)continue;
                // 对面必须是独立拟合的下层地面，连续向下的楼梯不作路缘处理。
                var lower=patches[k+4*d];
                if(!lower.Good||lower.Group==0||lower.Group==p.Group)continue;
                int side=Math.Abs(d)==1?nx:1;
                double rise=Math.Sign(d)*(side==nx?p.Dx:p.Dy);
                double across=side==nx?p.Dy:p.Dx;
                bool curb=true;
                for(int j=-1;j<=1;j++) {
                    int b=k+j*side;
                    double z=p.Z+rise+j*across;
                    double drop=z+2*rise-patches[b+2*d].Mid;
                    if(!patches[b-d].Good||patches[b-d].Group!=p.Group ||
                       !patches[b+4*d].Good||patches[b+4*d].Group!=lower.Group ||
                       !(Math.Abs(patches[b+2*d].Mid-patches[b+4*d].Z)<=.040 &&
                       Math.Abs(patches[b].Mid-z)<=.020 &&
                       Math.Abs(patches[b+d].Mid-z-rise)<=.030 && drop>=.09 && drop<=.25)){
                        curb=false;break;
                    }
                }
                if(!curb)continue;
                p.Z+=rise;p.Mid=patches[k].Mid;p.Good=false;
                patches[k]=p;break;
            }
        }
    }

    // 台阶仅证明两端有独立平台，不能作为车辆连通关系。
    HashSet<int> StairPlatforms(int main,byte[] bits) {
        var links=new Dictionary<(int a,int b),int>();
        var supported=new HashSet<(int a,int b)>();
        int margin=Math.Max(1,(int)Math.Round(.40/R)),limit=(int)Math.Ceiling(5/R);
        void Scan(int start,int length,int stride) {
            int last=-1;
            for(int x=0,k=start;x<length;x++,k+=stride) {
                int b=Region[k];
                if(b==0)continue;
                int prev=last;last=x;
                if(prev<margin||x+margin>=length||x-prev>limit)continue;
                int a=Region[start+prev*stride];
                if(a==b)continue;
                int i=start+(prev-margin)*stride,j=k+margin*stride;
                if(Region[i]!=a||Region[j]!=b||(bits[i]&10)!=10||(bits[j]&10)!=10)continue;
                double dz=Bottom[j]-Bottom[i];
                if(Math.Abs(dz)<.23)continue;
                int sign=Math.Sign(dz),first=0,end=0;
                // 多次同向抬升，踏面之间有实测平段。空洞、反跳和大落差均断开。
                for(int s=i+stride;s<=j;s+=stride) {
                    double rise=sign*(Bottom[s]-Bottom[s-stride]);
                    if(!(rise>=-.038&&rise<=.225)){end=0;break;}
                    if(rise<=.08)continue;
                    if(end!=0&&s-end<2*stride){end=0;break;}
                    if(first==0)first=s;
                    end=s;
                }
                if(end<=first)continue;
                var pair=a<b?(a,b):(b,a);
                links.TryGetValue(pair,out int count);
                links[pair]=count+1;
            }
        }
        for(int y=0;y<H;y++)Scan(y*W,W,1);
        for(int x=0;x<W;x++)Scan(x,H,W);
        void Collect(double spacing) {
            foreach(var link in links)if(link.Value*spacing>=.30)supported.Add(link.Key);
            links.Clear();
        }
        Collect(R);
        // 融合坐标会旋转梯段。沿两条对角线独立复核，按实际采样距离和垂直线距计量。
        // 只确认两侧平台，踏步、临边与通行检查仍由原有规则处理。
        if(Map.Layer>0&&W>1&&H>1){
            double step=R*Math.Sqrt(2);
            margin=Math.Max(1,(int)Math.Round(.40/step));limit=(int)Math.Floor(5/step);
            for(int dx=-1;dx<=1;dx+=2){
                for(int x=0;x<W;x++)Scan(x,Math.Min(H,dx>0?W-x:x+1),W+dx);
                for(int y=1;y<H;y++)Scan(y*W+(dx>0?0:W-1),Math.Min(H-y,W),W+dx);
                Collect(R/Math.Sqrt(2));
            }
        }
        var platforms=new HashSet<int>{main};
        int before;
        do {
            before=platforms.Count;
            foreach(var (a,b) in supported) {
                if(platforms.Contains(a))platforms.Add(b);
                if(platforms.Contains(b))platforms.Add(a);
            }
        }while(platforms.Count!=before);
        platforms.Remove(main);
        return platforms;
    }
    // 主路和普通支路仍须同坡面，其他平台必须另有连续踏步和实测内区支持。
    // 先在有净空的地面内部找连通区，再向实测边缘回扩，防止穿过车身间隙和栏杆。
    bool[] Interior(byte[] bits,out bool[] envelope,out bool stepped) {
        int n=Region.Length, wide=0,multiple=0;
        stepped=false;
        envelope=new bool[n];
        var gap=new int[n];
        var small=new int[n];
        for(int k=0;k<n;k++) {
            if((bits[k]&2)>0) {wide++;if((bits[k]&8)!=0)multiple++;}
        }
        Sparse=multiple<wide*.40;
        for(int k=0;k<n;k++) {
            if(Region[k]==0)continue;
            if((bits[k]&32)!=0) {
                if(Sparse || Top[k]-Floor[k]>.24 || Bottom[k]-Floor[k]<-.10)continue;
                int u=k%W,v=k/W,adjacent=0;
                for(int y=Math.Max(0,v-1);y<=Math.Min(H-1,v+1);y++)
                    for(int x=Math.Max(0,u-1);x<=Math.Min(W-1,u+1);x++)
                        if((bits[y*W+x]&32)!=0)adjacent++;
                if(adjacent>=4)continue;
            }
            gap[k]=1000000;
        }
        // 两遍八邻域距离，直线步长 10，对角步长 14。
        Distance(gap);
        int radius=(int)Math.Ceiling(.48/R*10);
        var q=new int[n];
        int best=0, winner=0, id=0;
        var branches=new HashSet<int>();
        for(int k=0;k<n;k++) {
            if(gap[k]<radius || small[k]!=0)continue;
            int tail=1;small[k]=++id;q[0]=k;
            for(int p=0;p<tail;p++) {
                int a=q[p],x=a%W;
                for(int j=0;j<4;j++) {
                    int b=j==0?a-1:j==1?a+1:j==2?a-W:a+W;
                    if((j==0&&x==0)||(j==1&&x==W-1)||b<0||b>=n||Region[b]!=Region[a]||small[b]!=0||gap[b]<radius)continue;
                    q[tail++]=b;small[b]=id;
                }
            }
            if(tail>best){winner=id;best=tail;}
            // 净空收缩会截断窄路口。只复核成片、以多次贴地回波为主的内区。
            if(!Sparse && string.IsNullOrEmpty(Detail) && tail*R*R>=14) {
                int measured=0;
                for(int i=0;i<tail;i++) {
                    int b=q[i];
                    if((bits[b]&11)==10)measured++;
                }
                if(measured>=tail*.80)branches.Add(id);
            }
        }
        var ok=new bool[n];
        if(winner==0 || best*R*R<.36)return ok;
        int group=Region[Array.IndexOf(small,winner)];
        for(int k=0;k<n;k++)q[k]=small[k]==winner?0:1000000;
        Distance(q);
        // 保持主路范围不变。支路单独计算到内区的距离，仅供后续实测复核。
        branches.Remove(winner);
        var platforms=!Sparse && string.IsNullOrEmpty(Detail)?StairPlatforms(group,bits):null;
        stepped=platforms!=null && platforms.Count>0;
        if(branches.Count>0) {
            for(int k=0;k<n;k++)
                small[k]=Region[k]==group && small[k]!=0 && branches.Contains(small[k])?0:1000000;
            Distance(small);
        }
        // 稀疏点云同一格可能漏采车身或低矮物，保留邻近的一圈，并把成片低凸起交给人工。
        if(Sparse)for(int y=0;y<H;y++){
            int s=0;
            for(int x=0;x<W;x++) {
                int k=y*W+x;
                if((bits[k]&16)!=0 && Top[k]-Floor[k]<.25) {
                    int strong=0;
                    for(int v=Math.Max(y-2,0);v<=Math.Min(y+2,H-1);v++)
                        for(int u=Math.Max(x-2,0);u<=Math.Min(x+2,W-1);u++)
                            if((bits[v*W+u]&32)!=0 && Top[v*W+u]-Floor[v*W+u]>.25)strong++;
                    if(strong==0)s++;
                }
                small[k]=s+(y==0?0:small[k-W]);
            }
        }
        int margin=Sparse?(int)Math.Ceiling(.23/R*10):0;
        int range=Math.Min(Math.Max(W,H),(int)Math.Ceiling(1.65/R));
        for(int k=0;k<n;k++) {
            if(gap[k]==0)continue;
            if(Region[k]!=group) {
                if(stepped && platforms.Contains(Region[k]) &&
                   (bits[k]&11)==10 && !NearDrop(k))ok[k]=envelope[k]=true;
                continue;
            }
            if(q[k]>radius+10) {
                if(branches.Count>0 && small[k]<=radius+10)ok[k]=true;
                continue;
            }
            envelope[k]=true;
            if(gap[k]<=margin || q[k]>radius-Math.Min(radius/2,margin)+(Sparse?0:10))continue;
            if(Sparse) {
                int x=k%W,y=k/W;
                int l=Math.Max(0,x-range),r=Math.Min(W-1,x+range),t=Math.Max(0,y-range),b=Math.Min(H-1,y+range);
                int count=small[b*W+r]-(l==0?0:small[b*W+l-1])-(t==0?0:small[(t-1)*W+r])+(l==0||t==0?0:small[(t-1)*W+l-1]);
                if(count>=3)continue;
            }
            ok[k]=true;
        }
        return ok;
    }
    void Distance(int[] a) {
        for(int pass=0;pass<2;pass++) {
            int s=pass==0?1:-1;
            for(int j=0;j<H;j++) {
                int y=pass==0?j:H-1-j;
                for(int i=0;i<W;i++) {
                    int k=y*W+(pass==0?i:W-1-i);
                    if(a[k]==0)continue;
                    int d=a[k];
                    if(i>0)d=Math.Min(d,a[k-s]+10);
                    if(j>0){
                        d=Math.Min(d,a[k-s*W]+10);
                        if(i>0)d=Math.Min(d,a[k-s*W-s]+14);
                        if(i<W-1)d=Math.Min(d,a[k-s*W+s]+14);
                    }
                    a[k]=d;
                }
            }
        }
    }
    public bool Sparse;
    byte[] Classify(Cloud initial) {
        var near=new byte[W*H];
        void check(Cloud pc,int[] cells) {
            for(int i=0;i<pc.Count;i++) {
                int k=cells==null?Index(pc.X[i],pc.Y[i]):cells[i];
                if(k<0||Region[k]==0||!Finite(pc.Z[i]))continue;
                double dz=pc.Z[i]-Floor[k];
                if(dz<-.072 || (dz>.046&&dz<=3.0)) near[k]|=1;
                if(dz>=-.060 && dz<=.040) {
                    // 定位点云可能是密集点云的子集，两份文件的同一点不能重复作证。
                    if(cells!=null && (near[k]&2)>0)near[k]|=8;
                    near[k]|=2;
                }
                if(dz>.075 && dz<=.24)near[k]|=16;
                if(dz<-.10 || (dz>.065 && dz<=3))near[k]|=32;
                if(dz>3.0) {
                    near[k]|=4;
                    // 还要核对实测高差，避免坡面拟合的毫米级偏差将边界回波算作高空。
                    if(pc.Z[i]-Bottom[k]<=3.0f)near[k]|=1;
                }
            }
        }
        check(Points,Cell);
        if(Points!=initial)check(initial,null);
        var safe=InteriorMask=Interior(near,out var envelope,out bool stepped);
        for(int k=0;k<Class.Length;k++) {
            if(!Map.IsOccupied(Map.Pixels[k]))continue;
            byte bits=near[k];
            Kind kind=Kind.Solid;
            if(envelope[k] && !Sparse && bits==11 && Top[k]-Floor[k]<=.060 && Bottom[k]-Floor[k]>=-.066 &&
               Bottom[k]-Floor[k]<=.015 && Top[k]-Bottom[k]<=.066) {
                // 多次贴地实测下孤立的厘米级散点，不能属于连续凸起。
                bool alone=true;
                int u=k%W, v=k/W;
                for(int j=Math.Max(0,v-2);j<=Math.Min(H-1,v+2)&&alone;j++)
                    for(int i=Math.Max(0,u-2);i<=Math.Min(W-1,u+2);i++)
                        if((j*W+i!=k && (near[j*W+i]&1)!=0)||!safe[j*W+i]) {alone=false;break;}
                if(alone)bits=2;
            }
            bool split=Top[k]-Bottom[k]>=.078 && Top[k]-Floor[k]<=3;
            if(safe[k] && !split && (bits&3)==2 &&
               ((bits&8)!=0||patches[(k/W)/tile*nx+(k%W)/tile].Good)) {
                kind=(bits&4)>0?Kind.High:Kind.Ground;

            } else if(Region[k]!=0 && Finite(Bottom[k]) &&
                      (Bottom[k]-Floor[k]>3 || (Bottom[k]-Floor[k]>-.10 && Top[k]-Floor[k]<.24))) {
                kind=Kind.Check;

            }
            Class[k]=kind;
        }
        return RoadSurface(near,envelope,stepped);
    }
    internal void SetRange(byte[] values) {
        if(values.Length!=Allowed.Length)throw new InvalidDataException("道路范围尺寸不一致。");
        for(int k=0;k<values.Length;k++)SetRoad(k,values[k]);
    }
    internal void SetRoad(int k,byte value) {
        if(Allowed[k]==value)return;
        Allowed[k]=value;
        int d=value==0?-1:1;
        RoadCells+=d;
        if(Candidate(k))AutoCount+=d;
        if(Class[k]==Kind.High)HighCount+=d;
        if(Class[k]==Kind.Check)ReviewCount+=d;
    }
    internal bool Candidate(int k,bool includeHigh=true) => Class[k]==Kind.Ground||Class[k]==Kind.Isolated||(includeHigh&&Class[k]==Kind.High);
    public bool Eligible(int k,bool includeHigh=true) => Allowed[k]!=0 && Candidate(k,includeHigh);
    internal bool InEditArea(int k) => Indoor||Allowed[k]!=0;
    public string Summary => $"对齐 {Hits:N0}/{Map.Occupied:N0}  ·  ΔX {ShiftX*100:+0.###;-0.###;0} cm   ΔY {ShiftY*100:+0.###;-0.###;0} cm";
}
}
