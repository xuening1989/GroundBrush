using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace GroundBrush {
internal sealed class PathCheck {
    internal PointF[] Line;
    internal int Hit=-1, Outside=-1, Inscribed=-1;
    internal double Length, Curvature, Deviation;
    internal int Peak;
    internal int Tight=-1;
    internal double Shortfall,PushX,PushY,Rotate;
    internal bool Clear=>Hit<0&&Outside<0&&Inscribed<0;
    internal bool Buffer=true;
}
internal sealed class Trip {
    internal readonly PathCheck Direct;
    internal PathCheck Route;
    internal PathCheck Comparison;
    internal int[] RangeGaps;
    internal readonly double Limit;
    internal Trip(PathCheck direct,double limit){Direct=direct;Limit=limit;}
    internal bool Within(double deviation)=>deviation<=Limit+1e-6;
    internal bool InBand=>Route!=null&&Within(Route.Deviation);
    internal string Verdict {
        get {
            if(Direct.Clear)return Direct.Buffer?"直线通过":Route==Direct?"直线可过，净空不足":"直线余量小，优先绕行";
            if(Route==null)return "未找到通过复核的曲线";
            if(!InBand)return "需提前改线，超出侧移范围";
            return Route.Buffer?"限宽内有几何通路":"限宽内有通路，净空不足";
        }
    }
}
internal sealed partial class Passage {
    internal readonly Map Map;
    internal Vehicle Car=>Field.Car;
    internal readonly NavField Field;
    internal readonly byte[] Pixels,Range;
    readonly int w,h;
    readonly double r;
    internal Passage(Map map,byte[] pixels,byte[] range,Vehicle vehicle) {
        Map=map;Pixels=pixels;Range=range;
        w=map.W;h=map.H;r=map.Resolution;
        Field=new NavField(map,pixels,range,vehicle);
    }
    internal PointF XY(int k)=>new PointF(k%w+.5f,k/w+.5f);
    internal int Cell(PointF p)=>p.X<0||p.Y<0||p.X>=w||p.Y>=h?-1:(int)p.Y*w+(int)p.X;
    internal string World(int k) {
        if(k<0)return "图外";
        var p=XY(k);double u=p.X*r,v=(h-p.Y)*r,c=Math.Cos(Map.Yaw),s=Math.Sin(Map.Yaw);
        return $"({Map.X+c*u-s*v:F2}, {Map.Y+s*u+c*v:F2})";
    }
    static double Norm(double x,double y)=>Math.Sqrt(x*x+y*y);
    static double Length(PointF a,PointF b)=>Norm(a.X-b.X,a.Y-b.Y);
    static PointF Lerp(PointF a,PointF b,double t)=>new PointF((float)(a.X+t*(b.X-a.X)),(float)(a.Y+t*(b.Y-a.Y)));

    // 每个占用格按方格处理，四轴分离测试同时覆盖车角、长边和车身内部。
    // 右图行向下，方向也在同一像素坐标系内定义。膨胀代价不重复加到车宽上。
    void Sweep(PathCheck q,PointF p,double c,double s,double margin,int index=-1) {
        int center=Cell(p);
        if(center<0){q.Outside=0;return;}
        if(Range!=null&&Range[center]==0&&q.Outside<0)q.Outside=center;
        if(Field.Cost(center)>=253&&q.Inscribed<0)q.Inscribed=center;
        double a=(Car.Nose+Car.Tail)*.5+margin,b=Car.Half+margin;
        double u=(Car.Nose-Car.Tail)*.5;
        double px=p.X*r+c*u,py=p.Y*r+s*u;
        double ca=Math.Abs(c),sa=Math.Abs(s),ex=a*ca+b*sa,ey=a*sa+b*ca;
        if(px-ex<0||px+ex>=w*r||py-ey<0||py+ey>=h*r){q.Outside=center;return;}
        // 普通绕行净空从实车外沿量起。已加入的 padding 不重复计算。
        double extra=Math.Max(0,Vehicle.Clearance-Car.Padding);
        double span=(ca+sa)*extra;
        if(Math.Min(Math.Min(px-ex,w*r-px-ex),Math.Min(py-ey,h*r-py-ey))<span)q.Buffer=false;
        int x0=Math.Max(0,(int)((px-ex-span)/r)),x1=Math.Min(w-1,(int)((px+ex+span)/r));
        int y0=Math.Max(0,(int)((py-ey-span)/r)),y1=Math.Min(h-1,(int)((py+ey+span)/r));
        double half=r*.5*(ca+sa);
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
            int k=y*w+x;
            double dx=(x+.5)*r-px,dy=(y+.5)*r-py;
            double da=Math.Abs(c*dx+s*dy)-a-half,db=Math.Abs(c*dy-s*dx)-b-half;
            double dw=Math.Abs(dx)-ex-r*.5,dh=Math.Abs(dy)-ey-r*.5;
            if(da>extra||db>extra||dw>span||dh>span)continue;
            bool block=Field.Dist[k]==0;
            if(block)q.Buffer=false;
            if(block&&index>=0){
                // 复用分离轴的余量。只记录净空侵入最深的位置和最短退出方向，不改变碰撞判据。
                double gap=Math.Max(Math.Max(da,db)-extra,Math.Max(dw,dh)-span);
                if(-gap>q.Shortfall){
                    q.Tight=index;q.Shortfall=-gap;
                    double dc=-s*Math.Sign(c),ds=c*Math.Sign(s);
                    if(Math.Max(da,db)-extra>=Math.Max(dw,dh)-span){
                        bool along=da>=db;
                        double sign=Math.Sign(along?c*dx+s*dy:c*dy-s*dx);
                        q.PushX=sign*(along?-c:s);
                        q.PushY=sign*(along?-s:-c);
                        q.Rotate=sign*(along?c*dy-s*dx:-(c*dx+s*dy+u))-r*.5*(dc+ds);
                    }else{
                        q.PushX=dw>=dh?-Math.Sign(dx):0;
                        q.PushY=dw>=dh?0:-Math.Sign(dy);
                        q.Rotate=dw>=dh?-q.PushX*s*u-dc*(a+extra)-ds*(b+extra)
                                          :q.PushY*c*u-ds*(a+extra)-dc*(b+extra);
                    }
                }
            }
            if(da>0||db>0||dw>0||dh>0)continue;
            int cost=Field.Cost(k);
            if(cost>q.Peak)q.Peak=cost;
            if(block&&q.Hit<0)q.Hit=k;
        }
    }
    // 沿折线按米等距插值。高斯平滑使用端点外延，起点、终点不漂移。
    PointF[] Resample(IList<PointF> path,double spacing) {
        var d=new double[path.Count];
        for(int i=1;i<path.Count;i++)d[i]=d[i-1]+Length(path[i],path[i-1]);
        double length=d[d.Length-1];int n=Math.Max(1,(int)Math.Ceiling(length*r/spacing));
        var p=new PointF[n+1];p[0]=path[0];p[n]=path[path.Count-1];
        for(int i=1,j=1;i<n;i++){
            double t=length*i/n;
            while(j<d.Length-1&&d[j]<t)j++;
            p[i]=Lerp(path[j-1],path[j],(t-d[j-1])/(d[j]-d[j-1]));
        }
        return p;
    }
    PointF[] Smooth(PointF[] p,double sigma,double step) {
        int n=p.Length-1;if(n<3)return p;
        int length=Math.Min(n,(int)Math.Ceiling(sigma*4/step));
        var weights=new double[length+1];double total=1;
        for(int j=1;j<=length;j++){weights[j]=Math.Exp(-.5*Math.Pow(step*j/sigma,2));total+=2*weights[j];}
        var z=new PointF[p.Length];z[0]=p[0];z[n]=p[n];
        for(int i=1;i<n;i++) {
            double x=p[i].X,y=p[i].Y;
            for(int j=1;j<=length;j++){
                var l=i>=j?p[i-j]:Lerp(p[j-i],p[0],2);
                var t=i+j<=n?p[i+j]:Lerp(p[2*n-i-j],p[n],2);
                x+=(l.X+t.X)*weights[j];y+=(l.Y+t.Y)*weights[j];
            }
            z[i]=new PointF((float)(x/total),(float)(y/total));
        }
        return z;
    }
    // 搜索带和扫掠共用点到有限线段的距离，含首尾两个圆弧。
    readonly struct Segment {
        readonly double x,y,dx,dy,length;
        internal Segment(PointF a,PointF b){
            x=a.X;y=a.Y;length=Length(a,b);dx=(b.X-x)/length;dy=(b.Y-y)/length;
        }
        double Along(double u,double v)=>Math.Max(0,Math.Min(length,(u-x)*dx+(v-y)*dy));
        internal PointF Shift(PointF p,double d)=>new PointF((float)(p.X+dx*d),(float)(p.Y+dy*d));
        internal double Distance(double u,double v){
            double along=Along(u,v);
            return Norm(u-x-along*dx,v-y-along*dy);
        }
        internal PointF Project(PointF p,double limit) {
            double along=Along(p.X,p.Y);
            double a=x+dx*along,b=y+dy*along,d=Norm(p.X-a,p.Y-b);
            if(d<=limit)return p;
            return new PointF((float)(a+(p.X-a)*limit/d),(float)(b+(p.Y-b)*limit/d));
        }
    }
    // 覆盖相邻采样之间的平移和转向，预留半步的角点位移。
    double Margin(double step,bool direct)=>.5*step*(direct?1:1+Car.Round/Car.Turn);
    PathCheck Inspect(PointF[] line,Segment axis,bool direct) {
        var q=new PathCheck{Line=line};
        int last=line.Length-1;
        for(int i=0;i<=last;i++){
            var p=line[i];var a=line[Math.Max(0,i-1)];var b=line[Math.Min(i+1,last)];
            double span=Length(a,b);
            if(span<1e-6){q.Outside=Math.Max(0,Cell(p));return q;}
            if(i>0)q.Length+=Length(p,a)*r;
            if(!direct)q.Deviation=Math.Max(q.Deviation,r*axis.Distance(p.X,p.Y));
            if(!direct&&i>0&&i<last){
                double denom=Length(a,p)*Length(b,p)*span*r;
                if(denom<1e-12){q.Outside=Math.Max(0,Cell(p));return q;}
                double curvature=2*Math.Abs((double)(p.X-a.X)*(b.Y-p.Y)-(double)(p.Y-a.Y)*(b.X-p.X))/denom;
                q.Curvature=Math.Max(q.Curvature,curvature);
            }
            double margin=Margin(r*Math.Max(Length(a,p),Length(b,p)),direct);
            // 直线和末段试探只作判定，只有搜索得到的曲线参与局部微调。
            Sweep(q,p,(b.X-a.X)/span,(b.Y-a.Y)/span,margin,direct?-1:i);
        }
        return q;
    }
    // 只微调已能通过车身检查的限宽曲线。通过局部平移和改变切线改善车角净空。
    PathCheck ImproveClearance(PathCheck original,Segment axis,double limit,double spacing) {
        var line=(PointF[])original.Line.Clone();
        int last=line.Length-1;
        var arc=new double[line.Length];
        var move=new (double x,double y)[line.Length];
        double sigma=1.5*Car.Round,variance=sigma*sigma;
        var q=original;
        for(int step=0;step<48&&q.Tight>=0;step++){
            for(int i=1;i<=last;i++)arc[i]=arc[i-1]+r*Length(line[i-1],line[i]);
            int k=q.Tight,l=Math.Max(0,k-1),h=Math.Min(q.Line.Length-1,k+1);
            double ds=arc[last]/(q.Line.Length-1);
            double Position(int i)=>step==0?arc[i]:ds*i;
            double at=Position(k);
            double span=r*Length(q.Line[l],q.Line[h]);
            double nx=(q.Line[l].Y-q.Line[h].Y)*r/span,ny=(q.Line[h].X-q.Line[l].X)*r/span;
            // 高斯权重及其导数沿弧长分摊位移和转角，两端镜像抵消，端点固定。
            (double x,double y) Weight(double d) {
                double w=Math.Exp(-.5*d*d/variance),turn=q.Rotate*d/variance;
                return (w*(q.PushX+nx*turn),w*(q.PushY+ny*turn));
            }
            (double x,double y) Shift(double pos) {
                if(pos<=0||pos>=arc[last])return (0,0);
                var a=Weight(pos-at);
                var b=Weight(-pos-at);
                var c=Weight(2*arc[last]-pos-at);
                return (a.x-b.x-c.x,a.y-b.y-c.y);
            }
            var mid=Shift(at);var pre=Shift(Position(l));var post=Shift(Position(h));
            double gain=q.PushX*mid.x+q.PushY*mid.y+q.Rotate*((post.x-pre.x)*nx+(post.y-pre.y)*ny)/span;
            if(gain<=0)break;
            // 首轮补足差值并多留 1 mm，后续在两侧交替受限时加速修正。总移动量仍受限。
            double amount=Math.Min(Vehicle.Clearance,(q.Shortfall+.001)*(step==0?1:1.6)/gain);
            for(int i=1;i<last;i++){
                if(Math.Abs(arc[i]-at)>5*sigma)continue;
                var d=Shift(arc[i]);
                move[i].x+=amount*d.x;move[i].y+=amount*d.y;
                if(Norm(move[i].x,move[i].y)>Vehicle.Clearance)return original;
                line[i]=new PointF((float)(original.Line[i].X+move[i].x/r),(float)(original.Line[i].Y+move[i].y/r));
            }
            q=Inspect(Resample(line,spacing),axis,false);
            if(!q.Clear||q.Deviation>limit)break;
            if(q.Buffer&&q.Curvature<=1/Car.Turn)return q;
        }
        return original;
    }
    // 仅在原折线没有满足净空的解时，复用同一次搜索的点。引导点仍须经完整平滑和扫掠。
    List<PointF> AlignPassage(List<PointF> cells,Segment axis,double spacing,PointF? focus=null) {
        int last=cells.Count-1,tail=last;
        double diameter=2*Car.Round/r;
        double narrow=Car.Round+Math.Max(0,Vehicle.Clearance-Car.Padding);
        double Gap(int i)=>Field.Dist[Cell(cells[i])];
        if(!focus.HasValue&&Gap(last)<narrow){
            // 从车身外接直径的 1～8 倍内寻找提前转向的位置。只取可行集合中的实际点。
            var entries=new List<int>();
            bool buffered=false;
            for(int i=last-1;i>0;i--){
                double d=Length(cells[i],cells[last]);
                if(d<diameter)continue;
                if(d>8*diameter)break;
                var q=new PathCheck();
                Sweep(q,cells[last],(cells[last].X-cells[i].X)/d,(cells[last].Y-cells[i].Y)/d,Margin(spacing,false));
                if(!q.Clear||buffered&&!q.Buffer)continue;
                if(q.Buffer&&!buffered){entries.Clear();buffered=true;}
                entries.Add(i);
            }
            if(entries.Count>0)tail=entries[entries.Count/2];
        }
        // 窄口处的锯齿会让车角贴墙。取最窄处半格内的均值，沿通行方向预留前后直段。
        var line=new List<PointF>();
        int first=0;
        for(int i=0;i<tail;){
            if(Gap(i)>=narrow){i++;continue;}
            int left=i;
            double min=Gap(i);
            while(i<tail&&Gap(i)<narrow){min=Math.Min(min,Gap(i));i++;}
            if(left==0||i==tail)continue;
            double x=0,y=0;
            int n=0;
            for(int j=left;j<i;j++)if(Gap(j)<=min+.5*r){x+=cells[j].X;y+=cells[j].Y;n++;}
            var mid=new PointF((float)(x/n),(float)(y/n));
            // 连续窄口的引导段可能重叠。重试时只对准最紧处，将两侧过渡距离加倍。
            if(focus.HasValue&&Length(mid,focus.Value)>diameter)continue;
            double reach=(focus.HasValue?3:1.5)*diameter;
            if(Length(mid,cells[first])<=reach||Length(mid,cells[tail])<=reach)continue;
            while(left>first&&Length(cells[left-1],mid)<reach)left--;
            while(i<tail&&Length(cells[i],mid)<reach)i++;
            for(int j=first;j<left;j++)line.Add(cells[j]);
            line.Add(axis.Shift(mid,-diameter));
            line.Add(axis.Shift(mid,diameter));
            first=i;
            if(focus.HasValue)break;
        }
        if(first==0&&tail==last)return null;
        for(int j=first;j<=tail;j++)line.Add(cells[j]);
        if(tail<last)line.Add(cells[last]);
        return line;
    }
    internal Trip Check(int start,int end,bool explainRange=false) {
        var trip=Plan(start,end,false);
        if(!explainRange||Range==null||trip.Route!=null||Field.Label[start]<=0||Field.Label[end]<=0)return trip;
        // 只对照相同端点、相同侧移带内的车心采样。对照线不参与正式通路判定。
        var other=new Passage(Map,Pixels,null,Car).Plan(start,end,true);
        if(!other.InBand)return trip;
        var gaps=other.Route.Line.Select(Cell).Where(k=>Range[k]==0).Distinct().ToArray();
        if(gaps.Length>0){
            trip.Comparison=other.Route;
            trip.RangeGaps=gaps;
        }
        return trip;
    }
    Trip Plan(int start,int end,bool bandOnly) {
        if(start<0||end<0||start>=Pixels.Length||end>=Pixels.Length||start==end)
            throw new ArgumentException("请在图内选择不同的起点和终点。");
        double spacing=Math.Min(.012,r*.30);
        var points=new[]{XY(start),XY(end)};
        var axis=new Segment(points[0],points[1]);
        var result=new Trip(Inspect(Resample(points,spacing),axis,true),Car.Offset);
        if(result.Direct.Clear){
            result.Route=result.Direct;
            if(result.Direct.Buffer)return result;
        }
        if(Field.Label[start]<=0||Field.Label[start]!=Field.Label[end])return result;
        // 直线可走但较近时只在限宽内寻找更宽松的替代线。
        if(Car.Offset>0)TryRoute(true);
        if(!bandOnly&&result.Route==null)TryRoute(false);
        return result;

        void TryRoute(bool limited){
            var cells=Search(start,end,axis,limited);
            if(cells==null)return;
            if(Fit(cells,limited))return;
            var aligned=AlignPassage(cells,axis,spacing);
            if(aligned!=null&&Fit(aligned,limited))return;
            if(!result.InBand||result.Route.Tight<0)return;
            result.Route=ImproveClearance(result.Route,axis,result.Limit,spacing);
            if(!limited||result.Route.Buffer)return;
            var approach=AlignPassage(cells,axis,spacing,result.Route.Line[result.Route.Tight]);
            if(approach!=null)Fit(approach,limited,refine:true);
        }
        bool Fit(List<PointF> cells,bool limited,bool refine=false){
            var samples=Resample(cells,spacing);
            foreach(double sigma in new[]{.47,.34,.26,.20,.56}) {
                var trial=Inspect(Smooth(samples,sigma,spacing),axis,false);
                if(!trial.Clear||trial.Curvature>1/Car.Turn||limited&&!result.Within(trial.Deviation))continue;
                // 新的接入线只微调第一条能避碰的曲线，失败时保留原结果。
                if(refine&&!trial.Buffer){
                    trial=ImproveClearance(trial,axis,result.Limit,spacing);
                    refine=false;
                }
                if(result.Route!=null&&!trial.Buffer)continue;
                result.Route=trial;
                if(!trial.Buffer)continue;
                // 全图绕行时只收拢最外侧一段，最多移动半个车宽。沿用同一次搜索与扫掠。
                if(!result.InBand){
                    double bound=Math.Max(Car.Offset,trial.Deviation-Car.Half)/r;
                    for(int j=0;j<samples.Length;j++)samples[j]=axis.Project(samples[j],bound);
                    var adjusted=Inspect(Smooth(samples,sigma,spacing),axis,false);
                    if(adjusted.Clear&&adjusted.Buffer&&adjusted.Curvature<=1/Car.Turn&&
                        adjusted.Deviation<trial.Deviation&&adjusted.Length<=trial.Length)
                        result.Route=adjusted;
                }
                return true;
            }
            return false;
        }
    }
    // A* 在限宽带的外接矩形内分配工作区。欧氏距离是路径开销的下界。
    List<PointF> Search(int start,int end,Segment axis,bool limited) {
        int sx=start%w,sy=start/w,ex=end%w,ey=end/w;
        int pad=limited?(int)Math.Ceiling(Math.Min(Math.Max(w,h),Car.Offset/r)):Math.Max(w,h);
        int x0=Math.Max(0,Math.Min(sx,ex)-pad),x1=Math.Min(w-1,Math.Max(sx,ex)+pad);
        int y0=Math.Max(0,Math.Min(sy,ey)-pad),y1=Math.Min(h-1,Math.Max(sy,ey)+pad);
        int width=x1-x0+1;
        int Index(int x,int y)=>(y-y0)*width+x-x0;
        int Local(int k)=>Index(k%w,k/w);
        var dist=new double[width*(y1-y0+1)];var parent=new int[dist.Length];
        var queue=new MinHeap();queue.Push(start,0);parent[Local(start)]=-1;
        double costRadius=Math.Max(Car.Round*1.85,Car.Inflation);
        double Cost(int k){
            double t=costRadius/Math.Max(.01,Field.Dist[k]-r*.5);
            return (1+t*t*t*t)*(1+Field.Cost(k)/252.0);
        }
        while(queue.Count>0){
            int k=queue.Pop();int u=Local(k);
            double current=dist[u];
            if(current<0)continue;
            if(k==end){
                var p=new List<PointF>();
                for(int j=k;j!=-1;j=parent[Local(j)])p.Add(XY(j));
                p.Reverse();return p;
            }
            dist[u]=-1;
            int x=k%w,y=k/w;
            double here=Cost(k);
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++){
                int bx=x+i,by=y+j;
                if(bx<x0||bx>x1||by<y0||by>y1)continue;
                int b=k+j*w+i,v=Index(bx,by);
                if(dist[v]<0||Field.Label[b]<=0)continue;
                bool diagonal=i*j!=0;
                if(diagonal&&Field.Label[k+i]<=0&&Field.Label[k+j*w]<=0)continue;
                if(limited&&r*axis.Distance(bx+.5,by+.5)>Car.Offset)continue;
                double cost=current+(diagonal?Math.Sqrt(2):1)*(here+Cost(b));
                if(dist[v]>0&&cost>=dist[v])continue;
                dist[v]=cost;parent[v]=k;queue.Push(b,cost+2*Norm(bx-ex,by-ey));
            }
        }
        return null;
    }
    // .NET Framework 4.8 无 PriorityQueue。
    sealed class MinHeap {
        readonly List<(int index,double cost)> heap=new List<(int,double)>();
        public int Count=>heap.Count;
        public void Push(int index,double cost) {
            int i=heap.Count;heap.Add((index,cost));
            while(i>0&&heap[(i-1)/2].cost>cost){heap[i]=heap[(i-1)/2];i=(i-1)/2;}
            heap[i]=(index,cost);
        }
        public int Pop(){
            var root=heap[0];var tail=heap[heap.Count-1];heap.RemoveAt(heap.Count-1);
            if(heap.Count>0){
                int i=0;
                while(2*i+1<heap.Count){
                    int c=2*i+1;
                    if(c+1<heap.Count&&heap[c+1].cost<heap[c].cost)c++;
                    if(heap[c].cost>=tail.cost)break;
                    heap[i]=heap[c];i=c;
                }
                heap[i]=tail;
            }
            return root.index;
        }
    }
}
}
