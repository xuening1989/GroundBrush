using System;
using System.Collections.Generic;

namespace GroundBrush {
public sealed partial class Analysis {
    // 仅记录本轮算法新增候选，范围门禁、撤销、保存仍走原编辑器。
    internal readonly List<int> Refined=new List<int>();
    internal readonly List<int> Bridges=new List<int>();

    // 在两个物理半径下用中心对称的实测点独立估计坡面，拒绝缺测、台阶和单侧支撑。
    bool SupportedPlane(int k,double inner,double outer,double upper,out double center) {
        center=0;
        int rad=(int)Math.Floor(outer/R),x=k%W,y=k/W;
        if(x<rad||y<rad||x+rad>=W||y+rad>=H)return false;
        var means=new List<double>();int total=0;
        for(int dy=0;dy<=rad;dy++)for(int dx=dy==0?1:-rad;dx<=rad;dx++) {
            double d=R*Math.Sqrt(dx*dx+dy*dy);
            if(d<inner||d>outer)continue;
            int i=dy*W+dx;total++;
            double a=Bottom[k-i],b=Bottom[k+i],m=(a+b)*.5;
            if(Math.Abs(m-Floor[k])<=.038 && Math.Abs(a-b)<=.44*d+.05)means.Add(m);
        }
        int n=means.Count;
        if(n<10||n<total*.85)return false;
        means.Sort();center=(means[n/2]+means[(n-1)/2])*.5;
        return Top[k]-center<=upper+1e-6 && center-Bottom[k]<=.064;
    }

    void RefineRoad(byte[] road,int[] repeats,int[] raised) {
        // 两个同中心点云投影不得合并计票。这里仅处理单份密集原云且已找到主路的地图。
        if(R<.015||R>.12)return;
        Array.Clear(repeats,0,repeats.Length);Array.Clear(raised,0,raised.Length);
        for(int i=0;i<Cell.Length;i++){
            int k=Cell[i];
            if(k<0||!InteriorMask[k])continue;
            double dz=Points.Z[i]-Floor[k];
            if(Math.Abs(dz)<=.025)repeats[k]++;
            // 同一格内反复出现略高的回波也可能是细边或路沿。
            if(dz>(road[k]==0?.030:.020))raised[k]++;
        }
        var edges=new List<int>();
        for(int k=W+1;k<road.Length-W-1;k++){
            bool edge=road[k]==0;
            if(!InteriorMask[k]||Class[k]!=(edge?Kind.Ground:Kind.Check)||repeats[k]<(edge?3:2))continue;
            double lo=Bottom[k]-Floor[k],hi=Top[k]-Floor[k];
            // 离散低尾回波只能向下偏，不能用较多贴地点投票淹没凸起。
            if(edge ? lo<-.025||hi>.050||hi-lo>.045||raised[k]>1 :
                lo<-.060||hi>.031||hi-lo>.081||raised[k]>1)continue;
            if(VegetationTone(Colors[k])||k%W==0||k%W==W-1||NearDrop(k)||UnmappedReturn(k))continue;
            int clear=0,support=0,level=0;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++){
                if(i==0&&j==0)continue;
                int b=k+j*W+i;
                if(road[b]==0||Region[b]!=Region[k]||!Finite(Bottom[b])||
                   Bottom[b]-Floor[b]<-.065||Top[b]-Floor[b]>.060)continue;
                if(Class[b]!=Kind.Ground&&!Map.IsFree(Map.Pixels[b]))continue;
                clear++;
                if(repeats[b]>=1&&Math.Abs(Top[b]-Floor[b])<=.020)level++;
                if(repeats[b]>=2&&Math.Abs(Bottom[b]-Floor[b])<=.036&&Top[b]-Floor[b]<=.050)support++;
            }
            if(clear!=8||support<(edge?5:4)||level<4)continue;
            double limit=edge?.050:.035;
            if(!SupportedPlane(k,.15,.46,limit,out double near)||
               !SupportedPlane(k,.48,.85,limit,out double far)||Math.Abs(near-far)>.015)continue;
            if(edge)edges.Add(k);else Refined.Add(k);
        }
        foreach(int k in Refined)Class[k]=Kind.Ground;
        if(edges.Count==0)return;
        var pixels=(byte[])Map.Pixels.Clone();
        for(int k=0;k<road.Length;k++)
            if(road[k]!=0&&(Class[k]==Kind.Ground||Class[k]==Kind.High))pixels[k]=Map.Blank;
        var car=Vehicle.Default;
        var before=new NavField(Map,pixels,road,car);
        if(before.LargeAreas<2)return;
        // 只试验被八格实测道路围住的孤点。试验不修改已加载范围或像素。
        var trial=(byte[])road.Clone();
        foreach(int k in edges){pixels[k]=Map.Blank;trial[k]=255;}
        var after=new NavField(Map,pixels,trial,car);
        var joined=new HashSet<int>();
        double reach=car.Nose+car.Tail;
        foreach(int k in edges){
            int x=k%W,y=k/W,rad=(int)Math.Ceiling(reach/R);
            joined.Clear();
            bool unlock=false;
            for(int j=Math.Max(0,y-rad);j<=Math.Min(H-1,y+rad);j++)
                for(int i=Math.Max(0,x-rad);i<=Math.Min(W-1,x+rad);i++){
                    int b=j*W+i;
                    if(after.Label[b]!=after.Main)continue;
                    if(before.Usable(before.Label[b]))joined.Add(before.Label[b]);
                    else if(before.Label[b]<0&&R*Math.Sqrt((i-x)*(i-x)+(j-y)*(j-y))<=car.Inscribed+R*Math.Sqrt(.5))unlock=true;
                }
            if(unlock&&joined.Contains(before.Main)&&joined.Count>1){road[k]=255;Bridges.Add(k);}
        }
    }
}
}
