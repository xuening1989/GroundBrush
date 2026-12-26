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
        var check=new Passage(map,raw,restricted,car).Check(a,b);
        Require(check.Route==null&&!check.Direct.Clear&&Test(car).Direct.Clear,"范围限制或取消限制错误");
        for(int k=0;k<raw.Length;k++)raw[k]=(byte)(raw[k]==0?255:1);
        map.Negate=true;
        Require(Test(car).Direct.Clear,"反色地图误判");
        raw[w*32+44]=255;
        Require(!Test(car).Direct.Clear,"反色障碍漏判");
        Console.WriteLine("PASS 车身边距、软膨胀、斜距、未知、道路范围、反色图");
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
