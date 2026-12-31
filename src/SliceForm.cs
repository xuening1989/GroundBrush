using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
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
    readonly Label hint,file,detail,stats,status,title,summary,guide;
    const string SingleGuide="核对场景和预览后，点右下角的\n「一键生成并优化」。\n\n初版存入 map，优化图存入 output。\n彩色地形图存入 terrain。";
    readonly Button browse,import,export,preview,save,edit,finish,layerButton,toggle;
    readonly ListBox maps=new ListBox{HorizontalScrollbar=true,IntegralHeight=false,BorderStyle=BorderStyle.FixedSingle};
    readonly Action<bool> showSettings;
    int layerIndex=-1;
    GroundLayers layers;
    Map[] exported;
    Map selectedResult;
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
    internal Editor Optimized {get;private set;}
    internal bool Optimize=>Optimized!=null;
    internal string Output {get;private set;}
    internal bool SaveOnly {get;private set;}
    internal bool WithHtml=>Optimize&&html.Checked&&html.Enabled;
    static readonly Color Teal=Color.FromArgb(0,118,102),Ink=Color.FromArgb(19,43,55),Muted=Color.FromArgb(69,98,111);
    internal SliceForm(string path,bool single,bool allowHtml=true,bool saved=false,string current=null) {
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
        var cloudTitle=Caption("制图点云",20,71,100,30,true,Ink);
        var sceneTitle=Caption("切割模板",20,113,100,30,true,Ink);
        scene.Items.AddRange(new object[]{"自动推荐","手持室内","手持室外","自定义 YAML"});
        foreach(var c in new[]{source,scene}){
            c.DropDownStyle=ComboBoxStyle.DropDownList;
            Place(c,112,c==source?72:114,185,30,topLeft);
        }
        scene.SelectedIndex=0;
        hint=Caption("",20,154,277,76,false,Teal);
        summary=Caption("",20,286,277,100,true,Ink);
        guide=Caption(SingleGuide,20,394,277,138);
        var settings=new List<Control>{negative};
        toggle=ActionButton("更多参数与保存方式",20,231,277,()=>showSettings(summary.Visible));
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
        var help=Caption("",322,508,756,36);
        help.Anchor=AnchorStyles.Left|bottom|right;
        status=Caption("仅读取所选点云，初版 PGM 与配套 YAML 保存到 map。",20,552,1058,33,false,Teal);
        status.Anchor=AnchorStyles.Left|bottom|right;
        preview=ActionButton("重新预览",20,596,130,()=>Run(null,Operation.Preview));
        html.Text=allowHtml?"同步生成三维展示 HTML（仅一键优化）":"已有 HTML 正在生成";
        html.ForeColor=Teal;
        Place(html,170,596,423,36,AnchorStyles.Left|bottom);
        save=ActionButton("仅存初版",612,596,128,()=>Run(null,Operation.Save));
        edit=ActionButton("生成并编辑",752,596,137,()=>Run(null,Operation.Edit));
        finish=ActionButton("一键生成并优化",901,596,177,()=>Run(null,Operation.Open),true);
        layerButton=ActionButton("识别并分层导出",612,596,277,()=>Run(null,Operation.Layers));
        html.CheckedChanged+=(s,e)=>LayerButton();
        settings.AddRange(new Control[]{import,export,save,edit});
        Place(maps,20,68,277,201,topLeft);
        var slicing=new Control[]{cloudTitle,sceneTitle,scene,source,hint,toggle,html};
        showSettings=visible=>{
            bool list=exported!=null;
            foreach(var control in slicing)control.Visible=!list;
            maps.Visible=list;
            help.Text="滚轮缩放，拖动平移，双击复位。"+(list?"打开的是磁盘上已保存的地图。":"普通初版的白色可能包含未扫描区。请核对低矮障碍。");
            foreach(var control in settings)control.Visible=visible;
            guide.Visible=summary.Visible=!visible;
            layerButton.Visible=!visible;
            toggle.Text=visible?"收起设置":"更多参数与保存方式";
        };
        showSettings(false);
        maps.SelectedIndexChanged+=(s,e)=>{if(!busy&&maps.SelectedIndex>=0)Run(null,Operation.Select);};
        source.SelectedIndexChanged+=(s,e)=>{if(!changing&&!busy&&pair!=null){Mark();Run(null,Operation.Preview);}};
        scene.SelectedIndexChanged+=(s,e)=>{
            if(changing||busy)return;
            if(scene.SelectedIndex==3){
                showSettings(true);
                if(custom==null){Import();return;}
            }
            ChangePreset();
        };
        FormClosing+=(s,e)=>{if(busy){cancel.Cancel();e.Cancel=true;status.Text="正在结束制图…";}};
        Shown+=(s,e)=>{
            if(saved)Run(path,Operation.Saved,current);
            else if(path==null){SetBusy(false);Browse();}else Run(path,Operation.Preview);
        };
    }
    void Browse() {
        using(var dialog=new OpenFileDialog{Title="选择原始或定位点云，同名的一组将自动匹配",Filter="点云文件|*.pcd",
            RestoreDirectory=true,InitialDirectory=selected==null?Slicer.Folder:Path.GetDirectoryName(selected)}){
            if(dialog.ShowDialog(this)==DialogResult.OK)Run(dialog.FileName,Operation.Preview);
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
        try{ApplyPreset();if(pair!=null)Run(null,Operation.Preview);}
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
    void LayerButton(){
        bool detected=layers!=null&&layers.Count>1;
        bool result=exported!=null;
        guide.Text=result?"点选左侧列表切换预览。\n预览不会写入文件。\n\n进入编辑和通行检查时，\n才需要读取原始点云。":
            detected&&scene.SelectedIndex==0?"检测到多层地面。\n\n分层导出使用室外模板，逐层优化。\n普通优化仅生成一张图。\n同步 HTML 仅适用于普通优化。":SingleGuide;
        if(result){
            var next=exported[(maps.SelectedIndex+1)%exported.Length];
            layerButton.Text=next.Layer>0?$"切换预览  ·  L{next.Layer:D2}":"切换预览";
        }else layerButton.Text=detected?$"检测到 {layers.Count} 层 · 分层导出":"识别并分层导出";
        layerButton.Enabled=!busy&&(result?exported.Length>1:pair!=null&&scene.SelectedIndex==0&&!html.Checked);
        layerButton.ForeColor=detected&&!result?Color.White:Teal;
        layerButton.BackColor=detected&&!result?Teal:Color.White;
    }
    async Task ShowMaps(Map[] files,string current=null){
        exported=files;
        showSettings(false);
        title.Text="已生成地图";
        Text="GroundBrush   /   已生成地图";
        maps.Items.Clear();
        foreach(var m in files)maps.Items.Add((m.Layer>0?$"L{m.Layer:D2}    ":"")+m.Batch);
        int index=Array.FindIndex(files,m=>string.Equals(m.FileName,current,StringComparison.OrdinalIgnoreCase));
        await ShowLayer(Math.Max(0,index));
    }
    async Task ShowLayer(int index){
        maps.SelectedIndex=index;
        layerIndex=-1;
        var path=exported[index].FileName;
        file.Text=Path.GetFileName(path);
        grid.Set(null);stats.Text=path;summary.Text="";detail.Text="读取已有栅格…";
        var (map,image)=await Task.Run(()=>{
            var m=Map.Load(path);
            return (m,PreviewImage(m));
        });
        if(cancel.IsCancellationRequested){image.Dispose();return;}
        grid.Set(image);
        layerIndex=index;
        string level=map.Layer>0?$"分层地图 L{map.Layer:D2} / {map.LayerCount:D2}":"已生成地图";
        detail.Text=$"{level}    ·    {map.W} × {map.H} 格    /    {map.Resolution*100:G4} cm";
        summary.Text=(layers!=null?layers.Describe(index):level)+$"\n原点  ({map.X:G6}, {map.Y:G6}) m\n共 {exported.Length} 张可查看的地图";
        status.Text=map.Layer>0?"灰色为未知区域。按层检查通行，不可跨层连线。分层地图未复制整场定位云。":
            "正在查看已有地图。打开编辑前请核对所选地图和点云。";
    }
    static Bitmap PreviewImage(Map m)=>Renderer.ToBitmap(m.W,m.H,Array.ConvertAll(m.Pixels,b=>Renderer.Gray(b)));
    void SetBusy(bool value){
        busy=value;browse.Enabled=!value;
        bool result=exported!=null;
        foreach(var c in new Control[]{scene,negative,import,export,save,edit})c.Enabled=!value&&!result&&pair!=null;
        maps.Enabled=!value;
        preview.Enabled=!value&&(result||pair!=null);
        finish.Enabled=!value&&(result?layerIndex>=0:pair!=null);
        toggle.Enabled=!value&&!result;
        preview.Text=result?(selected!=null?"重新制图":"关闭预览"):"重新预览";
        finish.Text=result?(layerIndex>=0&&exported[layerIndex].Layer>0?"打开所选层":"打开编辑"):"一键生成并优化";
        layerButton.Visible=summary.Visible;
        foreach(var box in fields)box.Enabled=!value&&!result&&pair!=null;
        source.Enabled=!value&&!result&&pair!=null&&pair.Both;
        html.Enabled=!value&&!result&&allowHtml&&HtmlExport.IsOriginal(pair?.Dense);
        if(!value&&!html.Enabled)html.Checked=false;
        LayerButton();
        UseWaitCursor=value;
    }
    enum Operation { Preview, Save, Edit, Open, Layers, Select, Saved, Rebuild }
    MapBatch ChooseBatch(int count,bool initialOnly=false) {
        var fresh=MapBatch.Next(selected,count);
        var old=MapBatch.Previous(selected,count,selectedResult);
        string stem=Path.GetFileNameWithoutExtension(selected);
        if(old==null&&fresh.Name==stem&&!(selectedResult?.MatchesSource(selected)==true&&(selectedResult.Layer>0)==(count>0)))return fresh;
        string warning=initialOnly?"此操作只生成初版，不能单独覆盖整套地图。要更新整套，请使用「一键生成并优化」。":
            old==null?"同名文件已存在，无法确认完整批次，请另存。":old.Conflict(selected,count);
        if(old!=null&&Owner is MainForm main&&old.Includes(main.Files?.Pgm)&&main.Ed.Dirty)
            warning="当前批次有未保存的修改。请先保存，或另存一份。";
        using var dialog=new Form{Text="重新制图",StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
            MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,AutoScaleMode=AutoScaleMode.None,
            Font=Font,BackColor=Color.White,ForeColor=Ink};
        int ScalePx(int value)=>(int)Math.Round(value*Font.Size/14);
        dialog.ClientSize=new Size(ScalePx(530),ScalePx(246));
        void Place(Control control,int x,int y,int width,int height){
            control.SetBounds(ScalePx(x),ScalePx(y),ScalePx(width),ScalePx(height));dialog.Controls.Add(control);
        }
        string scope=count>0?$"全部 {count} 层":"单张地图";
        Place(new Label{Text=$"已有制图结果  ·  {scope}",Font=new Font(Font,FontStyle.Bold)},22,19,490,26);
        Place(new Label{Text=old?.Name??stem,UseMnemonic=false,AutoEllipsis=true,ForeColor=Teal},22,51,490,26);
        string replace="覆盖会同步更新初版、优化图、道路范围和地形图"+(old?.HasLoc==true?"，并更新定位云":"")+"。\n该批次的手动改图和手改范围会被替换。";
        Place(new Label{Text=warning??replace,ForeColor=Color.Firebrick},22,84,490,58);
        Place(new Label{Text="另存为新批次  ·  "+fresh.Name,AutoEllipsis=true,UseMnemonic=false},22,150,490,28);
        Button Choice(string text,int x,int width,DialogResult answer,Color bg,Color fg){
            var button=new Button{Text=text,DialogResult=answer,FlatStyle=FlatStyle.Flat,BackColor=bg,ForeColor=fg};
            button.FlatAppearance.BorderColor=bg==Color.White?Color.LightGray:bg;
            Place(button,x,189,width,38);return button;
        }
        var stop=Choice("取消",405,103,DialogResult.Cancel,Color.White,Ink);
        dialog.CancelButton=stop;dialog.ActiveControl=stop;
        Choice("覆盖原有结果",22,175,DialogResult.Yes,Color.White,Color.Firebrick).Enabled=warning==null;
        Choice("另存一份",214,174,DialogResult.No,Teal,Color.White);
        switch(dialog.ShowDialog(this)){
            case DialogResult.Yes:return old;
            case DialogResult.No:return fresh;
            default:status.Text="已取消保存。原有结果未变。";return null;
        }
    }
    async void Run(string path,Operation action,string current=null){
        if(busy)return;
        SetBusy(true);status.ForeColor=Teal;
        try{
            if(action==Operation.Saved){
                selected=path;
                var files=Map.Saved(path,current);
                if(files.Length==0){
                    MessageBox.Show(this,"没有找到可查看的 PGM 和同名 YAML。请先制图或用「打开文件」选择其他地图。","已生成地图");
                    DialogResult=DialogResult.Cancel;return;
                }
                await ShowMaps(files,current);return;
            }
            if(exported!=null){
                if(action==Operation.Layers||action==Operation.Select){
                    await ShowLayer(action==Operation.Select?maps.SelectedIndex:(maps.SelectedIndex+1)%exported.Length);
                    return;
                }
                if(action==Operation.Open){
                    var input=await Task.Run(()=>Inputs.FromSaved(exported[layerIndex],selected,single));
                    if(layers!=null){
                        status.Text="正在读取所选层的实测点…";
                        input.Prepared=await Task.Run(()=>layers.Extract(probe,layerIndex,cancel.Token));
                    }
                    Result=input;
                    probe=null;return;
                }
                if(path==null&&selected==null){DialogResult=DialogResult.Cancel;return;}
                if(path==null){
                    selectedResult=layerIndex<0?null:exported[layerIndex];
                    path=selected;action=Operation.Rebuild;
                }
                exported=null;showSettings(false);title.Text="PCD 制图";Text="GroundBrush   /   从点云生成地图";
            }
            if(path!=null){
                Mark();
                probe=null;pair=null;selected=null;layers=null;file.Text="正在读取点云…";hint.Text="";
                status.Text="正在分析点云的高度分布…";
                var files=SlicePair.Open(path,single);
                if(action!=Operation.Rebuild){
                    selectedResult=null;
                    var saved=Map.Saved(files.Preferred);
                    if(saved.Length>0){selected=files.Preferred;await ShowMaps(saved);return;}
                }
                action=Operation.Preview;
                probe=await Task.Run(()=>Cloud.Load(files.Preferred,allowHtml&&HtmlExport.IsOriginal(files.Preferred)));
                cancel.Token.ThrowIfCancellationRequested();
                advice=await Task.Run(()=>SliceAdvice.Estimate(probe));
                if(advice.Preset==1)layers=await Task.Run(()=>new GroundLayers(probe,cancel.Token));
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
            string next=source.SelectedIndex==1?pair.Dense:source.SelectedIndex==2?pair.Loc:pair.Preferred;
            if(selected!=null&&selected!=next)layers=null;
            selected=next;
            bool useDetail=pair.Both&&selected==pair.Loc;
            file.Text=Path.GetFileName(selected)+(useDetail?"　·　优化时另用 "+Path.GetFileName(pair.Dense):"");
            hint.Text="推荐"+(advice.Preset==0?"室内":"室外")+"  ·  "+advice.Reason+"\n"+
                (!pair.Both?"仅有一份点云，按所选文件切图。":useDetail?
                "loc 可能漏掉细障碍，原云仅复核已有黑格。":mode==0?
                "原云可保留较连续的墙线。":"原云保留细障碍，优化时复核路面边缘。");
            IProgress<string> progress=new Progress<string>(msg=>{if(!IsDisposed&&busy)status.Text=msg+"…";});
            if(action==Operation.Layers){
                status.Text="正在识别连续地面…";
                await Task.Run(()=>{
                    var pc=Cloud.Load(selected,false,probe);
                    if(pc!=probe){probe=pc;layers=null;}
                    layers??=new GroundLayers(pc,cancel.Token);
                });
                cancel.Token.ThrowIfCancellationRequested();
                if(layers.Count<2)throw new InvalidDataException("未检测到多片高度分离的连续地面。请使用普通制图。");
                var plan=ChooseBatch(layers.Count);
                if(plan==null)return;
                var output=await Task.Run(()=>layers.Export(probe,selected,progress.Report,cancel.Token,plan));
                (Owner as MainForm)?.BatchSaved(plan);
                await ShowMaps(output.Select(p=>Map.Metadata(p)).ToArray());
                return;
            }
            if(ready==null){
                SliceSettings p=ReadFields();
                status.Text="正在加载制图点云…";
                var cut=await Task.Run(()=>{
                    probe=Cloud.Load(selected,allowHtml&&HtmlExport.IsOriginal(selected),probe);
                    var r=Slicer.Cut(probe,p,progress.Report,cancel.Token);
                    return (r,PreviewImage(r.Map));
                });
                ready=cut.Item1;grid.Set(cut.Item2);
            }
            cancel.Token.ThrowIfCancellationRequested();
            var m=ready.Map;
            detail.Text=$"{m.W:N0} × {m.H:N0} 格    /    {m.Resolution*100:G4} cm    /    原点 ({m.X:F4}, {m.Y:F4}) m";
            stats.Text=ready.Summary;
            if(action==Operation.Preview){
                status.Text=scene.SelectedIndex==0&&layers!=null&&layers.Count>1?
                    $"检测到 {layers.Count} 个候选地层。建议按室外模板分层导出，每层单独生成地图、范围和地形图。普通优化只生成一张图。":
                    "确认预览后生成地图。若已有同一批次，保存前可选择覆盖或另存。";
                return;
            }
            bool? indoor=scene.SelectedIndex==2?false:scene.SelectedIndex!=3&&mode==0?(bool?)true:null;
            using var batch=ChooseBatch(0,action!=Operation.Open);
            if(batch==null)return;
            if(action==Operation.Open){
                var saved=await Task.Run(()=>batch.Generate(ready,selected,probe,single,indoor,progress.Report,cancel.Token));
                (Owner as MainForm)?.BatchSaved(batch);
                Result=saved.input;Optimized=saved.editor;Output=batch.Output[0];
            }else{
                Result=Slicer.SaveInitial(ready,selected,batch.Initial[0],single,indoor);
                Result.Prepared=probe;
                SaveOnly=action==Operation.Save;
            }
            probe=null;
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
