using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text;

namespace GroundBrush {
internal sealed class SliceSettings {
    internal double Resolution,Low,High,Radius;
    internal int Neighbors;
    internal bool Negative;
    internal double[] Pose=new double[6];
    internal const string SceneMark="# GroundBrush scene ";
    internal const string TransformMark="# GroundBrush inverse_xyz_rpy ";
    internal static readonly string[] Presets={"pcd2pgm - 手持室内.yaml","pcd2pgm - 手持室外.yaml"};
    internal static string Template(int index) {
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"config",Presets[index]);
        if(File.Exists(path))return File.ReadAllText(path,new UTF8Encoding(false,true));
        using(var stream=typeof(SliceSettings).Assembly.GetManifestResourceStream(index==0?"Indoor.yaml":"Outdoor.yaml")) {
            if(stream==null) throw new FileNotFoundException("缺少切图模板 "+path);
            using(var reader=new StreamReader(stream,Encoding.UTF8))return reader.ReadToEnd();
        }
    }
    internal static double[] Vector(string value) {
        double[] v=value.Trim().Trim('[',']').Split(',').Select(Map.Number).ToArray();
        if(v.Length!=6)throw new InvalidDataException("odom_to_lidar_odom 应包含 6 项平移和旋转参数。");
        return v;
    }
    static string Real(double n){
        var s=n.ToString("R",Map.Inv);
        return s.Contains(".")||s.Contains("E")?s:s+".0";
    }
    internal static string Format(double[] v)=>string.Join(", ",v.Select(Real));
    // 两种配置均使用单行标量；地图元数据另有坐标和场景注释。
    internal static Dictionary<string,string> Fields(string text) {
        var fields=new Dictionary<string,string>();
        foreach(string line in text.Split('\n')){
            string t=line.Split('#')[0].Trim();int i=t.IndexOf(':');if(i<1)continue;
            string key=t.Substring(0,i).Trim();
            if(fields.ContainsKey(key))throw new InvalidDataException("重复的配置参数 "+key);
            fields[key]=t.Substring(i+1).Trim().Trim('"','\'');
        }
        return fields;
    }
    internal static SliceSettings Parse(string text) {
        var fields=Fields(text);
        string Get(string key) {
            if(!fields.TryGetValue(key,out var value))throw new InvalidDataException("切图 YAML 缺少 "+key);
            return value;
        }
        var p=new SliceSettings();
        p.Resolution=Map.Number(Get("map_resolution"));p.Low=Map.Number(Get("thre_z_min"));
        p.High=Map.Number(Get("thre_z_max"));p.Radius=Map.Number(Get("thre_radius"));
        if(!int.TryParse(Get("thres_point_count"),NumberStyles.Integer,Map.Inv,out p.Neighbors))
            throw new InvalidDataException("邻点数应为整数。");
        string negative=Get("flag_pass_through").ToLowerInvariant();
        if(negative=="0"||negative=="1")p.Negative=negative=="1";
        else if(!bool.TryParse(negative,out p.Negative))throw new InvalidDataException("flag_pass_through 只能是 true 或 false。");
        if(fields.ContainsKey("odom_to_lidar_odom"))p.Pose=Vector(Get("odom_to_lidar_odom"));
        p.Check();return p;
    }
    internal void Check() {
        if(!((float)Resolution>0&&(float)Radius>0&&(float)High>(float)Low&&Neighbors>=0)||
           new[]{Resolution,Low,High,Radius}.Any(x=>!Analysis.Finite((float)x)))
            throw new InvalidDataException("请检查分辨率和半径为正值、高度上限大于下限、邻点数为非负整数。");
    }
    internal string Yaml() {
        Check();
        return FormattableString.Invariant($"pcd2pgm:\n  ros__parameters:\n    pcd_file: \"\"\n    odom_to_lidar_odom: [{Format(Pose)}]\n    flag_pass_through: {(Negative?"true":"false")}\n    map_resolution: {Real(Resolution)}\n    map_topic_name: map\n    thre_radius: {Real(Radius)}\n    thre_z_max: {Real(High)}\n    thre_z_min: {Real(Low)}\n    thres_point_count: {Neighbors}\n");
    }
    internal static Cloud Aligned(Cloud pc,double[] pose) {
        if(pose==null||pose.All(n=>n==0))return pc;
        // 与 WSL 相同，先减去平移，再按 X、Y、Z 顺序应用逆旋转。原始 PCD 不变。
        double cx=Math.Cos(pose[3]),sx=Math.Sin(pose[3]),cy=Math.Cos(pose[4]),sy=Math.Sin(pose[4]),
               cz=Math.Cos(pose[5]),sz=Math.Sin(pose[5]);
        int n=pc.Count;
        var result=new Cloud {X=new float[n],Y=new float[n],Z=new float[n],Color=pc.Color};
        for(int i=0;i<n;i++){
            double x=pc.X[i]-pose[0],y=pc.Y[i]-pose[1],z=pc.Z[i]-pose[2];
            double v=y*cx+z*sx,w=z*cx-y*sx,u=x*cy-w*sy;
            result.X[i]=(float)(u*cz+v*sz);result.Y[i]=(float)(v*cz-u*sz);
            result.Z[i]=(float)(x*sy+w*cy);
        }
        return result;
    }
}
internal sealed class SliceAdvice {
    public int Preset;
    public string Reason;
    public double Floor;
    public bool Planes;
    float groundLow=float.PositiveInfinity,groundHigh=float.NegativeInfinity;
    // 对每平方米只取一票。先找相邻地块也支持的低面，再排除与主要地势脱节的屋面。
    void EstimateGround(Cloud pc,int stride) {
        var tiles=new Dictionary<(int,int),float>();
        for(int i=0;i<pc.Count;i+=stride) {
            float x=pc.X[i],y=pc.Y[i],z=pc.Z[i];
            if(!Analysis.Finite(x)||!Analysis.Finite(y)||!Analysis.Finite(z))continue;
            var key=((int)Math.Floor(x),(int)Math.Floor(y));
            if(!tiles.TryGetValue(key,out float old)||z<old)tiles[key]=z;
        }
        var heights=new List<float>();
        foreach(var tile in tiles) {
            var (x,y)=tile.Key;
            int count=0;
            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                if(tiles.TryGetValue((x+dx,y+dy),out float z)&&Math.Abs(z-tile.Value)<=.30)count++;
            if(count>=6)heights.Add(tile.Value);
        }
        heights.Sort();
        // 独立下层也要保留。高处零散的平顶不能抬高全图的切割上限。
        for(int first=0;first<heights.Count;) {
            int end=first+1;
            while(end<heights.Count&&heights[end]-heights[end-1]<=.4)end++;
            if(end-first>=14) {
                groundLow=Math.Min(groundLow,heights[first]);
                if(end-first>=heights.Count*.05)groundHigh=heights[end-1];
            }
            first=end;
        }
    }
    internal static SliceAdvice Estimate(Cloud pc,bool forCut=true) {
        // 分位数避开飞点。水平地面与顶面同时成峰时，优先推荐单层室内模板。
        var levels=new List<float>();
        int step=Math.Max(1,pc.Count/350000);
        for(int i=0;i<pc.Count;i+=step) {
            if(Analysis.Finite(pc.X[i])&&Analysis.Finite(pc.Y[i])&&Analysis.Finite(pc.Z[i]))levels.Add(pc.Z[i]);
        }
        if(levels.Count==0)throw new InvalidDataException("没有有效的三维坐标。");
        levels.Sort();
        double Q(double q)=>levels[(int)((levels.Count-1)*q)];
        double span=Q(.99)-Q(.01);
        (double z,double share) Peak(double a,double b){
            int start=0,count=0,best=0;
            for(int end=0;end<levels.Count&&levels[end]<=b;end++){
                while(start<end&&(levels[start]<a||levels[end]-levels[start]>.16))start++;
                if(levels[start]>=a&&end-start+1>count){count=end-start+1;best=start;}
            }
            return (count==0?0:levels[best+count/2],(double)count/levels.Count);
        }
        var bottom=Peak(Q(.01)-.03,Q(.35));
        var top=Peak(bottom.z+1.9,bottom.z+5.5);
        // 高顶车间也有成片地板和顶面。只在双峰足够明显时向上搜索。
        if(span<8 && bottom.share>=.10 && top.share<.07) {
            var tall=Peak(bottom.z+5.5,bottom.z+7.5);
            if(tall.share>=.10)top=tall;
        }
        bool pair=bottom.share>=.045&&top.share>=.07&&span<8;
        bool indoor=pair||span<5.5&&bottom.share>=.045;
        string info=pair?$"地面 {bottom.z:F2} m，顶面 {top.z:F2} m":
            $"主要高度跨度 {span:F1} m"+(span<6?"，请核对场景":"");
        var advice=new SliceAdvice{Preset=indoor?0:1,Reason=info,Floor=bottom.z,Planes=pair};
        if(forCut&&!indoor)advice.EstimateGround(pc,step);
        return advice;
    }
    internal SliceSettings Suggest() {
        var spec=SliceSettings.Parse(SliceSettings.Template(Preset));
        if(spec.Negative||spec.Pose.Any(d=>d!=0))return spec;
        if(Planes&&Math.Abs(Floor)>.25) {
            double bias=Math.Round(Floor,2);
            spec.Low+=bias;spec.High+=bias;
        } else if(Preset==1 && (groundLow<spec.Low||groundHigh>spec.High)) {
            // 主地面超出模板时再扩展。下端包含阶梯下方的稀疏回波，上端覆盖离地障碍带。
            spec.Low=Math.Min(spec.Low,Math.Floor(groundLow-3));
            spec.High=Math.Max(spec.High,Math.Ceiling(groundHigh+3));
        }
        return spec;
    }
}
}
