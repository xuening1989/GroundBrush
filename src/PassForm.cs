using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GroundBrush {
// 只读窗口。试算复用 Editor.Auto 的候选规则，不写编辑历史、范围或正式文件。
internal sealed class PassForm : Form {
    readonly Editor ed;
    readonly Bitmap photo;
    Bitmap raster;
    Vehicle car=Vehicle.Default;
    internal Passage Grid;
    internal Trip Trip;
    readonly Surface view=new Surface{Dock=DockStyle.Fill,TabStop=true};
    readonly ListBox list=new ListBox{IntegralHeight=false,BorderStyle=BorderStyle.None};
    readonly ComboBox filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
    readonly CheckBox costs=new CheckBox{Text="膨胀层",Checked=true};
    readonly CheckBox cloud=new CheckBox{Text="原始点云"};
    readonly CheckBox scoped=new CheckBox{Text="限道路范围"};
    readonly CheckBox preview=new CheckBox{Text="试算自动清理"};
    readonly Label profile=new Label(),summary=new Label(),result=new Label(),hint=new Label(),readout=new Label();
    readonly Panel side=new Panel{Dock=DockStyle.Right,BackColor=Color.White};
    readonly FlowLayoutPanel top=new FlowLayoutPanel{Dock=DockStyle.Top,WrapContents=false};
    readonly Button fit=new Button{Text="全图"},clear=new Button{Text="重选"},configure=new Button{Text="车身参数"},
        coords=new Button{Text="输入两点"},jump=new Button{Text="回编辑器定位"};
    internal int Target=-1;
    int start=-1,end=-1,focus=-1;
    Point drag;
    bool panning;
    double cx,cy,zoom=1;
    internal bool Busy;
    List<RoadSite> sites;
    Analysis A=>ed.A;
    double ZoomScale=>zoom*Math.Min((view.Width-16.0)/A.W,(view.Height-16.0)/A.H);
    static readonly Color Ink=Color.FromArgb(19,47,66),Teal=Color.FromArgb(0,116,101),Rust=Color.FromArgb(176,62,39);
    sealed class Surface:Panel {
        internal Surface(){DoubleBuffered=true;ResizeRedraw=true;}
    }

    internal PassForm(Editor editor,Bitmap original) {
        ed=editor;photo=original;
        Text=$"GroundBrush {Program.VersionText}   ·   道路连通性检查   /   "+System.IO.Path.GetFileName(A.Map.FileName);
        StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;
        Font=new Font("Microsoft YaHei UI",9f);ForeColor=Ink;BackColor=Color.FromArgb(238,243,245);
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(960,area.Width),Math.Min(620,area.Height));
        ClientSize=new Size(Math.Min(1410,area.Width-32),Math.Min(872,area.Height-82));
        top.BackColor=Ink;
        foreach(var c in new Control[]{fit,clear,coords,configure,costs,cloud,scoped,preview}){
            if(c is Button b){b.BackColor=Color.White;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;}
            else c.ForeColor=Color.White;
            top.Controls.Add(c);
        }
        scoped.Checked=A.RoadCells>0;
        preview.Checked=ed.Changed==0&&A.AutoCount>0;
        preview.Visible=ed.Changed==0;
        filter.Items.AddRange(new[]{"全部复核位置","窄口补清","道路内低回波","道路间低点","分离的车心区","孤点补清"});
        filter.SelectedIndex=0;
        result.ForeColor=Teal;profile.ForeColor=Ink;
        jump.FlatStyle=FlatStyle.Flat;jump.BackColor=Teal;jump.ForeColor=Color.White;jump.FlatAppearance.BorderSize=0;
        summary.ForeColor=hint.ForeColor=Color.FromArgb(71,98,113);
        side.Controls.AddRange(new Control[]{profile,summary,result,hint,filter,list,jump});
        readout.Dock=DockStyle.Bottom;readout.TextAlign=ContentAlignment.MiddleLeft;
        readout.Text="  左键依次选择起点、终点。右键平移，滚轮缩放。仅检查静态地图。";
        Controls.AddRange(new Control[]{view,side,readout,top});
        fit.Click+=(s,e)=>Fit();clear.Click+=(s,e)=>ResetLine();
        coords.Click+=(s,e)=>EnterPoints();configure.Click+=(s,e)=>Settings();
        scoped.CheckedChanged+=async(s,e)=>await Build();
        preview.CheckedChanged+=async(s,e)=>await Build();
        costs.CheckedChanged+=(s,e)=>{Render();view.Invalidate();};cloud.CheckedChanged+=(s,e)=>view.Invalidate();
        filter.SelectedIndexChanged+=(s,e)=>Filter();list.SelectedIndexChanged+=async(s,e)=>await Locate();
        jump.Click+=(s,e)=>{Target=focus;Close();};
        view.Paint+=PaintMap;
        view.MouseDown+=async(s,e)=>{
            if(Busy||Grid==null)return;
            view.Focus();
            if(e.Button==MouseButtons.Right){drag=e.Location;panning=true;view.Capture=true;return;}
            if(e.Button!=MouseButtons.Left)return;
            int k=At(e.Location);if(k<0)return;
            if(Trip?.RangeGaps!=null){
                int closest=-1;double best=7*7;
                foreach(int gap in Trip.RangeGaps){
                    var p=ToScreen(Grid.XY(gap));
                    double d=(p.X-e.X)*(p.X-e.X)+(p.Y-e.Y)*(p.Y-e.Y);
                    if(d<=best){closest=gap;best=d;}
                }
                if(closest>=0){ShowGap(closest);view.Invalidate();return;}
            }
            if(start<0&&focus<0)foreach(var item in VisibleSites()){
                var p=ToScreen(Grid.XY(item.Index));
                if(Math.Abs(p.X-e.X)<=7&&Math.Abs(p.Y-e.Y)<=7){list.SelectedItem=item;return;}
            }
            if(start<0||end>=0){
                ResetLine();start=k;focus=k;jump.Enabled=true;result.Text="起点 "+Grid.World(k)+" m\n再点一下选择终点。";view.Invalidate();
            }else if(start!=k)await Measure(start,k);
        };
        view.MouseUp+=(s,e)=>{panning=false;view.Capture=false;};
        view.MouseCaptureChanged+=(s,e)=>panning=false;
        view.MouseMove+=(s,e)=>{
            if(Busy||Grid==null)return;
            if(panning){cx-=(e.X-drag.X)/ZoomScale;cy-=(e.Y-drag.Y)/ZoomScale;drag=e.Location;view.Invalidate();}
            int k=At(e.Location);if(k<0)return;
            var z=Analysis.Finite(A.Floor[k])&&Analysis.Finite(A.Top[k])?$"最高点 {(A.Top[k]-A.Floor[k])*100:+0.0;-0.0;0} cm":"缺少地面估计";
            readout.Text=$"  列 {k%A.W}  行 {k/A.W}    {Grid.World(k)} m    {z}    代价 {Grid.Field.Cost(k)}    左键选点  ·  右键平移  ·  滚轮缩放";
        };
        view.MouseWheel+=(s,e)=>{
            if(Busy||Grid==null)return;
            double old=ZoomScale;zoom=Math.Max(.75,Math.Min(220,zoom*Math.Pow(1.25,e.Delta/120.0)));
            cx+=(e.X-view.Width*.5)*(1/old-1/ZoomScale);cy+=(e.Y-view.Height*.5)*(1/old-1/ZoomScale);view.Invalidate();
        };
        Resize+=(s,e)=>Arrange();
        Shown+=async(s,e)=>{Arrange();Fit();await Build();};
        FormClosing+=(s,e)=>{if(Busy)e.Cancel=true;};
        FormClosed+=(s,e)=>raster?.Dispose();
        Arrange();ResetLine();
    }

    void Arrange(){
        float f=(float)Math.Max(.74,Math.Min(Font.Height/17.0,Math.Min(ClientSize.Width/970.0,ClientSize.Height/605.0)));
        int U(int t)=>(int)Math.Round(t*f);
        top.Height=U(51);top.Padding=new Padding(U(9),U(7),0,0);readout.Height=U(32);side.Width=U(326);
        int index=0;
        foreach(Control c in top.Controls){
            c.Width=U(new[]{57,57,88,90,82,100,112,125}[index++]);c.Height=U(32);c.Margin=new Padding(3,2,3,2);
        }
        int x=U(15),width=side.Width-x*2;
        profile.SetBounds(x,U(14),width,U(51));summary.SetBounds(x,U(69),width,U(47));
        result.SetBounds(x,U(119),width,U(107));hint.SetBounds(x,U(229),width,U(75));
        filter.SetBounds(x,U(307),width,U(30));
        list.SetBounds(x,U(345),width,Math.Max(40,side.Height-U(404)));
        jump.SetBounds(x,side.Height-U(48),width,U(35));
    }
    void LockUI(bool on) {
        Busy=on;top.Enabled=!on;list.Enabled=filter.Enabled=!on;
        UseWaitCursor=on;jump.Enabled=!on&&focus>=0;
    }
    internal async Task Build(){
        if(Busy)return;
        ResetLine();LockUI(true);result.Text="正在计算车身净空和连通区域…";
        try{
            var pixels=ed.Pixels;
            bool simulate=preview.Checked,limit=scoped.Checked;
            var data=await Task.Run(()=>{
                if(simulate){
                    pixels=(byte[])ed.Pixels.Clone();
                    for(int k=0;k<pixels.Length;k++)if(A.Eligible(k,ed.High))pixels[k]=A.Map.Blank;
                }
                var p=new Passage(A.Map,pixels,limit?A.Allowed:null,car);
                return (p,p.FindSites(A));
            });
            Grid=data.Item1;sites=data.Item2;
            profile.Text=$"{(simulate?"自动清理预览":"当前编辑图")}   ·   {(limit?"道路范围":"全图白格")}\n加边距 {(car.Nose+car.Tail)*100:G4} × {car.Half*200:G4} cm   膨胀 {car.Inflation*100:G4} cm";
            summary.Text=$"车心初筛 {Grid.Field.LargeAreas} 个较大区域，复核 {sites.Count} 组\n{(limit?"白格仍需现场确认。":"含未扫描白区，请核对真实路面。")}";
            Filter();Render();ResetLine();
        }catch(Exception ex){Grid=null;result.Text="检查失败。"+ex.Message;}
        finally{LockUI(false);view.Invalidate();}
    }
    void ResetLine(){
        Trip=null;start=end=focus=-1;list.ClearSelected();jump.Enabled=false;
        hint.Text="深绿为车心主区，蓝色为分离区域，浅绿为转向余量较小处。橙色为膨胀带，深色为阻挡。紫色虚线标出侧移边界。";
        result.ForeColor=Ink;
        result.Text="在图上依次单击起点和终点。先查直线，再按侧移限值和全图搜索。\n\n点击圆点或列表定位疑点。检查不改地图。";
        view.Invalidate();
    }
    void Filter(){
        list.BeginUpdate();list.Items.Clear();
        if(sites!=null)foreach(var s in sites)if(filter.SelectedIndex==0||s.Group==filter.SelectedIndex)list.Items.Add(s);
        list.EndUpdate();ResetLine();view.Invalidate();
    }
    void Fit(){cx=A.W*.5;cy=A.H*.5;zoom=1;view.Invalidate();}
    internal async Task Locate(){
        if(Busy||!(list.SelectedItem is RoadSite s)||Grid==null)return;
        Trip=null;start=end=-1;focus=s.Index;
        hint.Text="请核对实测点云和障碍位置。可用输入两点复核此处的通行余量。";
        cx=focus%A.W+.5;cy=focus/A.W+.5;
        zoom=1;zoom=Math.Max(1,Math.Min(150,Math.Min(view.Width,view.Height)*A.R/(ZoomScale*(s.Group==2?16:7))));
        jump.Enabled=true;result.ForeColor=Ink;
        result.Text=s.Title+"   "+Grid.World(focus)+" m\n"+new[]{"","按原云复查后补清的窄口候选。选两点核对，仍须留意车身余量。","路面附近存在回波，可能包含低障碍。请沿道路选取两点检查。","低点夹在两块空闲区之间。","可容车格心与主区分离。较窄位置仍需按方向检查。","已补清的孤立贴地回波。"}[s.Group];
        view.Invalidate();
        if(s.Start>=0)await Measure(s.Start,s.End,focus);
    }
    internal async Task Measure(int from,int to,int mark=-1){
        if(Busy||Grid==null)return;
        LockUI(true);start=from;end=to;focus=mark;Trip=null;
        hint.Text=$"起点格心 {Grid.World(from)} m\n终点格心 {Grid.World(to)} m";
        result.Text="检查转弯与车身扫掠…";view.Invalidate();
        try{
            bool compare=mark<0&&A.Indoor&&A.Range?.Automatic==true&&!ed.ScopeDirty;
            Trip=await Task.Run(()=>Grid.Check(from,to,compare));
            var d=Trip.Direct;var q=Trip.Route??Trip.Comparison;
            if(q!=null){
                var a=q.Line[q.Line.Length-2];var b=q.Line[q.Line.Length-1];
                double yaw=A.Map.Yaw+Math.Atan2(a.Y-b.Y,b.X-a.X);
                hint.Text+=$"\n末段进入角 {Math.IEEERemainder(yaw*180/Math.PI,360):F1}°（地图 +X 逆时针）";
            }
            if(Trip.Comparison!=null){ShowGap(Trip.RangeGaps[0]);return;}
            if(focus<0)focus=d.Hit>=0?d.Hit:d.Outside>=0?d.Outside:d.Inscribed;
            result.ForeColor=q==null||!Trip.InBand||!q.Buffer?Rust:Teal;
            string why=d.Clear?"外廓无碰撞":d.Hit>=0?"直线触格 "+Grid.World(d.Hit):d.Outside>=0?"直线超出检查范围":"车心进入内切膨胀区";
            result.Text=(mark>=0?"局部复核 · ":"")+Trip.Verdict+"\n"+why+(q==null?"\n可调整端点或检查实际道路范围。":
                $"\n侧移 {q.Deviation:F2} m   限制 ±{Trip.Limit:F2} m\n全长 {q.Length:F2} m   代价峰值 {q.Peak}\n车身外 {Vehicle.Clearance*100:G3} cm {(q.Buffer?"通过":"不足")}   ·   静态几何检查");
        }catch(Exception ex){result.Text="检查失败。"+ex.Message;}
        finally{LockUI(false);view.Invalidate();}
    }
    void ShowGap(int k){
        focus=k;
        var q=Trip.Comparison;
        double z=A.Bottom[k]-A.Floor[k];
        string height=Analysis.Finite(A.Bottom[k])&&Analysis.Finite(A.Floor[k])?
            $"最低回波相对拟合地面 {z:+0.00;-0.00;0} m":"缺少回波或地面估计";
        result.ForeColor=Rust;
        result.Text=$"道路范围内未通过 · 仅作全图对照\n侧移 {q.Deviation:F2}/{Trip.Limit:F2} m   {Vehicle.Clearance*100:G3} cm 净空{(q.Buffer?"满足":"不足")}\n"+
            $"车心超出范围 {Trip.RangeGaps.Length} 格   {Grid.World(k)}\n{height}\n点标记定位，需核实地面和净高。";
    }
    void Render(){
        if(Grid==null)return;
        int[] colors=new int[Grid.Pixels.Length];var f=Grid.Field;
        for(int k=0;k<colors.Length;k++){
            double d=f.Dist[k];int id=f.Label[k];
            int cost=costs.Checked?f.Cost(k):0;
            int c=d==0?0x243947:cost>0?(cost==253?0xe8a376:0xf6d58f):
                id<=0?0xf2f5f6:id!=f.Main?0x84b7e4:d<car.Round+A.R*Math.Sqrt(.5)?0x9edfc4:0x319e89;
            colors[k]=Renderer.RGB(c);
        }
        raster=Renderer.ToBitmap(A.W,A.H,colors,raster);
    }
    int At(Point p)=>Grid.Cell(new PointF((float)(cx+(p.X-view.Width*.5)/ZoomScale),(float)(cy+(p.Y-view.Height*.5)/ZoomScale)));
    PointF ToScreen(PointF p)=>new PointF((float)((p.X-cx)*ZoomScale+view.Width*.5),(float)((p.Y-cy)*ZoomScale+view.Height*.5));
    IEnumerable<RoadSite> VisibleSites()=>sites.Where(s=>filter.SelectedIndex==0||s.Group==filter.SelectedIndex)
        .GroupBy(t=>t.Group).SelectMany(v=>v.Take(5));
    void PaintMap(object sender,PaintEventArgs e){
        if(Grid==null||raster==null)return;
        var g=e.Graphics;
        g.InterpolationMode=ZoomScale<1?InterpolationMode.HighQualityBilinear:InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        var o=ToScreen(PointF.Empty);
        g.DrawImage(cloud.Checked?photo:raster,new RectangleF(o.X,o.Y,(float)(ZoomScale*A.W),(float)(ZoomScale*A.H)));
        g.SmoothingMode=SmoothingMode.AntiAlias;
        void Mark(int k,Color color,string label){
            if(k<0)return;
            var p=ToScreen(Grid.XY(k));float x=p.X,y=p.Y;
            using(var b=new SolidBrush(color))using(var pen=new Pen(Color.White,2)){
                g.FillEllipse(b,x-6,y-6,12,12);g.DrawEllipse(pen,x-6,y-6,12,12);
                if(label!=null){
                    var t=g.MeasureString(label,Font);g.FillRectangle(b,x+7,y-10,t.Width+8,t.Height+3);
                    g.DrawString(label,Font,Brushes.White,x+11,y-9);
                }
            }
        }
        if(sites!=null&&Trip==null&&focus<0)foreach(var item in VisibleSites())
            Mark(item.Index,item.Group==1||item.Group==5?Color.Indigo:Rust,null);
        if(Trip!=null){
            if(Trip.Direct!=Trip.Route&&Trip.Limit>0){
                var a=ToScreen(Grid.XY(start));var b=ToScreen(Grid.XY(end));
                float scale=(float)(Trip.Limit/Trip.Direct.Length);
                float dx=(b.Y-a.Y)*scale,dy=(a.X-b.X)*scale;
                using(var pen=new Pen(Color.FromArgb(197,92,48,160),1.6f){DashStyle=DashStyle.Dash}){
                    g.DrawLine(pen,a.X+dx,a.Y+dy,b.X+dx,b.Y+dy);
                    g.DrawLine(pen,a.X-dx,a.Y-dy,b.X-dx,b.Y-dy);
                }
            }
            if(Trip.Direct!=Trip.Route)using(var pen=new Pen(Trip.Direct.Clear?Color.DarkOrange:Color.OrangeRed,2.5f){DashStyle=DashStyle.Dash})
                g.DrawLine(pen,ToScreen(Grid.XY(start)),ToScreen(Grid.XY(end)));
            if(Trip.Route!=null){
                var path=Trip.Route.Line.Select(ToScreen).ToArray();
                using(var pen=new Pen(Color.White,5))g.DrawLines(pen,path);
                using(var pen=new Pen(Color.FromArgb(0,68,147),2.8f))g.DrawLines(pen,path);
            }
            if(Trip.RangeGaps!=null)foreach(int k in Trip.RangeGaps)Mark(k,Rust,null);
        }
        Mark(focus,focus>=0&&Grid.Field.Dist[focus]>0?Color.Indigo:Rust,null);Mark(start,Ink,"起");Mark(end,Teal,"终");
    }
    void EnterPoints(){
        if(Grid==null)return;
        using(var dlg=new Form{Text="输入两点 · 地图坐标（米）",StartPosition=FormStartPosition.CenterParent,
              ClientSize=new Size(392,188),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=Font}){
            var inputs=new TextBox[4];
            dlg.Controls.Add(new Label{Text="请按地图 YAML 坐标系填写，程序取所在格中心。",Left=16,Top=12,Width=370,Height=28});
            for(int i=0;i<4;i++){
                int left=16+(i%2)*186, y=43+(i/2)*41;
                dlg.Controls.Add(new Label{Text=new[]{"起点 X","起点 Y","终点 X","终点 Y"}[i],Left=left,Top=y+4,Width=53});
                var t=inputs[i]=new TextBox{Left=left+58,Top=y,Width=110};dlg.Controls.Add(t);
                int k=i<2?start:end;
                if(k>=0)t.Text=Grid.World(k).Trim('(',')').Split(',')[i%2].Trim();
            }
            var ok=new Button{Left=248,Top=132,Text="检查",Width=115,Height=35};dlg.Controls.Add(ok);dlg.AcceptButton=ok;
            int a=-1,b=-1;
            ok.Click+=(sender,e)=>{
                try{
                    int Cell(int i) {
                        double x=Map.Number(inputs[i].Text)-A.Map.X,y=Map.Number(inputs[i+1].Text)-A.Map.Y;
                        double c=Math.Cos(A.Map.Yaw),s=Math.Sin(A.Map.Yaw);
                        double u=(x*c+y*s)/A.R,v=(-x*s+y*c)/A.R;
                        if(!(u>=0&&u<A.W&&v>=0&&v<A.H))throw new FormatException("坐标超出地图。");
                        return (A.H-1-(int)v)*A.W+(int)u;
                    }
                    a=Cell(0);b=Cell(2);if(a==b)throw new FormatException("两点在同一格。");
                    dlg.DialogResult=DialogResult.OK;
                }catch(Exception ex)when(ex is FormatException||ex is System.IO.InvalidDataException){MessageBox.Show(dlg,ex.Message,"检查坐标");}
            };
            if(dlg.ShowDialog(this)==DialogResult.OK){
                ResetLine();Fit();
                cx=(a%A.W+b%A.W+1)*.5;cy=(a/A.W+b/A.W+1)*.5;
                zoom=Math.Max(1,Math.Min(110,Math.Min(view.Width/(Math.Abs(a%A.W-b%A.W)+4/A.R),
                    view.Height/(Math.Abs(a/A.W-b/A.W)+4/A.R))/ZoomScale));
                _=Measure(a,b);
            }
        }
    }
    void Settings(){
        using(var dlg=new Form{Text="车身及导航参数 · 本次检查",StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(387,450),FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,Font=Font}){
            var edits=new NumericUpDown[8];
            string[] labels={"基准点至前沿 (m)","基准点至后沿 (m)","车身总宽 (m)","每边外扩 (m)","膨胀半径 (m)","膨胀衰减系数","允许侧移 (m)","最小转弯半径 (m)"};
            double[] Values(Vehicle v)=>new[]{v.Front,v.Rear,v.Width,v.Padding,v.Inflation,v.Factor,v.Offset,v.Turn};
            void Fill(Vehicle v){var val=Values(v);for(int i=0;i<8;i++)edits[i].Value=(decimal)val[i];}
            for(int j=0;j<8;j++){
                int y=13+j*41;
                dlg.Controls.Add(new Label{Left=20,Top=y+5,Width=199,Text=labels[j]});
                edits[j]=new NumericUpDown{Left=229,Width=133,Top=y,Minimum=j==0||j==1||j==2||j==7?.01m:0,
                    Maximum=j==5?100:20,DecimalPlaces=j==7?6:3,Increment=j==5?.5m:.01m};
                dlg.Controls.Add(edits[j]);
            }
            Fill(car);
            dlg.Controls.Add(new Label{Text="仅用于本窗口的静态检查，不修改自动清理、地图或车辆配置。",Left=20,Top=343,Width=346,Height=45});
            var reset=new Button{Text=$"还原 {Vehicle.ProfileName} 参数",Left=18,Top=396,Width=136,Height=36};
            reset.Click+=(s,e)=>Fill(Vehicle.Default);dlg.Controls.Add(reset);
            var ok=new Button{Text="重新计算",Left=229,Top=396,Width=133,Height=36,DialogResult=DialogResult.OK};
            dlg.Controls.Add(ok);dlg.AcceptButton=ok;
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            var d=edits.Select(t=>(double)t.Value).ToArray();
            car=new Vehicle(d[0],d[1],d[2],d[3],d[4],d[5],d[6],d[7]);
            _=Build();
        }
    }
}
}
