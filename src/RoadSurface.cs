using System;
namespace GroundBrush {
public sealed partial class Analysis {
    // 先判断成片的道路范围，是否可以把具体占用格擦成空闲仍由同格高度证据决定。
    byte[] RoadSurface(byte[] near,bool[] envelope) {
        int n=W*H;
        var road=new byte[n];
        var support=new int[n];
        var vegetation=new int[n];
        int visible=0,colored=0;
        for(int y=0;y<H;y++){
            int count=0,green=0;
            for(int x=0;x<W;x++) {
                int k=y*W+x;
                if(envelope[k]&&(near[k]&2)!=0) {
                    count++;visible++;
                    int c=Colors[k];
                    if(VegetationTone(c)){green++;colored++;}
                }
                support[k]=count+(y==0?0:support[k-W]);
                vegetation[k]=green+(y==0?0:vegetation[k-W]);
            }
        }
        if(visible==0)return road;
        int r0=Math.Max(1,Math.Min(45,(int)Math.Round(.34/R)));
        var gap=new int[n];
        for(int y=0;y<H;y++)for(int x=0;x<W;x++){
            int k=y*W+x;if(!envelope[k])continue;
            int l=Math.Max(0,x-r0),r=Math.Min(W-1,x+r0),t=Math.Max(0,y-r0),b=Math.Min(H-1,y+r0);
            int Sum(int[] a)=>a[b*W+r]-(t>0?a[(t-1)*W+r]:0)-(l>0?a[b*W+l-1]:0)+(t>0&&l>0?a[(t-1)*W+l-1]:0);
            int measured=Sum(support);
            if(measured<Math.Max(2,(r-l+1)*(b-t+1)*(Sparse?.032:.16)))continue;
            if(colored<visible*.28 && measured>=5 && Sum(vegetation)>=measured*.48)continue;
            gap[k]=1000000;
        }
        // 从能容纳连续路面的内区向外扩张，裁掉车辆之间和墙边的细缝。
        Distance(gap);
        int width=(int)Math.Ceiling(9.0/R);
        bool hasCore=false;
        for(int k=0;k<n;k++)if(gap[k]>=width){hasCore=true;break;}
        if(!hasCore)width=Math.Max(1,(int)Math.Round(4.5/R));
        for(int k=0;k<n;k++)support[k]=gap[k]>=width?0:1000000;
        Distance(support);
        int reach=Math.Max(0,width-(int)Math.Round(1.45/R));
        for(int k=0;k<n;k++){
            if(gap[k]>0&&support[k]<=reach)road[k]=255;
        }
        // 步数沿用上方计算出的道路内区半径，距离变换每个直格计 10。
        if(!Sparse && string.IsNullOrEmpty(Detail))
            ExtendMeasuredEdges(road,gap,vegetation,support,width/10);
        return road;
    }
    static bool VegetationTone(int c) {
        if(c<0)return false;
        int r=(c>>16)&255,g=(c>>8)&255,b=c&255;
        return g*2-r-b>11 || (Math.Min(r,g)-b>=16&&r-b>=24);
    }
    // 用当前路面的坡度向外推算，台阶下一层即使另有平面拟合也不当作同一路面。
    bool NearDrop(int k) {
        int x=k%W,y=k/W;
        var p=patches[y/tile*nx+x/tile];
        for(int j=Math.Max(y-tile,0);j<=Math.Min(y+tile,H-1);j++)
            for(int i=Math.Max(x-tile,0);i<=Math.Min(x+tile,W-1);i++){
                double expected=Floor[k]+(p.Dx*(i-x)+p.Dy*(j-y))/tile;
                if(Bottom[j*W+i]<expected-.065)return true;
            }
        return false;
    }
    bool UnmappedReturn(int k) {
        int x=k%W,y=k/W;
        for(int j=Math.Max(y-1,0);j<=Math.Min(y+1,H-1);j++)
            for(int i=Math.Max(x-1,0);i<=Math.Min(x+1,W-1);i++){
                int b=j*W+i;
                if(!Finite(Bottom[b])||Map.IsOccupied(Map.Pixels[b]))continue;
                double floor=Finite(Floor[b])?Floor[b]:Floor[k];
                if(Bottom[b]<floor-.072 || (Top[b]>floor+.046&&Bottom[b]<=floor+3.04))return true;
            }
        return false;
    }
    // 原云切图会把整片路面投成占用。只在生成自动范围时沿连续实测地面收回边缘，
    // 不改高度分类，不越过空白、障碍或未确认地面。复用已完成求和和距离计算的缓冲区。
    void ExtendMeasuredEdges(byte[] road,int[] gap,int[] samples,int[] queue,int steps) {
        if(steps<1)return;
        int floorCells=0,roadCells=0;
        for(int k=0;k<road.Length;k++){
            bool candidate=Class[k]==Kind.Ground||Class[k]==Kind.High;
            if(road[k]!=0){roadCells++;if(candidate)floorCells++;}
            samples[k]=candidate&&gap[k]>0?0:-1;
        }
        // 不扩展仅切到墙线或以稀疏采样为主的地图。
        if(floorCells*2<=roadCells)return;
        for(int i=0;i<Cell.Length;i++){
            int k=Cell[i];
            if(k<0||samples[k]<0)continue;
            double dz=Points.Z[i]-Floor[k];
            // 高处回波须再留出坡面拟合误差。
            if(dz<-.040 || (dz>.035&&dz<=3.04))samples[k]=-1;
            else if(Math.Abs(dz)<=.025)samples[k]++;
        }
        // 距离场已用完，保留一份经过落差与邻格反证筛查的同格实测次数。
        int[] repeats=gap;
        for(int k=0;k<road.Length;k++){
            if(samples[k]>=1&&road[k]==0&&(NearDrop(k)||UnmappedReturn(k)))samples[k]=-1;
            repeats[k]=samples[k];
            if(VegetationTone(Colors[k]))samples[k]=-1;
        }
        // 单个贴地点只在周围大多数格都有复测时参与，不能相互递推作证。
        for(int k=0;k<road.Length;k++){
            if(road[k]!=0||samples[k]!=1)continue;
            int x=k%W,y=k/W,count=0;
            if(Class[k]==Kind.Ground&&Top[k]-Bottom[k]<=.035){
                for(int j=Math.Max(y-1,0);j<=Math.Min(y+1,H-1);j++)
                    for(int i=Math.Max(x-1,0);i<=Math.Min(x+1,W-1);i++){
                        int b=j*W+i;
                        if(samples[b]>=2&&Region[b]==Region[k])count++;
                    }
            }
            if(count<5)samples[k]=-1;
        }
        GrowMeasured(road,samples,queue,steps);

        // 旧范围外可能仍有一窄条实测地面，特别是被颜色判成裸土的黄色标线。
        // 只复核纯地面，坡面偏差和格内高差都要较小。高处只可用作已有路面的贴地证据。
        for(int k=0;k<road.Length;k++){
            if(repeats[k]<1)continue;
            if(Bottom[k]<Floor[k]-.025 ||
               (Class[k]==Kind.Ground && Top[k]>Floor[k]+.025) ||
               (road[k]==0 && (Class[k]!=Kind.Ground || Top[k]-Bottom[k]>.030 || !PavementColor(Colors[k]))))
                repeats[k]=-1;
        }
        for(int k=0;k<road.Length;k++){
            samples[k]=repeats[k];
            if(road[k]!=0||repeats[k]<1)continue;
            // 3×3 内至少三格有多次贴地观测。计数只读原始证据，不能用本次新扩的格子互相作证。
            int x=k%W,y=k/W,count=0;
            bool missing=x==0||x==W-1||y==0||y==H-1;
            for(int j=Math.Max(y-1,0);j<=Math.Min(y+1,H-1);j++)
                for(int i=Math.Max(x-1,0);i<=Math.Min(x+1,W-1);i++){
                    int b=j*W+i;
                    if(!Finite(Bottom[b]))missing=true;
                    if(repeats[b]>=2&&Region[b]==Region[k])count++;
                }
            if(count<3 || (repeats[k]==1&&missing))samples[k]=-1;
        }
        // 第二次沿实测路面最多检查两个地面拟合块。断点两侧的样本不能直接跨越空格。
        GrowMeasured(road,samples,queue,2*tile);
        RefineRoad(road,samples,queue);
    }
    static bool PavementColor(int c){
        if(!VegetationTone(c))return true;
        int r=(c>>16)&255,g=(c>>8)&255,b=c&255;
        // 保留明显偏绿或暗色的区域。成片植被已由道路支撑窗口排除。
        return r>=96 && r-g>=5 && g-b>=16 && r-b>=24;
    }
    void GrowMeasured(byte[] road,int[] samples,int[] queue,int steps){
        int start=0,end=0;
        for(int k=0;k<road.Length;k++)
            if(road[k]!=0&&samples[k]>=2)queue[end++]=k;
        // 每轮只走一格四邻域，转角不能斜穿。接缝按实测最低点核对坡度和台阶。
        double rise=.22*R+.022;
        for(int depth=0;depth<steps&&start<end;depth++){
            int stop=end;
            while(start<stop){
                int k=queue[start++],x=k%W;
                for(int j=0;j<4;j++){
                    int b=j==0?k-1:j==1?k+1:j==2?k-W:k+W;
                    if((j==0&&x==0)||(j==1&&x==W-1)||b<0||b>=road.Length)continue;
                    if(road[b]!=0||samples[b]<1||Region[b]!=Region[k]||Math.Abs(Bottom[k]-Bottom[b])>rise)continue;
                    road[b]=255;queue[end++]=b;
                }
            }
        }
    }
}
}
