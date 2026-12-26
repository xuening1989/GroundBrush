using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GroundBrush {
// 默认车身来自嵌入的配置。窗口临时修改只用于本次通行检查。
internal sealed class Vehicle {
    internal const double Clearance=.10;
    internal static readonly Vehicle Default;
    internal static readonly string ProfileName;
    static Vehicle() {
        using(var reader=new StreamReader(typeof(Vehicle).Assembly.GetManifestResourceStream("Vehicle.yaml"),Encoding.UTF8)){
            var fields=SliceSettings.Fields(reader.ReadToEnd());
            string Get(string key){
                if(!fields.TryGetValue(key,out string value)||value.Length==0)
                    throw new InvalidDataException("vehicle.yaml 缺少 "+key);
                return value;
            }
            ProfileName=Get("name");
            double Read(string key,double min=0,double max=20){
                double value=Map.Number(Get(key));
                if(value<min||value>max)throw new InvalidDataException("vehicle.yaml 超出车身参数范围 "+key);
                return value;
            }
            Default=new Vehicle(Read("front",.01),Read("rear",.01),Read("width",.01),Read("padding"),
                Read("inflation_radius"),Read("cost_scaling_factor",0,100),Read("max_offset"),Read("min_turn_radius",.01));
        }
    }
    internal readonly double Front,Rear,Width,Padding,Inflation,Factor,Offset,Turn;
    internal Vehicle(double front,double rear,double width,double padding,double inflation,double factor,double offset,double turn) {
        Front=front;Rear=rear;Width=width;Padding=padding;Inflation=inflation;Factor=factor;Offset=offset;Turn=turn;
    }
    internal double Nose=>Front+Padding;
    internal double Tail=>Rear+Padding;
    internal double Half=>Width*.5+Padding;
    internal double Inscribed=>Math.Min(Half,Math.Min(Nose,Tail));
    internal double Round=>Math.Sqrt(Math.Pow(Math.Max(Nose,Tail),2)+Half*Half);
    internal byte Cost(double distance,double r) {
        if(distance<=0)return 254;
        if(distance>Math.Ceiling(Inflation/r)*r+1e-8||Inflation==0)return 0;
        if(distance<=Inscribed+1e-8)return 253;
        return (byte)(252*Math.Exp(-Factor*(distance-Inscribed)));
    }
}

// 障碍与未知都受保护。精确的欧氏格心距离用于膨胀；矩形碰撞另查整个方格。
internal sealed class NavField {
    readonly int w,h;
    readonly double r;
    internal readonly float[] Dist;
    internal readonly Vehicle Car;
    internal readonly int[] Label;
    internal readonly List<int> Areas=new List<int>{0};
    internal int Main;
    internal NavField(Map map,byte[] pixels,byte[] range,Vehicle car) {
        w=map.W;h=map.H;r=map.Resolution;Car=car;
        Dist=new float[pixels.Length];
        Label=new int[pixels.Length];
        // 每行取最近的阻挡格。列方向用抛物线下包络求平方距离。
        for(int y=0;y<h;y++){
            int row=y*w,last=-w-h;
            for(int x=0;x<w;x++){
                if(!map.IsFree(pixels[row+x]))last=x;
                Dist[row+x]=x-last;
            }
            last=2*w+h;
            for(int x=w-1;x>=0;x--){
                if(Dist[row+x]==0)last=x;
                float d=Math.Min(Dist[row+x],last-x);
                Dist[row+x]=d*d;
            }
        }
        var sites=new int[h];
        var cut=new double[h];
        var line=new double[h];
        for(int x=0;x<w;x++){
            int end=0;
            sites[0]=0;cut[0]=double.NegativeInfinity;
            for(int y=0;y<h;y++){
                line[y]=Dist[y*w+x]+(double)y*y;
                if(y==0)continue;
                double cross;
                while(true){
                    int i=sites[end];
                    cross=(line[y]-line[i])/(2.0*(y-i));
                    if(cross>cut[end])break;
                    end--;
                }
                sites[++end]=y;cut[end]=cross;
            }
            int cur=0;
            for(int y=0;y<h;y++){
                while(cur<end&&cut[cur+1]<=y)cur++;
                int i=sites[cur];int k=y*w+x;
                double d=Math.Sqrt(Math.Max(0,line[i]+(y-2.0*i)*y))*r;
                Dist[k]=(float)d;
                double edge=Math.Min(Math.Min(x+.5,w-x-.5),Math.Min(y+.5,h-y-.5))*r;
                // 只筛查车心的连通性，不用外接圆判死窄路。格心到格角取最坏偏差。
                if(d<=car.Inscribed+r*Math.Sqrt(.5)||edge<=car.Inscribed||(range!=null&&range[k]==0))Label[k]=-1;
            }
        }
        var queue=new Queue<int>();
        for(int i=0;i<Label.Length;i++) {
            if(Label[i]!=0)continue;
            int id=Areas.Count,size=0;Label[i]=id;queue.Enqueue(i);
            while(queue.Count>0) {
                int a=queue.Dequeue(),x=a%w;size++;
                void Add(int b){if(Label[b]==0){Label[b]=id;queue.Enqueue(b);}}
                if(x>0)Add(a-1);
                if(x+1<w)Add(a+1);
                if(a>=w)Add(a-w);
                if(a+w<Label.Length)Add(a+w);
            }
            if(size>Areas[Main])Main=id;
            Areas.Add(size);
        }
    }
    internal byte Cost(int k)=>Car.Cost(Dist[k],r);
    internal bool Usable(int id)=>id>0&&Areas[id]*r*r>=4*(Car.Nose+Car.Tail)*Car.Half;
    internal int LargeAreas {
        get {int count=0;for(int i=1;i<Areas.Count;i++)if(Usable(i))count++;return count;}
    }
}
}
