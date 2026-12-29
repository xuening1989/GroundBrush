using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GroundBrush {
public sealed class MainForm : Form {
    internal Editor Ed;
    internal Inputs Files;
    Renderer images;
    Bitmap orbit;
    Analysis A=>Ed.A;
    internal Tool Mode=Tool.Pan;
    readonly List<(RectangleF rect,string caption,Action execute)> buttons=new List<(RectangleF,string,Action)>();
    float D=1;
    int U,V;
    internal Rectangle LeftMap { get; private set; }
    internal Rectangle RightMap { get; private set; }
    internal int View=0;
    internal bool ThreeD;
    bool busy,down,panning,rotating,boxing,dirtyBitmap=true,single,forceWarned;
    Point cursor=new Point(-1,-1),start,last,grab;
    double cx,cy,zoom=1,angle=-.45,pitch=.81,baseX,baseY,baseAngle,basePitch;
    double scale=>Ed==null?1:zoom*Math.Min((LeftMap.Width-10.0)/A.W,(LeftMap.Height-10.0)/A.H);
    public int Diameter=180;
    int Radius=>Diameter==0?0:Math.Min(1500,Math.Max(1,(int)Math.Round(Diameter*.005/A.R)));
    List<Review> clusters;
    int focus=-1;
    bool treeReview;
    string htmlProgress;
    string status="拖入点云生成地图，或打开已有的 PGM。所有计算均在本机完成。";
    static readonly Color Ink=Color.FromArgb(19,43,55), Muted=Color.FromArgb(84,108,119),
        Accent=Color.FromArgb(0,119,102), Mint=Color.FromArgb(217,243,234),
        Line=Color.FromArgb(213,225,227),Paper=Color.FromArgb(242,246,247);
    readonly Dictionary<(float,bool),Font> fonts=new Dictionary<(float,bool),Font>();
    readonly string mapFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"map");
    readonly bool hasMapFolder;
    readonly string[] tools={"平移","智能画笔","点选连通","智能框选","强制擦除","恢复原图","补选道路","排除区域"};
    internal double Zoom=>zoom;
    internal int FocusIndex=>focus;
    public MainForm(string[] args) {
        hasMapFolder=Directory.Exists(mapFolder);
        Text=$"GroundBrush {Program.VersionText}  ·  点云制图与地面涂抹  ·  车身 {Vehicle.ProfileName}";
        AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.CenterScreen;
        DoubleBuffered=true; ResizeRedraw=true; KeyPreview=true; AllowDrop=true;
        BackColor=Paper;
        using(var g=CreateGraphics())D=Math.Max(1,g.DpiX/96f);
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(area.Width,1060),Math.Min(area.Height,640));
        ClientSize=new Size(Math.Min((int)(1440*D),area.Width-32),Math.Min((int)(900*D),area.Height-72));
        DragEnter+=(s,e)=>e.Effect=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
        DragDrop+=(s,e)=>OpenFiles((string[])e.Data.GetData(DataFormats.FileDrop));
        Shown+=(s,e)=>{if(args.Length>0)OpenFiles(args);};
        FormClosing+=(s,e)=>{
            if(htmlProgress!=null&&e.CloseReason==CloseReason.UserClosing){
                status="三维展示尚在写入，请在生成结束后关闭。";e.Cancel=true;Invalidate();return;
            }
            if(!Discard())e.Cancel=true;
        };
        FormClosed+=(s,e)=>{images?.Dispose();orbit?.Dispose();foreach(var f in fonts.Values)f.Dispose();};
        AccessibleName=Text;
    }
    bool Discard()=> Ed==null || !Ed.Dirty || MessageBox.Show(this,"道路范围或地图仍有未保存的修改，要放弃这些修改吗？","地面涂抹",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    void Error(Exception e) {
        status="操作未完成，原文件没有改变。";Invalidate();
        MessageBox.Show(this,e.Message,"GroundBrush",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    void Browse() {
        using(var d=new OpenFileDialog {Title="选择 PGM、制图 PCD，可同时选择 YAML 和密集 PCD",Multiselect=true,
            Filter="地图和点云|*.pgm;*.pcd;*.yaml;*.yml|PGM 地图|*.pgm|PCD 点云|*.pcd"}) {
            if(d.ShowDialog(this)==DialogResult.OK)OpenFiles(d.FileNames);
        }
    }
    string Choose(string title,string filter) {
        using(var d=new OpenFileDialog {Title=title,Filter=filter})
            return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;
    }
    async void NewMap() {
        if(busy||!Discard())return;
        try{await BuildMap(Directory.Exists(mapFolder)?SlicePair.FromFolder(mapFolder):null,single);}
        catch(Exception e){Error(e);}
    }
    async Task BuildMap(string source,bool only) {
        Inputs input;
        bool optimize,withHtml;
        using(var dialog=new SliceForm(source,only,htmlProgress==null)) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            input=dialog.Result;optimize=dialog.Optimize;withHtml=dialog.WithHtml;
            if(dialog.SaveOnly){status="已保存初版 PGM + YAML  ·  "+input.Pgm;Invalidate();return;}
        }
        await OpenInitial(input,optimize,withHtml);
    }
    internal async Task OpenInitial(Inputs input,bool optimize,bool withHtml=false){
        string path;
        try{
            await LoadInput(input);
            if(IsDisposed)return;
            if(!optimize){status="已存初版  ·  "+input.Pgm+"　请检查道路范围。";Invalidate();return;}
            path=A.Map.NextOutput();
            int n=Ed.Auto();
            dirtyBitmap=true;View=0;
            ExportMap(path,n==0?"与初版一致。":$"自动清理 {Ed.Changed:N0} 格。");
            Invalidate();
        }catch(Exception e){throw new IOException("初版已保存至 "+input.Pgm+"。后续操作未完成。"+e.Message,e);}
        if(withHtml)await GenerateHtml(input.Pcd,path,A.Points);
    }
    async void PickHtml() {
        using(var d=new OpenFileDialog {Title="选择融合真彩原始点云，单独生成 HTML",RestoreDirectory=true,
            Filter="原始点云 (*_align.pcd, *_origin.pcd)|*_align.pcd;*_origin.pcd|所有 PCD|*.pcd",InitialDirectory=mapFolder}) {
            if(d.ShowDialog(this)==DialogResult.OK)await GenerateHtml(d.FileName);
        }
    }
    internal async Task GenerateHtml(string source,string map=null,Cloud prepared=null) {
        string prefix=map==null?"":"地图已保存。";
        htmlProgress="正在读取原云";Invalidate();
        IProgress<string> progress=new Progress<string>(msg=>{
            if(!IsDisposed&&htmlProgress!=null){htmlProgress=msg;Invalidate();}
        });
        try {
            string file=await Task.Run(()=>HtmlExport.Save(source,map,progress.Report,prepared));
            status=prefix+"已生成三维展示  ·  "+file;
        }catch(Exception ex){
            status=prefix+"HTML 未生成，可用“生成三维展示”重试。";
            MessageBox.Show(this,status+"\n"+ex.Message,"三维展示",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{htmlProgress=null;Invalidate();}
    }
    internal async void OpenFiles(string[] names) {
        if(busy || names==null || !Discard())return;
        try {
            var p=Inputs.Parse(names);
            if(names.Length==1 && p.Scope!=null && Files!=null) {
                p=new Inputs { Pgm=Files.Pgm, Pcd=Files.Pcd, Yaml=Files.Yaml, Detail=Files.Detail,
                    Single=Files.Single, Custom=Files.Custom, Scope=p.Scope };
            }
            if(p.Pgm==null&&p.Pcd!=null){
                if(p.Detail!=null){
                    var duo=SlicePair.Open(p.Pcd);
                    if(!duo.Both||(!p.Detail.Equals(duo.Dense,StringComparison.OrdinalIgnoreCase)&&!p.Detail.Equals(duo.Loc,StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("请只选一份制图点云，或使用同名的原云与 _loc.pcd。");
                }
                await BuildMap(p.Pcd,single||p.Single);return;
            }
            if(p.Pgm==null) p.Pgm=Choose("选择对应栅格地图","PGM|*.pgm");
            if(p.Pgm==null)return;
            if(p.Pcd==null)p.Pcd=Choose("请选择原制图点云，导出目录同名 PCD 用于定位","PCD|*.pcd");
            if(p.Pcd==null)return;
            if(p.Yaml==null)p.Yaml=Map.Sibling(p.Pgm,".yaml");
            if(p.Yaml==null) {
                var choice=MessageBox.Show(this,"没有同名 YAML。选“是”打开配套 YAML，选“否”手动填写已知的分辨率和原点。","地图参数",MessageBoxButtons.YesNoCancel);
                if(choice==DialogResult.Yes) {p.Yaml=Choose("选择配套元数据","地图参数|*.yaml;*.yml");if(p.Yaml==null)return;}
                else if(choice==DialogResult.No){p.Custom=ManualMetadata();if(p.Custom==null)return;}
                else return;
            }
            if(p.Detail==null)p.Single|=single;
            await LoadInput(p);
        } catch(Exception e){Error(e);}
    }
    string ManualMetadata() {
        using(var dlg=new Form{Text="地图参数 · trinary",ClientSize=new Size(420,260),FormBorderStyle=FormBorderStyle.FixedDialog,
            StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false,Font=new Font("Microsoft YaHei UI",10)}) {
            string[] labels={"分辨率（米 / 格）","原点 X（米）","原点 Y（米）","偏航角（弧度）"};
            var bins=new List<TextBox>();
            for(int i=0;i<4;i++){
                dlg.Controls.Add(new Label{Left=18,Top=16+40*i,Width=180,Text=labels[i]});
                var box=new TextBox{Left=202,Top=14+40*i,Width=186,Text=i==3?"0":""};
                bins.Add(box);dlg.Controls.Add(box);
            }
            dlg.Controls.Add(new Label{Left=18,Top=176,Width=390,Text="黑色占用，阈值 0.65 / 0.25。其他格式请选 YAML。"});
            var ok=new Button{Left=268,Top=211,Width=120,Height=34,Text="使用参数",DialogResult=DialogResult.OK};
            dlg.Controls.Add(ok);dlg.AcceptButton=ok;
            if(dlg.ShowDialog(this)!=DialogResult.OK)return null;
            var z=bins.Select(b=>Map.Number(b.Text)).ToArray();
            return FormattableString.Invariant($"mode: trinary\nresolution: {z[0]:R}\norigin: [{z[1]:R}, {z[2]:R}, {z[3]:R}]\nnegate: 0\noccupied_thresh: 0.65\nfree_thresh: 0.25\n");
        }
    }
    internal async Task LoadInput(Inputs p) {
        busy=true;status="正在读取地图…";Invalidate();
        try {
            IProgress<string> progress=new Progress<string>(text=>{if(!IsDisposed&&busy){status=text+"…";Invalidate();}});
            var result=await Task.Run(()=>{
                var editor=new Editor(p.Analyze(progress.Report));
                return (editor,new Renderer(editor));
            });
            if(IsDisposed){result.Item2.Dispose();return;}
            images?.Dispose(); Ed=result.Item1; images=result.Item2;Files=p;
            ResetCamera(); ClearScan();Mode=Tool.Pan;View=3;ThreeD=false;forceWarned=false;dirtyBitmap=true;
            status=A.Indoor?$"室内 · 可自动清理 {A.AutoCount:N0} 格。分类图橙色需复核，手动编辑不受范围限制。":
                $"共 {A.AutoCount:N0} 个候选格，含 {A.HighCount:N0} 个高处投影。"+
                A.Range.Origin+" · "+Path.GetFileName(A.Range.FileName)+"　请核对浅绿色范围，必要时补选或排除，再清地面。";
        } finally {busy=false;Invalidate();}
    }
    void RoadView(bool on) {
        Mode=Tool.Pan;View=on?3:1;dirtyBitmap=true;ClearScan();
        status=A.Indoor?(on?"室内范围只约束自动清理。可补选或排除区域，强制擦除前请先核实。":"室内手动编辑不限范围。智能画笔保留疑点，确认现场后可用单格强制擦除。"):on?"绿色标出道路，红点是暂保留的占用格。左图俯视按最低点着色，鼠标移到红点可查高度。":"选择智能工具涂抹，或使用自动清地面。";
        Invalidate();
    }
    void SaveRoad() {
        try {
            Ed.SaveRoad();
            status="已保存范围  ·  "+A.Range.FileName;
            Invalidate();
        }catch(Exception e){Error(e);}
    }
    void ResetRoad() {
        int n=Ed.ResetRoad();
        RoadView(true);
        status=n>0?"已恢复本次自动识别范围，可撤销。点击保存范围后才会替换上次手改结果。":"已是本次自动识别范围。";
    }
    void ExportMap(string path,string prefix="") {
        Ed.Save(path);
        string result=Ed.Loc==null?"未匹配到 _loc.pcd，仅保存 PGM + YAML":
            A.Map.SensorPose!=null?"已保存三件套。切图有位姿变换，使用前核对定位坐标系":"已保存 PGM + YAML + 定位 PCD";
        status=prefix+result+"  ·  "+path;
    }
    void SaveMap(bool chooseName=false) {
        try {
            string path=A.Map.NextOutput();
            if(chooseName) {
                Directory.CreateDirectory(Map.OutputFolder);
                using(var picker=new SaveFileDialog{Filter="PGM 地图|*.pgm",DefaultExt="pgm",AddExtension=true,
                    OverwritePrompt=false,RestoreDirectory=true,Title="另存为新地图，同步保存 YAML 和匹配的定位点云",
                    InitialDirectory=Map.OutputFolder,FileName=Path.GetFileName(path)}) {
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    path=Path.ChangeExtension(picker.FileName,".pgm");
                }
            }
            ExportMap(path);
            Invalidate();
        }catch(Exception e){Error(e);}
    }
    void Info() {
        string info=$"制图点云    {Files.Pcd}\n补充点云    {Files.Detail??"未使用"}\n导出定位云    {Ed.Loc??"未匹配，仅保存 PGM 和 YAML"}\n地图    {Files.Pgm}\n参数    {Files.Yaml??"手动输入"}\n道路范围    {A.Range.FileName}（{A.Range.Origin}）\n\n"+
            $"{A.W} × {A.H} 格    {A.R:G6} 米 / 格\nYAML 原点    ({A.Map.X:G9}, {A.Map.Y:G9})\n核对用投影原点    ({A.OriginX:F6}, {A.OriginY:F6})\n"+
            $"原点校准前重合    {A.BeforeHits:N0} / {A.Map.Occupied:N0}\n校准后重合    {A.Hits:N0} / {A.Map.Occupied:N0}\n导出沿用输入 YAML 的坐标和阈值。\n\n"+
            (A.Indoor?"室内模式依据局部地板和周围三维结构识别孤点。自动清理限选定范围，手动工具可跨范围。橙色需复核，红色保留。请确认实际净空后再强制擦除。":
            "自动道路范围根据地势、连通性和可用颜色估计，平坦非道路仍需核对。补选范围不会绕过高度保护。蓝色含地面与超过 3 米的回波，不能区分树冠和雨棚。分类图中橙色需复核，红色保留。")+"\n\n"+
            "滚轮缩放，右键平移，双击标题区复位。左侧三维视图拖动旋转。\nCtrl+O 打开，Ctrl+S 在范围页保存范围，在地图页保存到 output，Ctrl+Shift+S 另存为，Ctrl+Z / Y 撤销与重做。R 切换范围和地图，7 补选，8 排除，1–6 切换地图工具，左右方向键定位残留。";
        MessageBox.Show(this,info,"地图与操作说明",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }
    void SetMode(Tool t) {
        if(t==Tool.Erase && !forceWarned) {
            if(MessageBox.Show(this,"强制擦除会将车辆、墙、台阶和未知格直接涂为空闲。"+
                (A.Indoor?"室内手动擦除可超出道路范围。":"已加载的道路范围限制仍然生效。")+"仅在确认现场后使用。启用吗？",
                "强制擦除",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            forceWarned=true;
        }
        Mode=t;
        if(t==Tool.Include||t==Tool.Exclude)View=3;
        else if(t!=Tool.Pan)View=0;
        dirtyBitmap=true;
        string[] hints={"拖动平移，滚轮缩放，右键随时平移。","沿路面拖动，画笔仅清理相连的候选格。","单击清理相连的候选格，不受笔径限制。","拖动框选，仅清理框内的候选格。","强制擦除已启用，画笔范围内的障碍与未知格都会变为空闲。","刷过的位置恢复到本次打开的原图。","拖动补选道路。补选不会直接清空障碍。","拖动排除绿地、车位等区域，范围内已擦过的格子会恢复。"};
        status=hints[(int)t];Invalidate();
    }
    void ClearScan(){clusters=null;focus=-1;}
    internal void Change(string message) {
        ClearScan(); dirtyBitmap=true;View=0;
        if(Mode==Tool.Include||Mode==Tool.Exclude)Mode=Tool.Pan;
        status=message+$"   当前共改动 {Ed.Changed:N0} 格，含 {Ed.Manual:N0} 格人工覆盖。"; Invalidate();
    }
    internal void Automatic(bool onlyHigh=false) {
        int n=Ed.Auto(onlyHigh);
        Change(onlyHigh?$"已清理 {n:N0} 个高处投影格。":$"已清理 {n:N0} 格。"+
            (A.Indoor?"用残留检查逐组核对室内孤点。":"可点击通行检查核对窄路、障碍与绕行。"));
    }
    void Undo(bool forward=false) {
        Ed.History(forward);
        if(Ed.LastWasScope) {
            if(View!=3)RoadView(true);
            ClearScan();dirtyBitmap=true;status=forward?"已重做道路范围修改。":"已撤销道路范围修改。";Invalidate();
        }else Change(forward?"已重做。":"已撤销。");
    }
    internal void CheckPassage() {
        using(var form=new PassForm(Ed,images.Photo)) {
            form.ShowDialog(this);
            if(form.Target<0)return;
            ClearScan();ThreeD=false;FocusOn(form.Target);
            status="已定位通行复核位置。请核对点云、周围障碍和实际通道后再编辑。";
        }
    }
    void ClearCurrentGroup(){
        var item=clusters[focus];
        if(MessageBox.Show(this,$"只擦除当前标出的 {item.Count} 个占用格。孤点也可能是悬挂物或细小障碍。已确认现场空闲并清理本组吗？",
            "室内孤点复核",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        int changed=Ed.ClearGroup(item);
        Change($"已手动清理 {changed} 格，可按 Ctrl+Z 撤销。");
    }
    internal void Scan(bool tree=false) {
        clusters=Ed.Scan(tree);treeReview=tree;focus=-1;
        if(clusters.Count==0) {status=tree?"没有待核对的高处投影。":"当前未发现符合条件的残留组。";Invalidate();return;}
        Next(1);
    }
    void Next(int delta) {
        if(clusters==null||clusters.Count==0)return;
        focus=(focus+delta+clusters.Count)%clusters.Count;
        var r=clusters[focus];FocusOn(r.Index,r.Cells==null?7:2.6);
        if(r.Cells!=null){
            status=$"室内孤点   {focus+1} / {clusters.Count} 组　·　橙色方框标出 {r.Count} 格。请核对现场，确认后可清理本组。";return;
        }
        status=(treeReview?"高处投影":"残留检查")+$"   {focus+1} / {clusters.Count} 组    ·    {r.Count} 格，{r.Uncertain} 格需人工核对。方向键切换，橙框为定位标记。";
    }
    internal void FocusOn(int k,double width=7){
        cx=k%A.W+.5;cy=k/A.W+.5;
        zoom=1;zoom=Math.Max(1,Math.Min(100,Math.Min(LeftMap.Width,LeftMap.Height)*A.R/(width*scale)));
        View=1;Mode=Tool.Pan;dirtyBitmap=true;ResetOrbit();Invalidate();
    }
    void ResetOrbit(){orbit?.Dispose();orbit=null;}
    internal void ResetCamera(){zoom=1;cx=A.W*.5;cy=A.H*.5;angle=-.45;pitch=.81;ResetOrbit();Invalidate();}
    void ZoomBy(double f,Point pos) {
        var rect=LeftMap.Contains(pos)?LeftMap:RightMap;
        double z=Math.Max(1,Math.Min(180,zoom*f));
        if(rect.Contains(pos)&&(!ThreeD||rect==RightMap)){
            cx+=(pos.X-rect.X-rect.Width*.5)/scale*(1-zoom/z);
            cy+=(pos.Y-rect.Y-rect.Height*.5)/scale*(1-zoom/z);
        }
        zoom=z;
        if(z==1)ResetCamera();
        else {Bound();ResetOrbit();Invalidate();}
    }
    void Bound(){cx=Math.Max(0,Math.Min(A.W,cx));cy=Math.Max(0,Math.Min(A.H,cy));}
    Point Hit(Point p) {
        var r=LeftMap.Contains(p)?LeftMap:RightMap;
        return new Point((int)Math.Floor(cx+(p.X-r.X-r.Width*.5)/scale),(int)Math.Floor(cy+(p.Y-r.Y-r.Height*.5)/scale));
    }
    PointF ScreenPt(Point p, Rectangle r)=>new PointF((float)(r.X+r.Width*.5+(p.X+.5-cx)*scale),(float)(r.Y+r.Height*.5+(p.Y+.5-cy)*scale));
    void SizeBrush(int n){Diameter=Math.Max(0,Math.Min(2000,Diameter+n));Invalidate();}
    Point Logical(Point p)=>new Point((int)Math.Floor(p.X/D),(int)Math.Floor(p.Y/D));
    bool Has(Point p)=>RightMap.Contains(p)||LeftMap.Contains(p);
    protected override void OnResize(EventArgs e) {base.OnResize(e);ResetOrbit();}
    protected override void OnMouseWheel(MouseEventArgs e) {
        base.OnMouseWheel(e); if(busy||down||Ed==null)return;
        if(ModifierKeys==Keys.Control)SizeBrush(Math.Sign(e.Delta)*10);
        else if(Has(Logical(e.Location)))ZoomBy(Math.Pow(1.24,e.Delta/120.0),Logical(e.Location));
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e); if(busy||down)return;
        cursor=Logical(e.Location);Focus();
        if(e.Button==MouseButtons.Left)foreach(var btn in buttons) {
            if(btn.rect.Contains(cursor)){btn.execute();Invalidate();return;}
        }
        if(Ed==null||!Has(cursor))return;
        if(View==2 && Mode!=Tool.Pan && e.Button==MouseButtons.Left && !(ThreeD&&LeftMap.Contains(cursor))){
            status="当前正在查看原图，请切换到编辑图或分类图后再涂抹。";Invalidate();return;
        }
        down=true;Capture=true;grab=cursor;
        start=last=Hit(grab);baseX=cx;baseY=cy;baseAngle=angle;basePitch=pitch;
        rotating=ThreeD&&LeftMap.Contains(grab)&&e.Button==MouseButtons.Left;
        panning=!rotating&&(e.Button!=MouseButtons.Left || Mode==Tool.Pan);
        boxing=!panning&&!rotating&&Mode==Tool.Box;
        if(!panning&&!rotating&&!boxing){Ed.Stroke(start,start,Mode,Radius);dirtyBitmap=true;}
        if(!rotating&&!panning)ClearScan();
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(busy)return;
        cursor=Logical(e.Location);
        Cursor=buttons.Any(x=>x.rect.Contains(cursor))?Cursors.Hand:
            Ed==null||!Has(cursor)?Cursors.Default:Mode==Tool.Pan||panning?Cursors.SizeAll:Cursors.Cross;
        if(down) {
            if(rotating){angle=baseAngle+(cursor.X-grab.X)*.009;pitch=Math.Max(.06,Math.Min(1.57,basePitch+(cursor.Y-grab.Y)*.008));ResetOrbit();}
            else if(panning){cx=baseX-(cursor.X-grab.X)/scale;cy=baseY-(cursor.Y-grab.Y)/scale;Bound();ResetOrbit();}
            else if((RightMap.Contains(grab)?RightMap:LeftMap).Contains(cursor)){
                var now=Hit(cursor);
                if(!boxing&&Mode!=Tool.Flood&&last!=now){Ed.Stroke(last,now,Mode,Radius);dirtyBitmap=true;}
                last=now;
            }
        }
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);if(!down)return;
        cursor=Logical(e.Location);
        if(rotating||panning)ResetOrbit();
        else {
            if((RightMap.Contains(grab)?RightMap:LeftMap).Contains(cursor)){
                var pos=Hit(cursor);
                if(!boxing&&Mode!=Tool.Flood&&pos!=last)Ed.Stroke(last,pos,Mode,Radius);
                last=pos;
            }
            if(boxing)Ed.Box(start,last);
            int n=Ed.Commit();
            if(View==3){
                dirtyBitmap=true;
                status=$"{tools[(int)Mode]}  ·  道路范围 {A.RoadCells:N0} 格，清理候选 {A.AutoCount:N0} 格，含高处投影 {A.HighCount:N0} 格。";
            }else if(n==0&&A.Indoor&&(Mode==Tool.Smart||Mode==Tool.Flood||Mode==Tool.Box)){
                Change("未找到可安全擦除的格。请用残留检查复核，确认后可手动清理。");
            }else Change($"{tools[(int)Mode]}处理 {n:N0} 格。");
        }
        down=panning=rotating=boxing=false;Capture=false;Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(down&&!Capture){down=panning=rotating=boxing=false;Ed.Commit();dirtyBitmap=true;Invalidate();}
    }
    protected override void OnDoubleClick(EventArgs e) {base.OnDoubleClick(e);if(Ed!=null&&!busy&&!down&&cursor.Y<55)ResetCamera();}
    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);if(busy||down)return;
        if(e.Control&&e.KeyCode==Keys.O){Browse();return;}
        if(Ed==null)return;
        if(e.Control&&e.KeyCode==Keys.S) {
            if(View==3&&!e.Shift)SaveRoad();else SaveMap(e.Shift);
        }
        else if(e.Control&&e.KeyCode==Keys.Z&&Ed.CanUndo)Undo();
        else if(e.Control&&e.KeyCode==Keys.Y&&Ed.CanRedo)Undo(true);
        else if(e.KeyCode==Keys.R)RoadView(View!=3);
        else if(e.KeyCode==Keys.F8)CheckPassage();
        else if(e.KeyCode==Keys.D7||e.KeyCode==Keys.D8)SetMode(e.KeyCode==Keys.D7?Tool.Include:Tool.Exclude);
        else if(e.KeyCode>=Keys.D1&&e.KeyCode<=Keys.D6)SetMode((Tool)(e.KeyCode-Keys.D1));
        else if(e.KeyCode==Keys.Right)Next(1);
        else if(e.KeyCode==Keys.Left)Next(-1);
        else if(e.KeyCode==Keys.Escape)SetMode(Tool.Pan);
        else if(e.KeyCode==Keys.Home)ResetCamera();
    }

    Font Face(float size,bool bold) {
        var key=(size,bold);
        if(!fonts.ContainsKey(key))fonts[key]=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        return fonts[key];
    }
    void LabelAt(Graphics g,string text,float x,float y,float w,float h,float size,Color color,bool bold=false,int align=0) {
        if(w<2)return;
        using(var b=new SolidBrush(color))
        using(var sf=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=(StringAlignment)align,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            g.DrawString(text,Face(size,bold),b,new RectangleF(x,y,w,h),sf);
    }
    void Rect(Graphics g,Color color,float x,float y,float width,float height) {
        using(var b=new SolidBrush(color))g.FillRectangle(b,x,y,width,height);
    }
    void Round(Graphics g,Color color,RectangleF r,int rad=7,Color border=default(Color)) {
        int d=2*rad;
        using(var path=new GraphicsPath()){
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            using(var b=new SolidBrush(color))g.FillPath(b,path);
            if(!border.IsEmpty)using(var p=new Pen(border))g.DrawPath(p,path);
        }
    }
    void Btn(Graphics g,string name,int x,int y,int width,Action run,bool active=false,bool ok=true,int style=0,int height=32) {
        RectangleF rect=new RectangleF(x,y,width,height);
        bool hover=rect.Contains(cursor)&&ok&&!busy;
        Color bg=active?Mint:Color.White,fg=active?Accent:Ink,edge=active?Mint:Line;
        if(style==1){bg=Accent;fg=Color.White;edge=Accent;}
        if(style==2){bg=Color.FromArgb(42,68,79);fg=Color.White;edge=bg;}
        if(style==3){fg=Renderer.Red;if(active)edge=bg=Color.FromArgb(255,226,219);}
        if(!ok){fg=Color.FromArgb(139,157,166);edge=bg=Paper;}
        if(hover){edge=Color.FromArgb(13,177,149);if(style==0)bg=Mint;}
        Round(g,bg,rect,6,edge);
        LabelAt(g,name,x+1,y,width-2,height,13,fg,active||style==1,1);
        if(ok&&!busy)buttons.Add((rect,name,run));
    }
    internal Point ButtonCenter(string name) {
        var r=buttons.First(b=>b.caption==name).rect;
        return new Point((int)((r.X+r.Width*.5)*D),(int)((r.Y+r.Height*.5)*D));
    }
    void Dot(Graphics g,Color c,int x,int y,string caption,int w) {
        Rect(g,c,x,y+8,10,10);LabelAt(g,caption,x+16,y,w-16,25,12,Muted);
    }
    void Header(Graphics g) {
        bool open=Ed!=null;
        Rect(g,Ink,0,0,U,60);
        Round(g,Color.FromArgb(35,192,157),new RectangleF(20,13,34,34),8);
        using(var pen=new Pen(Color.White,2.4f)){
            for(int i=0;i<3;i++)g.DrawLines(pen,new[]{new Point(26,27+i*6),new Point(37,21+i*6),new Point(48,27+i*6)});
        }
        LabelAt(g,"GroundBrush",64,0,158,60,20,Color.White,true);
        bool compact=U<1190;
        if(!compact||!open)LabelAt(g,Program.VersionText+" 离线版",216,1,102,60,14,Color.FromArgb(155,215,207));
        string file=open?Path.GetFileName(Files.Pgm)+(Ed.ScopeDirty?"  • 范围未保存":"")+(Ed.MapDirty?"  • 地图未保存":""):"离线地图编辑器";
        int fileStart=compact?214:320;
        if(open||!compact)LabelAt(g,file,fileStart,0,U-716-fileStart,60,14,Color.White,false,1);
        Btn(g,htmlProgress==null?"生成三维展示":"生成 HTML 中",U-701,13,118,PickHtml,false,htmlProgress==null,2,34);
        Btn(g,"PCD 制图",U-573,13,92,NewMap,false,true,1,34);
        Btn(g,"打开文件",U-471,13,90,Browse,false,true,2,34);
        Btn(g,open?"地图信息":"操作说明",U-371,13,90,()=>{
            if(open)Info();else MessageBox.Show(this,"选择“生成三维展示”可将原版 align 或 origin 点云导出到 html。通过“PCD 制图”可同步生成展示，也可导入切割 YAML。已有 PGM 时，把配套文件放入 map 后打开。首次打开会自动创建道路范围。核对或涂改范围，选择自动清地面，保存时会将 PGM、YAML 和匹配的定位点云放入 output。","操作说明");
        },false,true,2,34);
        Btn(g,"另存为…",U-271,13,86,()=>SaveMap(true),false,open,2,34);
        Btn(g,open&&Ed.Loc!=null?"保存地图三件套":"保存 PGM + YAML",U-175,13,155,()=>SaveMap(),false,open,1,34);
        Rect(g,Color.White,0,60,U,105);
        int x=20;
        void Command(string text,int width,Action f,bool ok,int style=0,bool active=false) {
            Btn(g,text,x,72,width,f,active,ok,style,34);x+=width+8;
        }
        Command(open&&A.Indoor?"室内自动清理":"自动清地面",111,()=>Automatic(),open,1);
        Command("通行检查",90,CheckPassage,open);
        Command("残留检查",90,()=>Scan(),open);
        Command("仅清高处投影",110,()=>Automatic(true),open&&Ed.High);
        if(open&&A.Indoor)Command("清理本组",90,ClearCurrentGroup,focus>=0&&View!=2,3);
        else Command("树冠复核",90,()=>Scan(true),open);
        bool any=clusters!=null&&clusters.Count>0;
        Command("上一处",70,()=>Next(-1),any);Command("下一处",70,()=>Next(1),any);
        x+=10;
        Command("撤销",62,()=>Undo(),open&&Ed.CanUndo);Command("重做",62,()=>Undo(true),open&&Ed.CanRedo);
        if(open){
            if(U-x>=335)LabelAt(g,$"已编辑 {Ed.Changed:N0} 格",x+2,72,U-x-230,34,14,Accent,true,2);
            Btn(g,Ed.High?"✓  含高处投影 > 3 m":"不清高处投影",U-218,72,198,()=>{
                Ed.High=!Ed.High;ClearScan();status="开关仅影响之后的清理操作。已经擦过的格子可撤销或用恢复画笔还原。";
            },Ed.High,true,0,34);
        } else {
            int width=Math.Min(251,U-x-20);
            Btn(g,single?"仅用所选制图 PCD":"✓  自动匹配同源密集点云",U-20-width,72,width,()=>single=!single,!single,true,0,34);
        }
        x=20;
        bool range=open&&View==3;
        int tab=U>=1180?94:80;
        Btn(g,"道路范围",x,119,tab,()=>RoadView(true),range,open);x+=tab+4;
        Btn(g,"地图编辑",x,119,tab,()=>RoadView(false),open&&!range,open);x+=tab+15;
        Rect(g,Line,x-8,123,1,24);
        foreach(int i in range?new[]{0,6,7}:new[]{0,1,2,3,4,5}){
            int j=i,w=i==0?54:U>=1180?86:74;
            Btn(g,tools[i],x,119,w,()=>SetMode((Tool)j),Mode==(Tool)i,open,j==4||j==7?3:0);
            x+=w+5;
        }
        if(range){
            int bw=U>=1180?100:91;
            Btn(g,"恢复自动",x,119,bw,ResetRoad,false,true);x+=bw+5;
            Btn(g,"保存范围",x,119,bw,SaveRoad,false,true,1);x+=bw+5;
        }
        x+=8;
        LabelAt(g,"笔径",x,119,40,32,13,Muted);
        Btn(g,"−",x+42,119,33,()=>SizeBrush(-10),false,open);
        LabelAt(g,Diameter==0?"单格":$"{Diameter/100.0:0.00} m",x+76,119,82,32,14,Ink,true,1);
        Btn(g,"＋",x+159,119,33,()=>SizeBrush(10),false,open);
        Btn(g,"缩小",U-254,119,58,()=>ZoomBy(.75,Point.Empty),false,open);
        LabelAt(g,$"{zoom:F1}×",U-194,119,62,32,13,Ink,true,1);
        Btn(g,"放大",U-130,119,55,()=>ZoomBy(1.35,Point.Empty),false,open);
        Btn(g,"全图",U-70,119,50,()=>ResetCamera(),false,open);
        Rect(g,Line,0,164,U,1);
    }
    void Empty(Graphics g) {
        int x=U/2,y=(V+134)/2;
        Round(g,Color.White,new RectangleF(40,192,U-80,V-263),14,Line);
        using(var p=new Pen(Accent,2.8f)) {
            for(int i=0;i<3;i++)g.DrawLines(p,new[]{new Point(x-33,y-80+i*11),new Point(x,y-97+i*11),new Point(x+33,y-80+i*11),new Point(x,y-63+i*11),new Point(x-33,y-80+i*11)});
        }
        LabelAt(g,"拖入点云制图，或打开已有地图",0,y-27,U,45,25,Ink,true,1);
        LabelAt(g,"自动推荐室内外参数   ·   支持原始点云与 _loc 配对   ·   可直接导入切割 YAML",0,y+22,U,29,14,Muted,false,1);
        int start=x-(hasMapFolder?279:184);
        Btn(g,"从 PCD 制图",start,y+65,176,NewMap,false,true,1,42);
        Btn(g,"选择地图文件",start+190,y+65,176,Browse,false,true,0,42);
        if(hasMapFolder)Btn(g,"打开 map 中的地图",start+380,y+65,176,()=>OpenFiles(new[]{mapFolder}),false,true,0,42);
        if(V-122>y+112)LabelAt(g,"初版存入 map   /   范围存入 roi   /   优化结果存入 output   /   三维展示存入 html",0,V-122,U,31,13,Muted,false,1);
    }

    void PanelHead(Graphics g,Rectangle r,bool left) {
        Round(g,Color.White,new RectangleF(r.X-1,178,r.Width+2,r.Bottom-176),8,Line);
        LabelAt(g,left?"点云":View==3?"道路范围":"占据栅格",r.X+13,180,left?55:85,43,15,Ink,true);
        if(left){
            LabelAt(g,(A.Indoor?"室内":A.Detail!=null?"双点云":A.Sparse?"稀疏点云":"实测点云")+(" · "+(Ed.ScopeDirty?"范围未保存":A.Range.Origin)),r.X+70,180,r.Width-254,43,12,Accent,true);
            Btn(g,"俯视",r.Right-176,186,70,()=>{ThreeD=false;ResetOrbit();},!ThreeD,true,0,29);
            Btn(g,"三维旋转",r.Right-100,186,88,()=>{ThreeD=true;ResetOrbit();status="左图拖动旋转，右键平移，滚轮缩放。请在右图编辑。";},ThreeD,true,0,29);
        } else if(View==3) {
            LabelAt(g,$"{A.RoadCells:N0} 格　·　{A.RoadCells*A.R*A.R:N1} m²",r.X+96,180,r.Width-302,43,13,Accent,true);
            LabelAt(g,Ed.Changed>0?$"范围内仍占用 {images.Remaining:N0} 格":$"可清 {A.AutoCount:N0}　高处 {A.HighCount:N0}",r.Right-206,180,194,43,12,Ink,false,2);
        } else {
            LabelAt(g,$"{A.W} × {A.H}   /   {A.R*100:G4} cm",r.X+100,180,r.Width-342,43,12,Muted);
            for(int i=0;i<3;i++) {
                int mode=i;
                Btn(g,new[]{"编辑图","分类","原图"}[i],r.Right-225+i*72,186,66,()=>{View=mode;dirtyBitmap=true;},View==mode,true,0,29);
            }
        }
    }
    void PaintMap(Graphics g,Rectangle r,bool left) {
        var state=g.Save();g.SetClip(r);
        Rect(g,left?Color.FromArgb(232,238,239):Color.White,r.X,r.Y,r.Width,r.Height);
        if(left&&ThreeD) {
            if(orbit==null)orbit=images.Orbit(r.Width,r.Height,cx,cy,scale,angle,pitch,rotating||panning);
            g.DrawImage(orbit,r);
            g.Restore(state);return;
        }
        var bitmap=left?images.Photo:View==0?images.Output:View==2?images.Original:images.Overlay;
        double z=scale;
        float ox=(float)(r.X+r.Width*.5-cx*z),oy=(float)(r.Y+r.Height*.5-cy*z);
        g.InterpolationMode=z*D>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(bitmap,new RectangleF(ox,oy,(float)(z*A.W),(float)(z*A.H)));
        if(focus>=0 && (!A.Indoor||View!=2)) {
            var item=clusters[focus];
            using(var p=new Pen(Color.FromArgb(241,99,31),2)){
                void Frame(int k,float size){
                    var pos=ScreenPt(new Point(k%A.W,k/A.W),r);
                    g.DrawRectangle(p,pos.X-size/2,pos.Y-size/2,size,size);
                }
                if(item.Cells==null)Frame(item.Index,34);
                else foreach(int k in item.Cells)Frame(k,(float)Math.Max(4,z));
            }
        }
        if(Has(cursor)&&!(ThreeD&&LeftMap.Contains(cursor))&&!panning&&!rotating) {
            PointF pos=ScreenPt(Hit(cursor),r);
            using(var p=new Pen(Mode==Tool.Erase||Mode==Tool.Exclude?Renderer.Red:Accent,1.7f)) {
                if(boxing) {
                    PointF a=ScreenPt(start,r),b=ScreenPt(last,r);
                    g.DrawRectangle(p,Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y));
                } else {
                    bool brush=Mode==Tool.Smart||Mode==Tool.Erase||Mode==Tool.Restore||Mode==Tool.Include||Mode==Tool.Exclude;
                    if(brush&&Diameter==0){
                        float cell=(float)z;
                        g.DrawRectangle(p,pos.X-cell/2,pos.Y-cell/2,cell,cell);
                    }else{
                        float radius=brush?(float)Math.Max(3,Radius*z):7;
                        g.DrawEllipse(p,pos.X-radius,pos.Y-radius,2*radius,2*radius);
                    }
                    g.DrawLine(p,pos.X-4,pos.Y,pos.X+4,pos.Y);g.DrawLine(p,pos.X,pos.Y-4,pos.X,pos.Y+4);
                }
            }
        }
        g.Restore(state);
    }
    void Footer(Graphics g) {
        int y=LeftMap.Bottom+10;
        if(View==3) {
            Dot(g,Color.FromArgb(139,220,194),20,y,"道路范围",96);
            Dot(g,Renderer.Green,116,y,A.Indoor?"可清格":"可清地面",96);
            Dot(g,Renderer.Blue,212,y,"高处投影",94);
            Dot(g,Renderer.Red,306,y,"暂保留",80);
            Dot(g,Color.FromArgb(101,130,223),386,y,"手动补选",98);
            Dot(g,Color.FromArgb(233,148,99),484,y,"手动排除",98);
        }else{
        Dot(g,Renderer.Green,20,y,A.Indoor?"可清":"地面",72);
        Dot(g,Renderer.Blue,90,y,"高处投影",100);
        Dot(g,Renderer.Amber,190,y,"需复核",86);
        Dot(g,Renderer.Red,276,y,"保留",75);
        Dot(g,Color.FromArgb(182,155,236),351,y,"人工擦除",106);
        LabelAt(g,"分类图中已擦区域用浅色显示",456,y,203,25,12,Muted);
        }
        LabelAt(g,A.Summary,665,y,U-684,25,12,Muted,false,2);
        y+=28;
        string hover=ThreeD?"三维图拖动旋转 · 右键平移":"滚轮缩放 · 右键平移 · Ctrl + 滚轮调整笔径";
        if(Has(cursor)&&!(ThreeD&&LeftMap.Contains(cursor))){
            Point p=Hit(cursor);
            if(p.X>=0&&p.X<A.W&&p.Y>=0&&p.Y<A.H){
                int k=p.Y*A.W+p.X;
                string name=!A.InEditArea(k)?"道路范围外":Ed.Pixels[k]!=A.Map.Pixels[k]?"已擦除":
                    A.Class[k]==Kind.Isolated?"室内孤点":
                    A.Class[k]==Kind.Solid?"保留":A.Class[k]==Kind.Check?"需复核":A.Class[k]==Kind.High?"高处投影":
                    A.Class[k]==Kind.Ground?"地面":A.Map.IsFree(Ed.Pixels[k])?"原始空闲":"未知";
                if(A.Indoor&&A.Allowed[k]==0)name+=" · 仅手动";
                hover=$"列 {p.X}   行 {p.Y}    {name}";
                if(Analysis.Finite(A.Bottom[k])&&Analysis.Finite(A.Floor[k]))
                    hover+=$"   相对高度 {(A.Bottom[k]-A.Floor[k])*100:F1} ～ {(A.Top[k]-A.Floor[k])*100:F1} cm";
            }
        }
        LabelAt(g,hover,19,y,U/2-21,24,12,Ink);
        LabelAt(g,Path.GetFileName(Files.Pcd)+(Files.Detail!=null?"   +   "+Path.GetFileName(Files.Detail):""),U/2,y,U/2-19,24,12,Muted,false,2);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.Clear(Paper);
        D=Math.Max(.75f,Math.Min(g.DpiX/96,Math.Min(ClientSize.Width/1080f,ClientSize.Height/650f)));
        U=(int)(ClientSize.Width/D);V=(int)(ClientSize.Height/D);
        g.ScaleTransform(D,D);
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
        buttons.Clear();
        Header(g);
        if(Ed==null)Empty(g);
        else {
            int w=(U-56)/2,h=V-224-101;
            if(h>10&&w>10) {
                LeftMap=new Rectangle(19,223,w,h);RightMap=new Rectangle(35+w,223,w,h);
                if(dirtyBitmap&&View!=2){if(View==3)images.RefreshRoad();else images.Refresh(View==1);dirtyBitmap=false;}
                PanelHead(g,LeftMap,true);PanelHead(g,RightMap,false);
                PaintMap(g,LeftMap,true);PaintMap(g,RightMap,false);Footer(g);
            }
        }
        Rect(g,Mode==Tool.Erase?Color.MistyRose:Mint,0,V-35,U,35);
        LabelAt(g,htmlProgress==null?status:"HTML · "+htmlProgress+"　"+status,18,V-35,U-38,35,13,Mode==Tool.Erase?Renderer.Red:Accent,true);
        if(busy){
            Rect(g,Color.FromArgb(85,7,30,40),0,0,U,V);
            Round(g,Color.White,new RectangleF(U/2-218,V/2-49,436,98),12);
            LabelAt(g,status,U/2-208,V/2-32,416,64,18,Ink,true,1);
        }
    }
}
}
