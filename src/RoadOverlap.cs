using System;

namespace GroundBrush {
public sealed partial class Analysis {
    struct LayerSample {
        public int Count,Gray,Low,Base,Upper,Raised,Tinted;
        public int Levels,Joined,FirstUpper;
        public float Peak;
        public bool Visited,Linked,Queued;
    }
    static bool NeutralPaving(int c) {
        int r=(c>>16)&255,g=(c>>8)&255,b=c&255;
        int min=Math.Min(r,Math.Min(g,b));
        return min>=80 && Math.Max(r,Math.Max(g,b))-min<=25;
    }

    // 沿低边查同一深度的连续实测，不能把一条排水沟当作离散的下层尾点。
    bool LowEdge(int k){
        int x=k%W,y=k/W;
        for(int axis=0;axis<4;axis++){
            int dx=axis==0?0:1,dy=axis==1?0:axis==3?-1:1;
            int length=1;
            for(int sign=-1;sign<=1;sign+=2){
                int i=x,j=y;
                while(true){
                    i+=sign*dx;j+=sign*dy;
                    if(i<0||i>=W||j<0||j>=H)break;
                    int b=j*W+i;
                    if(Region[k]!=Region[b]||Bottom[b]>=Floor[b]-.060||
                       Math.Abs((Bottom[b]-Floor[b])-(Bottom[k]-Floor[k]))>.015)break;
                    if(++length*R>=.40)return true;
                }
            }
        }
        return false;
    }

    // 先从原分类中找成片的重叠，局部散点和孤立低台不启动复核。
    int OverlapCells(byte[] road,int[] index,int[] cells,int radius) {
        int side=2*radius+1;
        bool Pair(int k)=>road[k]==0&&Class[k]==Kind.Check && Bottom[k]-Floor[k]>=-.060 &&
            Bottom[k]-Floor[k]<=.040 && Top[k]-Floor[k]>=.080 && Top[k]-Floor[k]<=.160 && NeutralPaving(Colors[k]);
        int seeds=0;
        for(int k=0;k<road.Length;k++) {
            index[k]=1000000;
            if(!Pair(k))continue;
            int x=k%W,y=k/W,paired=0;
            if(x<radius||y<radius||x+radius>=W||y+radius>=H)continue;
            for(int j=y-radius;j<=y+radius;j++)
                for(int i=x-radius;i<=x+radius;i++)
                    if(Region[j*W+i]==Region[k]&&Pair(j*W+i))paired++;
            if(paired>=.65*side*side){index[k]=0;seeds++;}
        }
        if(seeds==0)return 0;
        Distance(index);
        int count=0;
        for(int k=0;k<index.Length;k++) {
            int distance=index[k];
            index[k]=0;
            // 距离变换每格计 10，只复核重叠区向邻近路面过渡的 8 米。
            if(distance*R/10>8 || Region[k]==0 || !Map.IsOccupied(Map.Pixels[k]) ||
               Bottom[k]<Floor[k]-.16 || Bottom[k]>Floor[k]+.10)continue;
            cells[count]=k;
            index[k]=++count;
        }
        return count;
    }

    LayerSample[] MeasureLayers(int[] index,int[] cells,int count) {
        var samples=new LayerSample[count+1];
        for(int i=0;i<Cell.Length;i++) {
            int k=Cell[i];
            if(k<0||index[k]==0)continue;
            float z=Points.Z[i],dz=z-Floor[k];
            // 最高候选路面比局部基准高至多 20 cm，仍要留足 3 m 高处投影间隔。
            if(dz>3.24)continue;
            ref var p=ref samples[index[k]];
            if(p.Count==0||z>p.Peak)p.Peak=z;
            p.Count++;
            bool paved=NeutralPaving(Points.Color[i]);
            if(paved)p.Gray++;
            if(dz<-.060)p.Low++;
            if(Math.Abs(dz)<=.040)p.Base++;
            if(dz>.040&&dz<=.20) {
                p.Raised++;
                if(!paved)p.Tinted++;
                if(paved&&dz>=.075&&dz<=.160) {
                    // 相同 XYZ 被多次写入不能证明上层有多个采样位置。
                    if(p.Upper++==0)p.FirstUpper=i;
                    else if(p.FirstUpper>=0 && (Points.X[i]!=Points.X[p.FirstUpper]||Points.Y[i]!=Points.Y[p.FirstUpper]))
                        p.FirstUpper=-1;
                }
                p.Levels|=1<<(int)Math.Round(dz*100);
            }
        }
        for(int i=0;i<count;i++) {
            int k=cells[i];
            var p=samples[index[k]];
            if(p.Count<6||p.Gray<.75*p.Count||p.Tinted*4>p.Raised||p.Low*5>=p.Count||(p.Low>0&&LowEdge(k))||
               p.Peak-Floor[k]>.20||p.Peak-Floor[k]<-.025)index[k]=0;
        }
        return samples;
    }

    // 连通必须沿实测峰值缓变，平台边缘的突跳不能通过底层回波跨过去。
    void LinkLayers(byte[] road,int[] index,int[] queue,int[] cells,int count,LayerSample[] samples) {
        double rise=Math.Min(.040,.22*R+.022);
        for(int n=0;n<count;n++) {
            int start=cells[n];
            if(index[start]==0||samples[index[start]].Visited)continue;
            int end=1,dual=0,seam=0,x0=W,x1=0,y0=H,y1=0;
            long sx=0,sy=0;
            queue[0]=start;samples[index[start]].Visited=true;
            for(int head=0;head<end;head++){
                int k=queue[head],x=k%W,y=k/W;
                var p=samples[index[k]];
                double h=p.Peak-Floor[k];
                if(p.Base>=3 && p.Upper>=3 && p.FirstUpper<0 && h<=.16){dual++;sx+=x;sy+=y;}
                if(h>.040&&h<.075)seam++;
                if(road[k]!=0&&Candidate(k)&&h<=.040){
                    x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
                }
                for(int j=Math.Max(y-1,0);j<=Math.Min(H-1,y+1);j++)
                for(int i=Math.Max(x-1,0);i<=Math.Min(W-1,x+1);i++){
                    int b=j*W+i;
                    ref var next=ref samples[index[b]];
                    if(index[b]==0||next.Visited||Region[b]!=Region[k]||Math.Abs(next.Peak-p.Peak)>rise)continue;
                    queue[end++]=b;next.Visited=true;
                }
            }
            // 要有双层区、缓变接缝，且重叠区两侧都连回原有道路。
            if(dual*R*R<1 || seam*R*R<.5)continue;
            double cx=(double)sx/dual,cy=(double)sy/dual;
            if(Math.Max(Math.Min(cx-x0,x1-cx),Math.Min(cy-y0,y1-cy))*R<1)continue;
            for(int j=0;j<end;j++)samples[index[queue[j]]].Linked=true;
        }

        // 多次往返可能形成中间层。位号是相对高度（cm），从峰值和 4、5 cm 贴地带
        // 只沿实测且相差至多一档的高度传播。复用队列，每格同时最多入队一次。
        int pending=0;
        for(int i=0;i<count;i++){
            int k=cells[i];
            ref var p=ref samples[index[k]];
            if(!p.Linked||p.Levels==0)continue;
            int peak=(int)Math.Round((p.Peak-Floor[k])*100);
            p.Joined=p.Levels&((1<<peak)|(1<<4)|(1<<5));
            queue[pending++]=k;p.Queued=true;
        }
        while(pending>0){
            int k=queue[--pending],x=k%W,y=k/W;
            ref var p=ref samples[index[k]];
            p.Queued=false;
            int adjacent=p.Joined|(p.Joined<<1)|(p.Joined>>1);
            for(int j=Math.Max(0,y-1);j<=Math.Min(H-1,y+1);j++)
            for(int u=Math.Max(0,x-1);u<=Math.Min(W-1,x+1);u++){
                int b=j*W+u;
                ref var q=ref samples[index[b]];
                if(!q.Linked||q.Joined==q.Levels||Region[k]!=Region[b])continue;
                int add=q.Levels&adjacent&~q.Joined;
                if(add==0)continue;
                q.Joined|=add;
                if(!q.Queued){queue[pending++]=b;q.Queued=true;}
            }
        }
    }

    // 单份密集真彩原云。复用道路提取的缓冲区，只给候选区分配高度统计。
    void RecoverOverlap(byte[] road,int[] index,int[] queue,int[] cells) {
        if(Points.Color==null||R<.015||R>.12)return;
        int radius=(int)Math.Round(.48/R),side=2*radius+1;
        int count=OverlapCells(road,index,cells,radius);
        if(count==0)return;
        var samples=MeasureLayers(index,cells,count);
        LinkLayers(road,index,queue,cells,count,samples);

        // 一遍扫描在接缝处逐渐稀疏。仅用已连通的观测作证，补选格不能继续扩张。
        var votes=new int[21];
        for(int i=0;i<count;i++) {
            int k=cells[i];
            if(index[k]==0 || (road[k]!=0 && Candidate(k)))continue;
            var p=samples[index[k]];
            if(p.Linked ? p.Levels!=p.Joined : p.Base<3)continue;
            int x=k%W,y=k/W,seen=0,high=0,low=0;
            Array.Clear(votes,0,votes.Length);
            for(int j=Math.Max(y-radius,0);j<=Math.Min(H-1,y+radius);j++)
                for(int u=Math.Max(x-radius,0);u<=Math.Min(W-1,x+radius);u++){
                    int b=j*W+u;
                    if(k==b||Region[k]!=Region[b])continue;
                    var q=samples[index[b]];
                    if(!q.Linked)continue;
                    seen++;
                    // 同一格不论扫过几遍，每个高度带（±3 cm）最多投一票。
                    for(int z=4;z<votes.Length;z++)
                        if((p.Levels&(1<<z))!=0&&(q.Joined&(0x7f<<(z-3)))!=0)votes[z]++;
                    if(q.Peak>Floor[b]+.04&&Math.Abs(q.Peak-p.Peak)<=.04)high++;
                    if(Bottom[b]<Floor[b]-.04&&Math.Abs(Bottom[b]-Bottom[k])<=.04)low++;
                }
            if(seen<(p.Linked?.50:.75)*side*side||p.Levels!=0&&high<6||p.Low>0&&low<2)continue;
            bool strong=true;
            for(int z=4;z<votes.Length;z++)
                if((p.Levels&(1<<z))!=0&&votes[z]<6)strong=false;
            if(!strong)continue;
            Class[k]=Top[k]>p.Peak?Kind.High:Kind.Ground;
            road[k]=255;
        }
    }
}
}
