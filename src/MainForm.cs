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
    enum CloudView { Top, Terrain, Orbit }
    CloudView cloudView;
    bool ThreeD=>cloudView==CloudView.Orbit;
    bool busy,down,panning,rotating,boxing,dirtyBitmap=true,single,forceWarned;
    Point cursor=new Point(-1,-1),start,last,grab;
    double cx,cy,zoom=1,angle=-.45,pitch=.81,baseX,baseY,baseAngle,basePitch;
    double scale=>Ed==null?1:zoom*Math.Min((LeftMap.Width-10.0)/A.W,(LeftMap.Height-10.0)/A.H);
    public int Diameter=180;
    int Radius=>Diameter==0?0:Math.Min(1500,Math.Max(1,(int)Math.Round(Diameter*.005/A.R)));
    List<Review> clusters;
    int focus=-1;
    bool treeReview;
    bool more;
    int ExtraHeight=>more?46:0;
    string htmlProgress;
    string status="拖入点云生成地图，或打开已有的 PGM。所有计算均在本机完成。";
    static readonly Color Ink=Color.FromArgb(19,43,55), Muted=Color.FromArgb(84,108,119),
        Accent=Color.FromArgb(0,119,102), Mint=Color.FromArgb(217,243,234),
        Line=Color.FromArgb(213,225,227),Paper=Color.FromArgb(242,246,247);
    readonly Dictionary<(float,bool),Font> fonts=new Dictionary<(float,bool),Font>();
    readonly string mapFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"map");
    readonly bool hasMapFolder;
    readonly string[] tools={"平移","智能画笔","点选连通","智能框选","强制擦除","恢复原图","补选道路","排除区域","框选残点"};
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
        if(busy)return;
        try{await BuildMap(Directory.Exists(mapFolder)?SlicePair.FromFolder(mapFolder):null,single);}
        catch(Exception e){Error(e);}
    }
    async void SavedMaps() {
        if(busy)return;
        try{await BuildMap(Ed!=null&&A.Map.Layer>0?Files.Pcd:null,single,true);}
        catch(Exception e){Error(e);}
    }
    async Task BuildMap(string source,bool only,bool saved=false) {
        Inputs input;
        Editor optimized;
        string output;
        bool withHtml;
        using(var dialog=new SliceForm(source,only,htmlProgress==null,saved,saved?Files?.Pgm:null)) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            input=dialog.Result;optimized=dialog.Optimized;output=dialog.Output;withHtml=dialog.WithHtml;
            if(dialog.SaveOnly){status="已保存初版 PGM + YAML  ·  "+input.Pgm;Invalidate();return;}
        }
        if(input.SavedMap){
            if(string.Equals(input.Pgm,Files?.Pgm,StringComparison.OrdinalIgnoreCase))return;
            if(input.Pcd==null)input.Pcd=Choose("选择这张地图的原始制图点云","PCD|*.pcd");
            if(input.Pcd==null||!Discard())return;
            await LoadInput(input);
            return;
        }
        if(!Discard())return;
        await LoadInput(input,optimized);
        if(IsDisposed)return;
        if(optimized==null)status="已存初版  ·  "+input.Pgm+"　请检查道路范围。";
        else ShowSaved(output,Ed.Changed==0?"与初版一致。":$"自动清理 {Ed.Changed:N0} 格。");
        Invalidate();
        if(withHtml)await GenerateHtml(input.Pcd,output,A.Points);
    }
    // 覆盖同一批后，即使选层窗口直接关闭，也不能用旧编辑器继续保存。
    internal void BatchSaved(MapBatch batch){
        if(!batch.Replace||!batch.Includes(Files?.Pgm))return;
        images?.Dispose();images=null;ResetOrbit();ClearScan();
        Ed=null;Files=null;Mode=Tool.Pan;status="地图已更新。可从「已生成地图」打开新结果。";
        Invalidate();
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
        if(busy || names==null)return;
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
            if(Discard())await LoadInput(p);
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
    internal async Task LoadInput(Inputs p,Editor prepared=null) {
        busy=true;status="正在读取地图…";Invalidate();
        try {
            IProgress<string> progress=new Progress<string>(text=>{if(!IsDisposed&&busy){status=text+"…";Invalidate();}});
            var result=await Task.Run(()=>{
                var editor=prepared??new Editor(p.Analyze(progress.Report));
                return (editor,new Renderer(editor));
            });
            if(IsDisposed){result.Item2.Dispose();return;}
            images?.Dispose(); Ed=result.Item1; images=result.Item2;Files=p;
            ResetCamera(); ClearScan();Mode=Tool.Pan;View=p.SavedMap||prepared!=null?0:3;cloudView=CloudView.Top;forceWarned=false;dirtyBitmap=true;
            status=A.Indoor?$"室内 · 可自动清理 {A.AutoCount:N0} 格。分类图橙色需复核，手动编辑不受范围限制。":
                $"共 {A.AutoCount:N0} 个候选格，含 {A.HighCount:N0} 个高处投影。"+
                A.Range.Origin+" · "+Path.GetFileName(A.Range.FileName)+"　请核对浅绿色范围，必要时补选或排除，再清地面。";
            if(p.SavedMap)status=A.Map.Layer>0?$"已打开 L{A.Map.Layer:D2}。点「返回选层」查看其他层。":"已打开已有地图。可直接检查通行或编辑。";
        } finally {busy=false;Invalidate();}
    }
    void RoadView(bool on) {
        Mode=Tool.Pan;View=on?3:1;dirtyBitmap=true;ClearScan();
        status=A.Indoor?(on?"室内范围只约束自动清理。可补选或排除区域，强制擦除前请先核实。":"室内手动编辑不限范围。智能画笔保留疑点，确认现场后可用单格强制擦除。"):on?"绿色标出道路，红点是暂保留的占用格。左图俯视按最低点着色，鼠标移到红点可查高度。":"智能工具限道路范围。确认路面后用框选残点批量复核，强制擦除和恢复原图可跨范围。";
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
    void ShowSaved(string path,string prefix="") {
        string result=Ed.Loc==null?"未匹配到 _loc.pcd，仅保存 PGM + YAML":
            A.Map.SensorPose!=null?"已保存三件套。切图有位姿变换，使用前核对定位坐标系":"已保存 PGM + YAML + 定位 PCD";
        status=prefix+result+"  ·  地形图已存入 terrain  ·  "+path;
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
            Ed.Save(path,images.Terrain);
            ShowSaved(path);
            Invalidate();
        }catch(Exception e){Error(e);}
    }
    void Info() {
        string info=$"制图点云    {Files.Pcd}\n补充点云    {Files.Detail??"未使用"}\n导出定位云    {Ed.Loc??"未匹配，仅保存 PGM 和 YAML"}\n地图    {Files.Pgm}\n参数    {Files.Yaml??"手动输入"}\n道路范围    {A.Range.FileName}（{A.Range.Origin}）\n\n"+
            $"{A.W} × {A.H} 格    {A.R:G6} 米 / 格\nYAML 原点    ({A.Map.X:G9}, {A.Map.Y:G9})\n核对用投影原点    ({A.OriginX:F6}, {A.OriginY:F6})\n"+
            $"原点校准前重合    {A.BeforeHits:N0} / {A.Map.Occupied:N0}\n校准后重合    {A.Hits:N0} / {A.Map.Occupied:N0}\n导出沿用输入 YAML 的坐标和阈值。\n\n"+
            (A.Indoor?"室内模式依据局部地板和周围三维结构识别孤点。自动清理限选定范围，手动工具可跨范围。橙色需复核，红色保留。请确认实际净空后再强制擦除。":
            "自动道路范围根据地势、连通性和可用颜色估计，平坦非道路仍需核对。补选范围不会绕过高度保护。蓝色含地面与超过 3 米的回波，不能区分树冠和雨棚。分类图中橙色需复核，红色保留。")+"\n\n"+
            "强制擦除和恢复原图可跨道路范围。按 9 框选已核实的路面，检查橙框后点清理选中，Esc 取消。\n"+
            "滚轮缩放，右键平移，双击标题区复位。左侧三维视图拖动旋转。\nCtrl+O 打开，Ctrl+S 在范围页保存范围，在地图页保存到 output，Ctrl+Shift+S 另存为，Ctrl+Z / Y 撤销与重做。R 切换范围和地图，7 补选，8 排除，1–6 切换地图工具，左右方向键定位残留。";
        MessageBox.Show(this,info,"地图与操作说明",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }
    void SetMode(Tool t) {
        if(t==Tool.Erase && !forceWarned) {
            if(MessageBox.Show(this,"强制擦除可在全图使用，包括道路范围外和手动排除区。车辆、墙、台阶和未知格都会被涂为空闲。确认现场空闲后启用吗？",
                "强制擦除",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            forceWarned=true;
        }
        if(Mode==Tool.ResidualBox||t==Tool.ResidualBox)ClearScan();
        if(t==Tool.Smart||t==Tool.Flood||t==Tool.Box||t==Tool.Include||t==Tool.Exclude)more=true;
        Mode=t;
        if(t==Tool.Include||t==Tool.Exclude)View=3;
        else if(t!=Tool.Pan)View=0;
        dirtyBitmap=true;
        string[] hints={"拖动平移，滚轮缩放，右键随时平移。","沿路面拖动，画笔仅清理相连的候选格。","单击清理相连的候选格，不受笔径限制。","拖动框选，仅清理框内的候选格。","全图强制擦除已启用，画笔内的障碍与未知格都会变为空闲。","可跨道路范围，刷过的位置恢复到本次打开的原图。","拖动补选道路。补选不会直接清空障碍。","拖动排除绿地、车位等区域，范围内已擦过的格子会恢复。","拖框圈住已确认的路面，自动标出散点。核对橙框后点清理选中，Esc 取消。"};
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
            ClearScan();cloudView=CloudView.Top;FocusOn(form.Target);
            status="已定位通行复核位置。请核对点云、周围障碍和实际通道后再编辑。";
        }
    }
    void ClearCurrentGroup(){
        if(focus<0||View==2)return;
        var item=clusters[focus];
        if(Mode!=Tool.ResidualBox&&MessageBox.Show(this,$"只擦除当前标出的 {item.Count} 个占用格。孤点也可能是悬挂物或细小障碍。已确认现场空闲并清理本组吗？",
            "室内孤点复核",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        int changed=Ed.ClearGroup(item);
        Change($"已手动清理 {changed} 格，可按 Ctrl+Z 撤销。");
    }
    void PreviewResiduals() {
        var item=Ed.Residuals(start,last);
        if(item.Count==0){status="框内没有符合条件的孤立残点。可先自动清地面，再框选需要复核的路面。";return;}
        clusters=new List<Review>{item};focus=0;
        status=$"橙框选中 {item.Count:N0} 格，尚未擦除。可能含低障碍或悬挂物，请确认现场空闲后点清理选中。重新拖框可改选，Esc 取消。";
    }
    internal void Scan(bool tree=false) {
        if(Mode==Tool.ResidualBox)Mode=Tool.Pan;
        clusters=Ed.Scan(tree);treeReview=tree;focus=-1;
        if(clusters.Count==0) {status=tree?"没有待核对的高处投影。":"当前未发现符合条件的残留组。";Invalidate();return;}
        Next(1);
    }
    void Next(int delta) {
        if(Mode==Tool.ResidualBox||clusters==null||clusters.Count==0)return;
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
        boxing=!panning&&!rotating&&(Mode==Tool.Box||Mode==Tool.ResidualBox);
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
            if(Mode==Tool.ResidualBox)PreviewResiduals();
            else {
                if(boxing)Ed.Box(start,last);
                int n=Ed.Commit();
                if(View==3){
                    dirtyBitmap=true;
                    status=$"{tools[(int)Mode]}  ·  道路范围 {A.RoadCells:N0} 格，清理候选 {A.AutoCount:N0} 格，含高处投影 {A.HighCount:N0} 格。";
                }else if(n==0&&A.Indoor&&(Mode==Tool.Smart||Mode==Tool.Flood||Mode==Tool.Box)){
                    Change("未找到可安全擦除的格。请用残留检查复核，确认后可手动清理。");
                }else Change($"{tools[(int)Mode]}处理 {n:N0} 格。");
            }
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
        else if(e.KeyCode==Keys.D9)SetMode(Tool.ResidualBox);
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
        if(!open){
            Btn(g,htmlProgress==null?"生成三维展示":"生成 HTML 中",U-251,13,125,PickHtml,false,htmlProgress==null,2,34);
            Btn(g,"操作说明",U-116,13,96,()=>MessageBox.Show(this,
                "新点云选「PCD 制图」，核对后点「一键生成并优化」。已有结果可先预览，点「重新制图」再设置新参数。\n\n「查看已生成地图」可直接查看 output 中的地图。分层图进入编辑后，点「返回选层」即可查看其他层。\n\n「生成三维展示」可单独导出真彩点云 HTML。","开始使用"),false,true,2,34);
            return;
        }
        int fileStart=compact?214:320;
        string file=(Ed.MapDirty?"地图未保存  ·  ":"")+(Ed.ScopeDirty?"范围未保存  ·  ":"")+Path.GetFileName(Files.Pgm);
        LabelAt(g,file,fileStart,0,U-716-fileStart,60,14,Color.White,false,1);
        Btn(g,htmlProgress==null?"生成三维展示":"生成 HTML 中",U-701,13,118,PickHtml,false,htmlProgress==null,2,34);
        Btn(g,"PCD 制图",U-573,13,92,NewMap,false,true,2,34);
        Btn(g,"打开文件",U-471,13,90,Browse,false,true,2,34);
        Btn(g,"地图信息",U-371,13,90,Info,false,true,2,34);
        Btn(g,"另存为…",U-271,13,86,()=>SaveMap(true),false,true,2,34);
        Btn(g,Ed.Loc!=null?"保存地图三件套":"保存 PGM + YAML",U-175,13,155,()=>SaveMap(),false,true,1,34);

        Rect(g,Color.White,0,60,U,105+ExtraHeight);
        int x=20,y=72;
        void Command(string text,int width,Action f,bool ok=true,int style=0,bool active=false) {
            Btn(g,text,x,y,width,f,active,ok,style,34);x+=width+8;
        }
        bool selecting=Mode==Tool.ResidualBox;
        Command(A.Map.Layer>0?"返回选层":"已生成地图",96,SavedMaps,true,0,A.Map.Layer>0);
        Command(A.Indoor?"室内自动清理":"自动清地面",112,()=>Automatic(),true,Ed.Changed==0?1:0);
        Command("框选残点",94,()=>SetMode(Tool.ResidualBox),true,0,selecting);
        Command("通行检查",94,CheckPassage);
        x+=8;
        Command("撤销",62,()=>Undo(),Ed.CanUndo);
        Command("重做",62,()=>Undo(true),Ed.CanRedo);
        Command(more?"收起工具":"更多工具",94,()=>{more=!more;if(!more)SetMode(Tool.Pan);},true,0,more);
        LabelAt(g,$"已编辑 {Ed.Changed:N0} 格"+(Ed.High?"":"  ·  不清高处"),x+4,y,U-x-275,34,13,Accent,true);
        Btn(g,"缩小",U-254,y,58,()=>ZoomBy(.75,Point.Empty));
        LabelAt(g,$"{zoom:F1}×",U-194,y,62,32,13,Ink,true,1);
        Btn(g,"放大",U-130,y,55,()=>ZoomBy(1.35,Point.Empty));
        Btn(g,"全图",U-70,y,50,()=>ResetCamera());

        bool range=View==3;
        x=20;y=118;
        if(more||range){
            Command("道路范围",88,()=>RoadView(true),true,0,range);
            Command("地图编辑",88,()=>RoadView(false),true,0,!range);
            x+=8;
        }
        if(range&&!more){
            Command("调整范围",92,()=>more=true);
            LabelAt(g,A.Indoor?"绿色是自动清理范围。核对后点「室内自动清理」。":"绿色是自动清理范围。核对后点「自动清地面」，需要修边可调整范围。",x+10,y,U-x-36,34,13,Muted);
        }else{
            foreach(int i in range?new[]{0,6,7}:more?new[]{0,1,2,3,4,5}:new[]{0,4,5}){
                int j=i;
                Command(tools[j],j==0?58:84,()=>SetMode((Tool)j),true,j==4||j==7?3:0,Mode==(Tool)j);
            }
            if(range){
                Command("恢复自动",94,ResetRoad);
                Command("保存范围",94,SaveRoad,true,1);
            }
            x+=8;
            if(selecting){
                bool ready=focus>=0&&View!=2;
                Command("清理选中",98,ClearCurrentGroup,ready,1);
                string hint=View==2?"切换到编辑图再确认。":ready?$"橙框 {clusters[focus].Count:N0} 格，核对后清理，Esc 取消。":"在已确认的路面拖框，先预览再清理。";
                LabelAt(g,hint,x,y,U-x-16,34,13,Accent,true);
            }else if(Mode==Tool.Erase||Mode==Tool.Restore||Mode==Tool.Smart||Mode==Tool.Include||Mode==Tool.Exclude){
                LabelAt(g,"笔径",x,y,40,34,13,Muted);x+=40;
                Command("−",33,()=>SizeBrush(-10));
                LabelAt(g,Diameter==0?"单格":$"{Diameter/100.0:0.00} m",x,y,74,34,14,Ink,true,1);x+=82;
                Command("＋",33,()=>SizeBrush(10));
                if(!more)LabelAt(g,Mode==Tool.Erase?"全图生效，真实障碍也会被擦除。":"还原到本次打开时的栅格。",x+10,y,U-x-30,34,13,Mode==Tool.Erase?Renderer.Red:Muted);
            }else if(!more){
                string tip=View==2?"当前查看原图，请切回编辑图再修改。":Ed.Changed==0?"对照点云核实路面。可自动清理，或框选需要复核的残点。":
                    Ed.MapDirty?"路面有零散黑点可框选残点。复核通行后，点右上角保存。":"地图已保存。可检查通行，手工修改后请再次保存。";
                LabelAt(g,tip,x+10,y,U-x-36,34,13,Muted);
            }
        }
        if(more){
            x=20;y=164;
            Command("残留检查",90,()=>Scan());
            Command("仅清高处投影",110,()=>Automatic(true),Ed.High);
            bool any=!selecting&&focus>=0;
            if(A.Indoor)Command("清理本组",90,ClearCurrentGroup,any&&View!=2,3);
            else Command("树冠复核",90,()=>Scan(true));
            Command("上一处",70,()=>Next(-1),any);Command("下一处",70,()=>Next(1),any);
            Btn(g,Ed.High?"✓  含高处投影 > 3 m":"不清高处投影",U-218,y,198,()=>{
                Ed.High=!Ed.High;ClearScan();status="开关仅影响之后的清理操作。已经擦过的格子可撤销或用恢复画笔还原。";
            },Ed.High);
        }
        Rect(g,Line,0,164+ExtraHeight,U,1);
    }
    void Empty(Graphics g) {
        int x=(U-872)/2,y=(V-340)/2;
        LabelAt(g,"从哪里开始？",x,y,872,45,26,Ink,true);
        LabelAt(g,"可直接拖入文件。所有处理都在这台电脑上完成。",x,y+47,872,30,14,Muted);
        for(int i=0;i<2;i++){
            int a=x+i*446;
            Round(g,Color.White,new RectangleF(a,y+96,426,220),12,Line);
            LabelAt(g,i==0?"从点云生成地图":"编辑已有地图",a+24,y+118,380,35,19,Ink,true);
            LabelAt(g,i==0?"选择 PCD，核对室内外场景。":"预览和切换已有地图，无需重新生成。",a+24,y+163,380,26,14,Muted);
            LabelAt(g,i==0?"点「一键生成并优化」，结果保存在 output。":"其他位置的 PGM 可用「打开文件」。",a+24,y+191,380,26,14,Muted);
        }
        Btn(g,"PCD 制图",x+24,y+248,154,NewMap,false,true,1,42);
        Btn(g,"查看已生成地图",x+470,y+248,154,SavedMaps,false,true,1,42);
        Btn(g,"打开文件",x+634,y+248,114,Browse,false,true,0,42);
        if(hasMapFolder)Btn(g,"打开 map 中的地图",x+470,y+337,178,()=>OpenFiles(new[]{mapFolder}),false,true,0,34);
        Btn(g,single?"仅用所选制图 PCD":"✓  自动匹配同源密集点云",x,y+337,224,()=>single=!single,!single,true,0,34);
    }
    void PanelHead(Graphics g,Rectangle r,bool left) {
        int y=r.Y-43;
        Round(g,Color.White,new RectangleF(r.X-1,y-2,r.Width+2,r.Height+47),8,Line);
        LabelAt(g,left?"点云":View==3?"道路范围":"占据栅格",r.X+13,y,left?55:85,43,15,Ink,true);
        if(left){
            string info=cloudView==CloudView.Terrain?"蓝低黄高 · 橙色高差":
                (A.Indoor?"室内":A.Detail!=null?"双点云":A.Sparse?"稀疏点云":"实测点云")+(" · "+(Ed.ScopeDirty?"范围未保存":A.Range.Origin));
            LabelAt(g,info,r.X+70,y,r.Width-310,43,12,Accent,true);
            Btn(g,"俯视",r.Right-232,y+6,60,()=>{cloudView=CloudView.Top;ResetOrbit();},cloudView==CloudView.Top,true,0,29);
            Btn(g,"地形",r.Right-166,y+6,60,()=>{cloudView=CloudView.Terrain;ResetOrbit();status="蓝低黄高，橙线表示局部高差。地形图只供展示，通行请核对右图。";},cloudView==CloudView.Terrain,true,0,29);
            Btn(g,"三维旋转",r.Right-100,y+6,88,()=>{cloudView=CloudView.Orbit;ResetOrbit();status="左图拖动旋转，右键平移，滚轮缩放。请在右图编辑。";},ThreeD,true,0,29);
        } else if(View==3) {
            LabelAt(g,$"{A.RoadCells:N0} 格　·　{A.RoadCells*A.R*A.R:N1} m²",r.X+96,y,r.Width-302,43,13,Accent,true);
            LabelAt(g,Ed.Changed>0?$"范围内仍占用 {images.Remaining:N0} 格":$"可清 {A.AutoCount:N0}　高处 {A.HighCount:N0}",r.Right-206,y,194,43,12,Ink,false,2);
        } else {
            LabelAt(g,$"{A.W} × {A.H}   /   {A.R*100:G4} cm",r.X+100,y,r.Width-342,43,12,Muted);
            for(int i=0;i<3;i++) {
                int mode=i;
                Btn(g,new[]{"编辑图","分类","原图"}[i],r.Right-225+i*72,y+6,66,()=>{View=mode;dirtyBitmap=true;},View==mode,true,0,29);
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
        var bitmap=left?(cloudView==CloudView.Terrain?images.Terrain:images.Photo):View==0?images.Output:View==2?images.Original:images.Overlay;
        double z=scale;
        float ox=(float)(r.X+r.Width*.5-cx*z),oy=(float)(r.Y+r.Height*.5-cy*z);
        g.InterpolationMode=z*D>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(bitmap,new RectangleF(ox,oy,(float)(z*A.W),(float)(z*A.H)));
        if(focus>=0 && (View!=2||clusters[focus].Cells==null)) {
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
                string name=Ed.Pixels[k]!=A.Map.Pixels[k]?"已擦除":
                    A.Class[k]==Kind.Isolated?"室内孤点":
                    A.Class[k]==Kind.Solid?"保留":A.Class[k]==Kind.Check?"需复核":A.Class[k]==Kind.High?"高处投影":
                    A.Class[k]==Kind.Ground?"地面":A.Map.IsFree(Ed.Pixels[k])?"原始空闲":"未知";
                if(A.Allowed[k]==0)name+=A.Indoor?" · 仅手动":" · 道路范围外";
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
            int w=(U-56)/2,top=223+ExtraHeight,h=V-top-102;
            if(h>10&&w>10) {
                LeftMap=new Rectangle(19,top,w,h);RightMap=new Rectangle(35+w,top,w,h);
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
