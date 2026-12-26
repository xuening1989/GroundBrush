using System;
using System.Collections.Generic;
using System.Linq;

namespace GroundBrush {
internal sealed class RoadSite {
    internal int Index,Count,Start=-1,End=-1,Group;
    internal string Title;
    public override string ToString()=>Title+"   ·   "+Count.ToString("N0")+" 格";
}

internal sealed partial class Passage {
    internal List<RoadSite> FindSites(Analysis a) {
        var found=new List<RoadSite>();
        var types=new byte[Pixels.Length];
        var rays=new Dictionary<int,(int start,int end)>();
        // 只标记两端都能见到宽阔车心区域的低点，不能用射线结果直接擦除。
        var offsets=new List<(int x,int y)[]>();
        for(int i=0;i<8;i++){
            double angle=i*Math.PI/8;
            var row=new List<(int,int)>();
            for(int j=1;j<=Math.Min(Math.Max(w,h),Math.Ceiling(2.8/r));j++)
                row.Add(((int)Math.Round(Math.Cos(angle)*j),(int)Math.Round(Math.Sin(angle)*j)));
            offsets.Add(row.Distinct().ToArray());
        }
        bool Low(int k)=>a.Region[k]>0&&(a.Class[k]==Kind.Check||a.Class[k]==Kind.Ground)&&
            a.Bottom[k]-a.Floor[k]>=-.042&&a.Top[k]-a.Floor[k]<.046;
        int Anchor(int x,int y,(int x,int y)[] ray,int dir) {
            foreach(var v in ray){
                int ix=x+dir*v.x,iy=y+dir*v.y;
                if(ix<0||ix>=w||iy<0||iy>=h)break;
                int k=iy*w+ix;
                if(Field.Dist[k]==0&&!Low(k))break;
                if(Field.Label[k]>0&&Field.Dist[k]>=Math.Max(Car.Nose,Car.Tail)&&a.Allowed[k]!=0)return k;
            }
            return -1;
        }
        var peak=new int[Field.Areas.Count];
        for(int k=0;k<types.Length;k++){
            int id=Field.Label[k];
            if(id>0&&id!=Field.Main&&(peak[id]==0||Field.Dist[k]>Field.Dist[peak[id]]))peak[id]=k;
            if(Field.Dist[k]>0)continue;
            if(a.Allowed[k]!=0){
                if(a.Class[k]==Kind.Check&&a.Bottom[k]-a.Floor[k]>=-.065&&a.Top[k]-a.Floor[k]<=.21)types[k]=2;
                continue;
            }
            if(!Low(k))continue;
            int x=k%w,y=k/w;
            foreach(var ray in offsets){
                int start=Anchor(x,y,ray,1);
                if(start<0)continue;
                int end=Anchor(x,y,ray,-1);
                if(end<0)continue;
                types[k]=3;rays[k]=(start,end);break;
            }
        }
        for(int i=1;i<peak.Length;i++)if(i!=Field.Main&&Field.Usable(i))
            found.Add(new RoadSite{Group=4,Index=peak[i],Count=Field.Areas[i],Title="分离的车心区"});
        foreach(int i in a.Bridges)if(Map.IsFree(Pixels[i]))types[i]=1;
        foreach(int i in a.Refined)if(Map.IsFree(Pixels[i]))types[i]=5;
        string[] names={"","窄口补清","道路内低回波","道路间低点","分离的车心区","孤点补清"};
        var members=new List<int>();
        for(int i=0;i<types.Length;i++){
            int type=types[i];if(type==0)continue;
            members.Clear();members.Add(i);types[i]=0;
            long sx=0,sy=0;
            // 补清点两两相隔可超过一格，按实际车长分组。仅影响复核列表。
            int radius=Math.Min(22,Math.Max(1,(int)Math.Ceiling((type==1?1.0:Car.Front+Car.Rear)/r)));
            for(int j=0;j<members.Count;j++){
                int u=members[j]%w,v=members[j]/w;sx+=u;sy+=v;
                for(int y=Math.Max(0,v-radius);y<=Math.Min(h-1,v+radius);y++)
                    for(int x=Math.Max(0,u-radius);x<=Math.Min(w-1,u+radius);x++){
                        int b=y*w+x;
                        if(types[b]!=type||(x-u)*(x-u)+(y-v)*(y-v)>radius*radius)continue;
                        members.Add(b);types[b]=0;
                    }
            }
            if((type==2||type==3)&&members.Count<3)continue;
            double mx=(double)sx/members.Count,my=(double)sy/members.Count;
            int k=members.OrderBy(b=>Norm(b%w-mx,b/w-my)).First();
            var item=new RoadSite{Group=type,Index=k,Count=members.Count,Title=names[type]};
            if(type==3){item.Start=rays[k].start;item.End=rays[k].end;}
            found.Add(item);
        }
        return found.OrderBy(z=>z.Group).ThenByDescending(z=>z.Count).ThenBy(z=>z.Index).ToList();
    }
}
}
