using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GroundBrush {
internal sealed class SlicePreview : Control {
    Bitmap raster;
    float zoom=1,x,y;
    Point last;
    internal SlicePreview() {
        DoubleBuffered=true; ResizeRedraw=true; BackColor=Color.White;
        Cursor=Cursors.Hand;
        MouseDown+=(s,e)=>{Focus();last=e.Location;Capture=true;};
        MouseMove+=(s,e)=>{if(Capture&&e.Button!=MouseButtons.None){x+=e.X-last.X;y+=e.Y-last.Y;last=e.Location;Invalidate();}};
        MouseUp+=(s,e)=>Capture=false;
        MouseDoubleClick+=(s,e)=>Fit();
        MouseWheel+=(s,e)=>{
            float next=Math.Max(1,Math.Min(90,zoom*(e.Delta>0?1.35f:1/1.35f)));
            x=x+(e.X-Width*.5f-x)*(1-next/zoom);
            y=y+(e.Y-Height*.5f-y)*(1-next/zoom);
            zoom=next;if(zoom==1)Fit();else Invalidate();
        };
    }
    internal void Fit(){zoom=1;x=y=0;Invalidate();}
    internal void Set(Bitmap value){raster?.Dispose();raster=value;Fit();}
    protected override void Dispose(bool disposing){if(disposing)raster?.Dispose();base.Dispose(disposing);}
    protected override void OnPaint(PaintEventArgs e){
        if(raster==null){
            TextRenderer.DrawText(e.Graphics,"选择点云后在这里预览初版栅格",Font,ClientRectangle,Color.SlateGray,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            return;
        }
        float z=zoom*Math.Min((Width-16f)/raster.Width,(Height-16f)/raster.Height);
        float w=z*raster.Width,h=z*raster.Height;
        e.Graphics.InterpolationMode=z>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
        e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
        e.Graphics.DrawImage(raster,new RectangleF((Width-w)/2+x,(Height-h)/2+y,w,h));
    }
}

internal sealed class SliceForm : Form {
    readonly ComboBox scene=new ComboBox(),source=new ComboBox();
    readonly CheckBox negative=new CheckBox(),html=new CheckBox();
    readonly bool allowHtml;
    readonly TextBox[] fields=new TextBox[6];
    readonly Label hint,file,detail,stats,status,title,summary;
    readonly Button browse,import,export,preview,save,edit,finish;
    readonly SlicePreview grid=new SlicePreview();
    readonly bool single;
    readonly CancellationTokenSource cancel=new CancellationTokenSource();
    SlicePair pair;
    SliceAdvice advice;
    SliceSettings custom;
    SliceResult ready;
    Cloud probe;
    string selected;
    bool busy,changing;
    internal Inputs Result {get;private set;}
    internal bool Optimize {get;private set;}
    internal bool SaveOnly {get;private set;}
    internal bool WithHtml=>Optimize&&html.Checked&&html.Enabled;
    static readonly Color Teal=Color.FromArgb(0,118,102),Ink=Color.FromArgb(19,43,55),Muted=Color.FromArgb(69,98,111);
    internal SliceForm(string path,bool single,bool allowHtml=true) {
        this.single=single;this.allowHtml=allowHtml;
        Text="GroundBrush   /   从点云生成地图";
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
        BackColor=Color.FromArgb(241,246,247);ForeColor=Ink;
        var work=Screen.FromControl(this).WorkingArea;
        float d=Math.Min(Math.Min((work.Height-56)/650f,(work.Width-24)/1100f),DeviceDpi/96f);
        int S(int n)=>(int)Math.Round(d*n);
        Font=new Font("Microsoft YaHei UI",14*d,FontStyle.Regular,GraphicsUnit.Pixel);
        ClientSize=new Size(S(1100),S(650));
        MinimumSize=Size;
        var right=AnchorStyles.Right;var bottom=AnchorStyles.Bottom;
        var topLeft=AnchorStyles.Top|AnchorStyles.Left;
        void Place(Control c,int x,int y,int w,int h,AnchorStyles pins){
            c.Bounds=new Rectangle(S(x),S(y),S(w),S(h));c.Anchor=pins;Controls.Add(c);
        }
        Label Caption(string name,int x,int y,int w,int h=26,bool bold=false,Color? color=null) {
            var t=new Label{Text=name,AutoEllipsis=true,UseMnemonic=false,ForeColor=color??Muted,TextAlign=ContentAlignment.MiddleLeft};
            if(bold)t.Font=new Font(Font,FontStyle.Bold);
            Place(t,x,y,w,h,topLeft);return t;
        }
        Button ActionButton(string name,int x,int y,int w,Action action,bool main=false) {
            var c=new Button{Text=name,FlatStyle=FlatStyle.Flat,BackColor=main?Teal:Color.White,
                ForeColor=main?Color.White:Ink,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
            c.FlatAppearance.BorderColor=main?Teal:Color.FromArgb(198,214,217);
            c.Click+=(s,e)=>action();
            Place(c,x,y,w,36,y<580?topLeft:bottom|(x>500?right:AnchorStyles.Left));return c;
        }
        title=Caption("PCD 制图",20,14,140,36,true,Ink);
        title.Font=new Font("Microsoft YaHei UI",21*d,FontStyle.Bold,GraphicsUnit.Pixel);
        browse=ActionButton("选择点云",169,14,128,Browse);
        file=Caption("未选择点云",322,14,756,36,true,Teal);file.Anchor=topLeft|right;
        Caption("制图点云",20,71,100,30,true,Ink);
        Caption("切割模板",20,113,100,30,true,Ink);
        scene.Items.AddRange(new object[]{"自动推荐","手持室内","手持室外","自定义 YAML"});
        foreach(var c in new[]{source,scene}){
            c.DropDownStyle=ComboBoxStyle.DropDownList;
            Place(c,112,c==source?72:114,185,30,topLeft);
        }
        scene.SelectedIndex=0;
        hint=Caption("",20,154,277,76,false,Teal);
        summary=Caption("",20,286,277,100,true,Ink);
        var guide=Caption("核对场景和预览后，点右下角的\n「一键生成并优化」。\n\n初版存入 map，优化图存入 output。\n彩色地形图存入 terrain。",20,394,277,138);
        var settings=new List<Control>{negative};
        Button toggle=null;
        toggle=ActionButton("更多参数与保存方式",20,231,277,()=>ShowSettings(summary.Visible));
        string[] labels={"分辨率  m / 格","过滤半径  m","高度下限  m","高度上限  m","最少邻点数","平移与旋转  x, y, z, roll, pitch, yaw"};
        for(int i=0;i<6;i++) {
            int x=20+(i<4?i%2:0)*145,y=270+(i==5?3:i/2)*59;
            settings.Add(Caption(labels[i],x,y,i==5?277:130));
            fields[i]=new TextBox{BorderStyle=BorderStyle.FixedSingle};
            Place(fields[i],x,y+27,i==5?277:130,30,topLeft);
            settings.Add(fields[i]);
            fields[i].TextChanged+=(s,e)=>Mark();
        }
        negative.Text="反选高度区间";Place(negative,165,411,138,34,topLeft);
        negative.CheckedChanged+=(s,e)=>Mark();
        import=ActionButton("导入 YAML",20,510,130,Import);
        export=ActionButton("另存参数",165,510,132,Export);
        detail=Caption("初版预览",322,64,685,32,true,Ink);detail.Anchor=topLeft|right;
        var fit=ActionButton("全图",1009,60,69,grid.Fit);fit.Anchor=AnchorStyles.Top|right;
        Place(grid,322,104,756,363,topLeft|right|bottom);
        stats=Caption("",322,474,756,31,true,Ink);stats.Anchor=AnchorStyles.Left|bottom|right;
        var help=Caption("滚轮缩放，拖动平移，双击复位。白色含未扫描区域，切片外的低矮物可能缺失。",322,508,756,36);
        help.Anchor=AnchorStyles.Left|bottom|right;
        status=Caption("仅读取所选点云，初版 PGM 与配套 YAML 保存到 map。",20,552,1058,33,false,Teal);
        status.Anchor=AnchorStyles.Left|bottom|right;
        preview=ActionButton("重新预览",20,596,130,()=>Run(null,0));
        html.Text=allowHtml?"同步生成三维展示 HTML（仅一键优化）":"已有 HTML 正在生成";
        html.ForeColor=Teal;
        Place(html,170,596,423,36,AnchorStyles.Left|bottom);
        save=ActionButton("仅存初版",612,596,128,()=>Run(null,1));
        edit=ActionButton("生成并编辑",752,596,137,()=>Run(null,2));
        finish=ActionButton("一键生成并优化",901,596,177,()=>Run(null,3),true);
        settings.AddRange(new Control[]{import,export,save,edit});
        void ShowSettings(bool visible){
            foreach(var control in settings)control.Visible=visible;
            guide.Visible=summary.Visible=!visible;
            toggle.Text=visible?"收起设置":"更多参数与保存方式";
        }
        ShowSettings(false);
        source.SelectedIndexChanged+=(s,e)=>{if(!changing&&!busy&&pair!=null){Mark();Run(null,0);}};
        scene.SelectedIndexChanged+=(s,e)=>{
            if(changing||busy)return;
            if(scene.SelectedIndex==3){
                ShowSettings(true);
                if(custom==null){Import();return;}
            }
            ChangePreset();
        };
        FormClosing+=(s,e)=>{if(busy){cancel.Cancel();e.Cancel=true;status.Text="正在结束制图…";}};
        Shown+=(s,e)=>{if(path==null){SetBusy(false);Browse();}else Run(path,0);};
    }
    void Browse() {
        using(var dialog=new OpenFileDialog{Title="选择原始或定位点云，同名的一组将自动匹配",Filter="点云文件|*.pcd",
            RestoreDirectory=true,InitialDirectory=selected==null?Slicer.Folder:Path.GetDirectoryName(selected)}){
            if(dialog.ShowDialog(this)==DialogResult.OK)Run(dialog.FileName,0);
        }
    }
    void Failure(Exception e) {
        status.ForeColor=Color.Firebrick;status.Text=e.Message;
        MessageBox.Show(this,e.Message,"制图未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    int activeScene;
    void Import(){
        try {
            using(var dlg=new OpenFileDialog{Title="导入 pcd2pgm 切割参数",Filter="切图 YAML|*.yaml;*.yml",RestoreDirectory=true}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                custom=SliceSettings.Parse(File.ReadAllText(dlg.FileName,new UTF8Encoding(false,true)));
                changing=true;scene.SelectedIndex=3;changing=false;
                ChangePreset();
            }
        }catch(Exception e){Failure(e);}
        finally{changing=true;scene.SelectedIndex=activeScene;changing=false;}
    }
    void Export(){
        try{
            string text=ReadFields().Yaml();
            using(var dlg=new SaveFileDialog{Title="另存切图参数",Filter="切图 YAML|*.yaml",RestoreDirectory=true,
                FileName="pcd2pgm - 自定义.yaml",OverwritePrompt=false}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                using(var stream=new FileStream(dlg.FileName,FileMode.CreateNew))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))writer.Write(text);
                status.Text="已保存切图参数  ·  "+dlg.FileName;
            }
        }catch(Exception e){Failure(e);}
    }
    protected override void Dispose(bool disposing){
        if(disposing)cancel.Dispose();
        base.Dispose(disposing);
    }
    void Mark(){
        if(changing)return;
        ready=null;grid.Set(null);stats.Text="";detail.Text="初版预览";
        summary.Text=$"分辨率    {fields[0].Text} m / 格\n{(negative.Checked?"排除高度":"切割高度")}    {fields[2].Text} ～ {fields[3].Text} m\n过滤半径    {fields[1].Text} m";
        status.ForeColor=Teal;status.Text="参数有变化，点击重新预览或直接生成。";
    }
    void ChangePreset(){
        try{ApplyPreset();if(pair!=null)Run(null,0);}
        catch(Exception e){changing=true;scene.SelectedIndex=activeScene;changing=false;Failure(e);}
    }
    void ApplyPreset(){
        int index=scene.SelectedIndex;
        var p=index==3?custom:index==0?advice?.Suggest():SliceSettings.Parse(SliceSettings.Template(index-1));
        if(p==null)return;
        changing=true;
        try{
            activeScene=index;
            fields[0].Text=p.Resolution.ToString("R",Map.Inv);
            fields[1].Text=p.Radius.ToString("R",Map.Inv);
            fields[2].Text=p.Low.ToString("R",Map.Inv);
            fields[3].Text=p.High.ToString("R",Map.Inv);
            fields[4].Text=p.Neighbors.ToString(Map.Inv);
            fields[5].Text=SliceSettings.Format(p.Pose);
            negative.Checked=p.Negative;
        }finally{changing=false;}
        Mark();
    }
    SliceSettings ReadFields(){
        if(!int.TryParse(fields[4].Text,NumberStyles.Integer,Map.Inv,out int k))
            throw new InvalidDataException("最少邻点数应为非负整数。");
        var p=new SliceSettings{Resolution=Map.Number(fields[0].Text),Radius=Map.Number(fields[1].Text),
            Low=Map.Number(fields[2].Text),High=Map.Number(fields[3].Text),Neighbors=k,
            Negative=negative.Checked,Pose=SliceSettings.Vector(fields[5].Text)};
        p.Check();return p;
    }
    void SetBusy(bool value){
        busy=value;browse.Enabled=!value;
        foreach(var c in new Control[]{scene,negative,import,export,preview,save,edit,finish})c.Enabled=!value&&pair!=null;
        foreach(var box in fields)box.Enabled=!value&&pair!=null;
        source.Enabled=!value&&pair!=null&&pair.Both;
        html.Enabled=!value&&allowHtml&&HtmlExport.IsOriginal(pair?.Dense);
        if(!value&&!html.Enabled)html.Checked=false;
        UseWaitCursor=value;
    }
    async void Run(string path,int action){
        if(busy)return;
        SetBusy(true);status.ForeColor=Teal;
        try{
            if(path!=null){
                Mark();
                probe=null;pair=null;selected=null;file.Text="正在读取点云…";hint.Text="";
                status.Text="正在分析点云的高度分布…";
                var files=SlicePair.Open(path,single);
                probe=await Task.Run(()=>Cloud.Load(files.Preferred,allowHtml&&HtmlExport.IsOriginal(files.Preferred)));
                cancel.Token.ThrowIfCancellationRequested();
                advice=await Task.Run(()=>SliceAdvice.Estimate(probe));
                pair=files;
                changing=true;
                source.Items.Clear();
                if(pair.Both)source.Items.AddRange(new object[]{"自动（优先原云）","原始点云","定位点云 / loc"});
                else source.Items.Add("所选单份点云");
                source.SelectedIndex=0;
                changing=false;
                ApplyPreset();
            }
            int mode=scene.SelectedIndex==1?0:scene.SelectedIndex==2?1:advice.Preset;
            selected=source.SelectedIndex==1?pair.Dense:source.SelectedIndex==2?pair.Loc:pair.Preferred;
            bool useDetail=pair.Both&&selected==pair.Loc;
            file.Text=Path.GetFileName(selected)+(useDetail?"　·　优化时另用 "+Path.GetFileName(pair.Dense):"");
            hint.Text="推荐"+(advice.Preset==0?"室内":"室外")+"  ·  "+advice.Reason+"\n"+
                (!pair.Both?"仅有一份点云，按所选文件切图。":useDetail?
                "loc 可能漏掉细障碍，原云仅复核已有黑格。":mode==0?
                "原云可保留较连续的墙线。":"原云保留细障碍，优化时复核路面边缘。");
            if(ready==null){
                SliceSettings p=ReadFields();
                status.Text="正在加载制图点云…";
                IProgress<string> progress=new Progress<string>(msg=>{if(!IsDisposed&&busy)status.Text=msg+"…";});
                var cut=await Task.Run(()=>{
                    probe=Cloud.Load(selected,allowHtml&&HtmlExport.IsOriginal(selected),probe);
                    var r=Slicer.Cut(probe,p,progress.Report,cancel.Token);
                    var map=r.Map;
                    var image=Renderer.ToBitmap(map.W,map.H,Array.ConvertAll(map.Pixels,b=>Renderer.Gray(b)));
                    return (r,image);
                });
                ready=cut.Item1;grid.Set(cut.Item2);
            }
            cancel.Token.ThrowIfCancellationRequested();
            var m=ready.Map;
            detail.Text=$"{m.W:N0} × {m.H:N0} 格    /    {m.Resolution*100:G4} cm    /    原点 ({m.X:F4}, {m.Y:F4}) m";
            stats.Text=ready.Summary;
            string target=Slicer.InitialPath(selected);
            if(action==0){status.Text="初版将存入  ·  "+target+"  +  同名 YAML";return;}
            bool? indoor=scene.SelectedIndex==2?false:scene.SelectedIndex!=3&&mode==0?(bool?)true:null;
            Result=Slicer.SaveInitial(ready,selected,target,single,indoor);
            Result.Prepared=probe;probe=null;
            SaveOnly=action==1;Optimize=action==3;
        }catch(OperationCanceledException)when(cancel.IsCancellationRequested){}
        catch(Exception e){if(!cancel.IsCancellationRequested)Failure(e);}
        finally{
            SetBusy(false);
            if(cancel.IsCancellationRequested)Close();
            else if(Result!=null){DialogResult=DialogResult.OK;Close();}
        }
    }
}
}
