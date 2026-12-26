using System;

namespace GroundBrush {
public sealed partial class Analysis {
    // 室内沿实测地板找走廊和房间。上方吊顶不切断地板，悬空回波仍需单独核实。
    byte[] IndoorSurface(Cloud source,double level) {
        int n=Class.Length;
        var floorHits=new byte[n];
        var hits=new byte[n];
        var overhead=new bool[n];
        var low=new float[n];
        var high=new float[n];
        void Collect(Cloud cloud,bool primary){
            for(int i=0;i<cloud.Count;i++){
                int k=primary?Cell[i]:Index(cloud.X[i],cloud.Y[i]);
                if(k<0||Region[k]==0||!Finite(cloud.Z[i]))continue;
                float dz=cloud.Z[i]-Floor[k];
                if(Math.Abs(dz)<=.025){
                    if(primary&&floorHits[k]<255)floorHits[k]++;
                }else if(dz>2.40 && dz<=3){
                    overhead[k]=true;
                }else if(dz<-.050||dz>.040&&dz<=2.40){
                    if(hits[k]==0){low[k]=high[k]=dz;}
                    else{low[k]=Math.Min(low[k],dz);high[k]=Math.Max(high[k],dz);}
                    // 定位云只补充障碍证据，不能和同源原云重复计票。
                    if(primary){if(hits[k]<255)hits[k]++;}
                    else if(hits[k]==0)hits[k]=255;
                }
            }
        }
        Collect(Points,true);
        if(Points!=source)Collect(source,false);
        var support=new int[n];
        for(int y=0;y<H;y++){
            int row=0;
            for(int x=0;x<W;x++){
                int k=y*W+x;
                if(floorHits[k]>0 && Math.Abs(Floor[k]-level)<=.30)row++;
                support[k]=row+(y==0?0:support[k-W]);
            }
        }
        int count(int left,int top,int right,int bottom){
            return support[bottom*W+right]-(left==0?0:support[bottom*W+left-1])
                -(top==0?0:support[(top-1)*W+right])+(top==0||left==0?0:support[(top-1)*W+left-1]);
        }
        var road=new byte[n];
        InteriorMask=new bool[n];
        int rad=Math.Max(1,(int)Math.Ceiling(.12/R)),span=rad*2+1;
        int guard=Math.Max(1,(int)Math.Ceiling(.16/R));
        for(int y=0;y<H;y++)for(int x=0;x<W;x++){
            int k=y*W+x;
            bool occupied=Map.IsOccupied(Map.Pixels[k]);
            if(occupied)Class[k]=Kind.Solid;
            else if(!Map.IsFree(Map.Pixels[k]))continue;
            if(Region[k]==0||Math.Abs(Floor[k]-level)>.30||x<rad||x>=W-rad||y<rad||y>=H-rad)continue;
            int measured=count(x-rad,y-rad,x+rad,y+rad);
            if(measured<span*span*.30)continue;
            if(hits[k]>0){
                if(!occupied||low[k]<.45||high[k]>2.15||hits[k]>8)continue;
                var kind=Floating(x,y,k,measured);
                if(kind==Kind.Solid)continue;
                Class[k]=kind;
            }else if(occupied){
                if(floorHits[k]==0||measured<span*span*.55||Bottom[k]-Floor[k]<-.04||Uneven(x,y,k))continue;
                // 保留净空不明的上方结构。只有地板和足够高的投影才允许整格变白。
                if(Top[k]-Floor[k]<=.04)Class[k]=Kind.Ground;
                else if(!overhead[k] && Top[k]-Floor[k]>3 && Top[k]-Bottom[k]>3)Class[k]=Kind.High;
                else continue;
            }
            InteriorMask[k]=true;
            road[k]=255;
        }
        return road;

        // 附近一片实测地板低于拟合面，可能正跨过台阶边缘。不能把台阶上沿当作平地。
        bool Uneven(int x,int y,int k){
            int step=Math.Max(1,(int)Math.Round(.04/R)),seen=0,lower=0;
            for(int v=y-3*step;v<=y+3*step;v+=step)for(int u=x-3*step;u<=x+3*step;u+=step){
                if(u<0||v<0||u>=W||v>=H)continue;
                float z=Bottom[v*W+u]-Floor[k];
                if(!Finite(z)||z>.30)continue;
                seen++;
                if(z<-.025)lower++;
            }
            return seen<6||lower*5>=seen;
        }

        Kind Floating(int x,int y,int k,int measured){
            if(x<guard||x>=W-guard||y<guard||y>=H-guard)return Kind.Solid;
            int samples=0;
            float lower=low[k],upper=high[k];
            bool clear=R<=.04 && floorHits[k]>=2 && measured>=span*span*.65;
            for(int v=y-guard;v<=y+guard;v++)for(int u=x-guard;u<=x+guard;u++){
                int b=v*W+u;
                if(Region[b]!=Region[k]||Math.Abs(Floor[b]-Floor[k])>.035||
                   (!Map.IsFree(Map.Pixels[b])&&!Map.IsOccupied(Map.Pixels[b])))clear=false;
                if(hits[b]==0)continue;
                samples+=hits[b];
                if(samples>20||low[b]<.45||high[b]>2.15)return Kind.Solid;
                if(b!=k)clear=false;
                lower=Math.Min(lower,low[b]);upper=Math.Max(upper,high[b]);
            }
            if(upper-lower>.20)return Kind.Solid;
            return clear&&samples<=3&&upper-lower<=.045&&!Uneven(x,y,k) ? Kind.Isolated : Kind.Check;
        }
    }
}
}
