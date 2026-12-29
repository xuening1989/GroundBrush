using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using GroundBrush;

static class PassageTests {
    static void Require(bool v,string why) { if(!v)throw new Exception(why); }
    public static void Synthetic() {
        const int w=92,h=64;
        var map=new Map{W=w,H=h,Resolution=.08,Pixels=Enumerable.Repeat((byte)254,w*h).ToArray(),Free=.25,Occ=.65};
        int a=w*32+15,b=w*32+76;
        var raw=map.Pixels;
        for(int y=0;y<h;y++)if(y<29||y>35)raw[y*w+44]=0;
        Trip Test(Vehicle v)=>new Passage(map,raw,null,v).Check(a,b);
        // 门洞和代价均按固定几何夹具验算，允许修改默认车身后继续跑同一组断言。
        // 72 cm 门洞能容纳外扩后的 60 cm 车身，但容不下加两侧净空的 74 cm。
        var car=new Vehicle(.35,.35,.54,.03,.32,3.0,1.0,.50);
        Require(Test(car).Route==null,"56 cm 口不能放下带边距的车身");
        var compact=new Vehicle(car.Front,car.Rear,car.Width,0,car.Inflation,car.Factor,car.Offset,car.Turn);
        Require(Test(compact).Direct.Clear,"改变边距没有生效");
        raw[28*w+44]=raw[36*w+44]=254;
        var t=Test(car);
        Require(t.Direct.Clear&&!t.Direct.Buffer,"窄路不能把膨胀等同碰撞");
        // 9 格门洞半宽 36 cm，半车宽 24.5 cm 时单侧尚余 11.5 cm。
        var narrow=new Vehicle(car.Front,car.Rear,.49,car.Padding,car.Inflation,car.Factor,car.Offset,car.Turn);
        Require(Test(narrow).Direct.Buffer,"车身外净空重复计入了外扩边距");
        // 距离 32 cm 时，代价为 floor(252 * exp(-3 * (0.32 - 0.30)))。
        var f=new NavField(map,raw,null,car);
        Require(car.Cost(f.Dist[w*31+44],.08)==237&&car.Cost(f.Dist[w*30+44],.08)==253,
            "膨胀离散半径或衰减错误");
        Require(car.Cost(f.Dist[w*32+44],.08)==0&&Math.Abs(f.Dist[w*31+47]-.4)<1e-5,"非欧氏或半径外膨胀");
        raw[32*w+44]=128;
        Require(!map.IsOccupied(128)&&!map.IsFree(128),"未知样本阈值错误");
        Require(Test(car).Route==null,"未知格封口被穿透");
        raw[32*w+44]=254;
        var restricted=Enumerable.Repeat((byte)255,w*h).ToArray();
        for(int y=0;y<h;y++)restricted[y*w+46]=0;
        var scoped=new Passage(map,raw,restricted,car);
        var check=scoped.Check(a,b);
        Require(check.Route==null&&!check.Direct.Clear&&Test(car).Direct.Clear&&check.Comparison==null,"范围限制或取消限制错误");
        var compare=scoped.Check(a,b,true);
        Require(compare.Route==null&&!compare.InBand&&!compare.Comparison.Buffer&&
            compare.RangeGaps.SequenceEqual(new[]{32*w+46}),"范围外采样去重或净空不足提示错误");
        compare=new Passage(map,raw,restricted,narrow).Check(a,b,true);
        Require(compare.Route==null&&!compare.InBand&&compare.Comparison.Buffer&&restricted[32*w+46]==0,
            "全图净空满足不能改变道路范围或判定通过");
        raw[32*w+44]=128;
        Require(new Passage(map,raw,restricted,narrow).Check(a,b,true).Comparison==null,"对照线穿过未知格");
        raw[32*w+44]=254;
        for(int k=0;k<raw.Length;k++)raw[k]=(byte)(raw[k]==0?255:1);
        map.Negate=true;
        Require(Test(car).Direct.Clear,"反色地图误判");
        raw[w*32+44]=255;
        Require(!Test(car).Direct.Clear,"反色障碍漏判");
        Console.WriteLine("PASS 车身边距、软膨胀、斜距、未知、道路范围及只读对照、反色图");
        Approach(car);
        LocalClearance(car);
        AngledPassage(car);
    }
    static void AngledPassage(Vehicle car){
        // 斜向通道内有三个交错凸起。局部避碰后仍需提前摆正，才能留出两侧净空。
        const int w=112,h=120,a=20*w+30,b=100*w+78;
        var raw=Enumerable.Repeat((byte)254,w*h).ToArray();
        for(int y=8;y<112;y++){
            int center=y*w+18+(int)Math.Round(.6*y);
            raw[center-13]=raw[center+10]=0;
        }
        raw[54*w+54]=raw[60*w+56]=raw[66*w+58]=0;
        var map=new Map{W=w,H=h,Resolution=.08,Pixels=raw,Free=.25,Occ=.65};
        var before=(byte[])raw.Clone();
        var grid=new Passage(map,raw,null,car);
        foreach(int start in new[]{a,b}){
            int end=start==a?b:a;
            var t=grid.Check(start,end);
            Require(t.InBand&&t.Route.Clear&&t.Route.Buffer&&t.Route.Curvature<=1/car.Turn&&
                t.Route.Line.First()==grid.XY(start)&&t.Route.Line.Last()==grid.XY(end),"斜向窄口双向净空或端点错误");
        }
        Require(raw.SequenceEqual(before),"通行检查修改了斜向通道");
        raw[60*w+51]=0;
        var blocked=new Passage(map,raw,null,car).Check(a,b);
        Require(!blocked.InBand||!blocked.Route.Buffer,"斜向窄口新增障碍后仍误报限宽内净空通过");
        Console.WriteLine("PASS 斜向窄口双向净空、固定端点、原图保护及新增障碍");
    }
    static void LocalClearance(Vehicle car){
        // 两侧交错占用，原平滑曲线能避碰，但车角距障碍不足 10 cm。
        const int w=112,h=80,start=w*40+15,end=w*40+95;
        var raw=Enumerable.Repeat((byte)254,w*h).ToArray();
        foreach(int k in new[]{50*w+54,33*w+75,46*w+62,42*w+72})raw[k]=0;
        var map=new Map{W=w,H=h,Resolution=.08,Pixels=raw,Free=.25,Occ=.65};
        var grid=new Passage(map,raw,null,car);
        var trip=grid.Check(start,end);
        Require(!trip.Direct.Clear && trip.InBand && trip.Route.Clear && trip.Route.Buffer,
            "交错障碍间未找到满足净空要求的曲线");
        Require(trip.Route.Line.First()==grid.XY(start)&&trip.Route.Line.Last()==grid.XY(end)&&
            trip.Route.Curvature<=1/car.Turn && raw.Count(p=>p==0)==4,"微调改变了端点、障碍或转弯约束");
        Console.WriteLine("PASS 交错障碍处的局部曲线微调、限宽、净空与端点保持");
    }
    static void Approach(Vehicle car){
        // 80 cm 窄口后靠近侧墙停车。要先摆正车身，再提前转向，不能靠移动终点取得净空。
        const int w=550,h=180,start=96*w+40,end=77*w+490;
        var raw=Enumerable.Repeat((byte)254,w*h).ToArray();
        for(int y=0;y<h;y++)if(y<76||y>115)raw[y*w+136]=0;
        for(int y=0;y<=56;y++)for(int x=390;x<w;x++)raw[y*w+x]=0;
        var map=new Map{W=w,H=h,Resolution=.02,Pixels=raw,Free=.25,Occ=.65};
        var grid=new Passage(map,raw,null,car);
        var trip=grid.Check(start,end);
        var route=trip.Route;
        Require(!trip.Direct.Buffer&&trip.InBand&&route.Clear&&route.Buffer,"窄口及末段未找到净空合格的绕行");
        Require(route.Line.First()==grid.XY(start)&&route.Line.Last()==grid.XY(end)&&
            route.Curvature<=1/car.Turn,"绕行移动了端点或超出转弯约束");
        var closer=grid.Check(start,end-w);
        Require(closer.Direct.Clear&&closer.Route!=null&&!closer.Route.Buffer,"终点贴墙不能报净空通过");
        Console.WriteLine("PASS 窄口摆正、末段进入角、端点保持及临界净空");
    }
    public static void Window(Editor ed) {
        using(var img=new Renderer(ed))
        using(var w=new PassForm(ed,img.Photo){StartPosition=FormStartPosition.Manual,Location=new Point(-3400,-3000),ShowInTaskbar=false}){
            var original=(byte[])ed.Pixels.Clone();
            int revision=ed.Revision;bool dirty=ed.Dirty;
            var timer=Stopwatch.StartNew();
            void Ready(){
                do{Application.DoEvents();Thread.Sleep(10);}while(w.Busy&&timer.ElapsedMilliseconds<20000);
                Require(!w.Busy&&w.Grid!=null,"通行检查窗口未就绪");
            }
            w.Show();Ready();
            Require(w.Grid.Field.Car==Vehicle.Default,"通行检查未使用内置车身");
            int k=Array.FindIndex(ed.A.Allowed,b=>b!=0);
            Require(k>=0&&w.Grid.Pixels.SequenceEqual(ed.Pixels),"编辑图与检查快照不一致");
            var work=w.Measure(k,Math.Min(k+ed.W+1,ed.Pixels.Length-1));
            Ready();work.GetAwaiter().GetResult();Require(w.Trip!=null,"检查窗口选点失败");
            foreach(var c in w.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<CheckBox>()).Where(c=>c.Visible)){
                c.Checked=!c.Checked;Ready();
            }
            using(var bmp=new Bitmap(w.Width,w.Height))w.DrawToBitmap(bmp,new Rectangle(0,0,w.Width,w.Height));
            w.Close();
            Require(revision==ed.Revision&&dirty==ed.Dirty&&original.SequenceEqual(ed.Pixels),"通行窗口修改编辑器");
            Console.WriteLine("PASS 通行窗口、选点、膨胀和原云显示、道路范围切换及只读");
        }
    }
}
