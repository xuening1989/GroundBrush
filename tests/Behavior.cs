using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using GroundBrush;

class Behavior {
    static readonly string Root=Path.Combine("work","test_"+Guid.NewGuid().ToString("N").Substring(0,8));
    static void Check(bool b,string s){if(!b)throw new Exception(s);}
    static void Fails(Action a) {
        try {a();}
        catch(IOException){return;}
        catch(InvalidDataException){return;}
        throw new Exception("预期拒绝但实际接受");
    }
    static void Text(string path,string text)=>File.WriteAllText(path,text,new UTF8Encoding(false));
    static string Name(string stem)=>Path.Combine(Root,stem);
    static void Scene() {
        const int W=170,H=136;
        var points=new List<string>();
        var pixels=Enumerable.Repeat((byte)0,W*H).ToArray();
        for(int v=0;v<H;v++)for(int u=0;u<W;u++) {
            int i=v*W+u;
            if(u<2||v<2||u>=W-2||v>=H-2){pixels[i]=205;continue;}
            double x=(u+.5)*.08,y=(H-v-.5)*.08,z=.09*x-.03*y;
            if(u==100&&v==89){pixels[i]=155;continue;}
            if(u==100&&v==90)pixels[i]=159;
            if(u==106&&v==80)continue;
            if(v>=80&&v<96&&u>=33&&u<56)z+=.18;
            if(u>=122&&u<162&&v>=72&&v<=122)z+=Math.Floor((u-122)/4.0)*.15;
            void point(double h)=>points.Add(FormattableString.Invariant($"{x:F4} {y:F4} {h:F5}"));
            if(u==24&&v==37){point(z+4);continue;}
            point(z);point(z+.004);
            if(u==85&&v>22&&v<102)for(int dz=1;dz<19;dz++)point(z+dz*.10);
            if(u==55&&v==54)point(z+.08);
            if(u==61&&v==57){point(z+.14);point(z+5);}
            if(u==69&&v==64)point(z+1.8);
            if(u>=21&&u<31&&v>=30&&v<40)point(z+4);
        }
        var path=Name("斜坡.pgm");
        using(var s=File.Create(path)){
            var bytes=Encoding.ASCII.GetBytes("P5\r\n# test\r\n170 136\r\n255\r\n");
            s.Write(bytes,0,bytes.Length);s.Write(pixels,0,pixels.Length);
        }
        Text(Name("斜坡.yaml"),"image: 斜坡.pgm\nresolution: 0.08\norigin: [0, 0, 0]\nnegate: 0\noccupied_thresh: 0.65\nfree_thresh: 0.25\n");
        Text(Name("斜坡.pcd"),"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nCOUNT 1 1 1\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        var input=Inputs.Parse(new[]{path});
        var a=input.Analyze();
        var e=new Editor(a);
        int ground=40*W+40,top=32*W+26;
        Check(a.Eligible(ground),"连续斜坡没有识别");
        Check(a.Class[top]==Kind.High,"高处点投影分类错误");
        int[] protectedSet={37*W+24,54*W+55,57*W+61,64*W+69,90*W+40,80*W+106,90*W+100,89*W+100,77*W+85};
        foreach(int i in protectedSet)Check(!a.Eligible(i),"保护失效 "+i);
        var shifted=File.ReadAllLines(Name("斜坡.pcd"));
        for(int i=6;i<shifted.Length;i++){
            var p=shifted[i].Split(' ');p[2]=(Map.Number(p[2])+1.0).ToString("F5",CultureInfo.InvariantCulture);
            shifted[i]=string.Join(" ",p);
        }
        Text(Name("高程错误.pcd"),string.Join("\n",shifted));
        Fails(()=>new Analysis(a.Map,input.Pcd,Name("高程错误.pcd")));
        var before=e.Scan();
        Check(before.Count>0,"未报告残留");
        Check(File.Exists(a.Range.FileName)&&a.Generated.SequenceEqual(a.Allowed),"首次自动生成");
        Check(input.Analyze().Allowed.SequenceEqual(a.Allowed),"忽略输入旁的未绑定范围文件");
        // 模拟同图不同车身下自动连通性结果改变，旧自动范围不能覆盖当前计算。
        var stored=File.ReadAllBytes(a.Range.FileName);
        stored[stored.Length-W*H+ground]=0;
        File.WriteAllBytes(a.Range.FileName,stored);
        var refreshed=input.Analyze();
        Check(refreshed.Allowed.SequenceEqual(a.Generated)&&
            File.ReadAllBytes(a.Range.FileName).Skip(stored.Length-W*H).SequenceEqual(a.Generated),"未刷新过期自动范围");
        string alt=Name("同名");Directory.CreateDirectory(alt);
        string other=Path.Combine(alt,"斜坡.pgm");File.Copy(path,other);
        using(var f=new FileStream(other,FileMode.Open,FileAccess.Write)){f.Position=f.Length-170*5-20;f.WriteByte(254);}
        var otherMap=Inputs.Parse(new[]{other,input.Pcd,input.Yaml}).Analyze();
        Check(otherMap.Range.FileName!=a.Range.FileName,"同名同尺寸不同场地复用了同一 ROI");
        Fails(()=>Inputs.Parse(new[]{other,input.Pcd,input.Yaml,a.Range.FileName}).Analyze());
        e.High=false;
        int n=e.Auto();
        Check(n>W*H*.45&&e.Pixels[ground]==254&&e.Pixels[top]==0,"自动清理或树冠开关失效");
        Check(e.Pixels[80*W+137]==0,"阶梯被擦");
        foreach(int i in protectedSet)Check(e.Pixels[i]==pixels[i],"误擦 "+i);
        e.High=true;Check(e.Auto(true)>70&&e.Pixels[top]==254,"树冠清理");
        e.History(false);Check(e.Pixels[top]==0,"撤销树冠");
        e.History(false);Check(e.Pixels.SequenceEqual(pixels)&&!e.Dirty,"撤销清理");
        e.History(true);Check(e.Changed==n,"重做");
        e.Stroke(new Point(55,54),new Point(55,54),Tool.Erase,1);e.Commit();
        Check(e.Pixels[54*W+55]==254&&e.Manual>0,"人工覆盖");
        e.Stroke(new Point(55,54),new Point(55,54),Tool.Restore,1);e.Commit();
        Check(e.Pixels[54*W+55]==0,"恢复画笔");
        var prior=e.Pixels[ground];
        Check(prior==254,"测试锚点缺失");
        e.Stroke(new Point(40,40),new Point(40,40),Tool.Exclude,1);e.Commit();
        Check(e.Pixels[ground]==0&&!a.Eligible(ground),"排除范围没有恢复栅格");
        e.History(false);Check(e.Pixels[ground]==prior&&a.Eligible(ground)&&!e.ScopeDirty,"范围和栅格撤销不一致");
        e.History(true);Check(e.Pixels[ground]==0&&!a.Eligible(ground),"范围与地图重做");
        e.History(false);
        e.Save(Name("测试 输出.pgm"));
        var saved=Map.Load(Name("测试 输出.pgm"));
        Check(saved.Pixels.SequenceEqual(e.Pixels)&&saved.X==0&&saved.Resolution==.08,"保存回读");
        Fails(()=>e.Save(path));Fails(()=>e.Save(Name("测试 输出.pgm")));
        Check(Map.Load(path).Pixels.SequenceEqual(pixels),"原文件变化");
        Text(Name("错.yaml"),a.Map.Text.Replace("[0, 0, 0]","[1000, 5000, 0]"));
        Fails(()=>new Analysis(Map.Load(path,Name("错.yaml")),input.Pcd));
        Text(Name("坏.pgm"),"P5\n20 25\n255\nbad");
        Fails(()=>Map.Load(Name("坏.pgm"),input.Yaml));
        Text(Name("坏.pcd"),"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nPOINTS 42\nDATA binary_compressed\nbroken file");
        Fails(()=>Cloud.Load(Name("坏.pcd")));
        var roi=Name("斜坡.roi.pgm");
        var permit=new byte[W*H];permit[top]=255;
        File.WriteAllBytes(roi,Encoding.ASCII.GetBytes("P5\n170 136\n255\n").Concat(permit).ToArray());
        var restricted=new Editor(Inputs.Parse(new[]{path,roi}).Analyze());
        Check(restricted.Auto()==1&&restricted.Pixels[top]==254,"道路范围内清除");
        var outside=new Point(40,40);
        foreach(var tool in new[]{Tool.Smart,Tool.Flood})restricted.Stroke(outside,outside,tool,3);
        restricted.Box(new Point(37,37),new Point(43,43));
        Check(restricted.Commit()==0&&restricted.Pixels[ground]==0,"智能工具越过室外道路范围");
        restricted.Stroke(outside,outside,Tool.Erase,0);
        Check(restricted.Commit()==1&&restricted.Pixels[ground]==254&&restricted.Manual==1,"范围外单格强制擦除");
        restricted.Stroke(outside,outside,Tool.Include,0);restricted.Commit();
        Check(restricted.Manual==0&&restricted.Pixels[ground]==254,"补选改变已擦像素或覆盖计数");
        restricted.History(false);
        Check(restricted.Manual==1&&restricted.A.Allowed.SequenceEqual(permit),"撤销补选未恢复计数");
        restricted.Stroke(outside,outside,Tool.Restore,0);
        Check(restricted.Commit()==1&&restricted.Pixels[ground]==0&&restricted.Manual==0,"范围外单格恢复");
        restricted.History(false);Check(restricted.Pixels[ground]==254,"撤销恢复");
        restricted.History(true);Check(restricted.Pixels[ground]==0&&!restricted.CanRedo,"重做恢复");
        restricted.History(false);restricted.History(false);
        restricted.History(false);Check(restricted.Pixels.SequenceEqual(pixels),"道路范围与撤销");
        var gray=new Point(100,89);
        restricted.Stroke(gray,gray,Tool.Erase,0);restricted.Commit();
        Check(restricted.Pixels[89*W+100]==254,"手工覆盖未知格");
        restricted.Stroke(gray,gray,Tool.Restore,0);restricted.Commit();
        Check(restricted.Pixels.SequenceEqual(pixels)&&restricted.A.Allowed.SequenceEqual(permit),"未知格原灰度或范围变化");
        // 墙只框住一段，低障碍和缺测与目标同框，确认清理时只能使用预览清单。
        var preview=new Editor(a);
        preview.Auto();
        var clean=(byte[])preview.Pixels.Clone();
        foreach(var p in new[]{outside,new Point(46,40),new Point(47,40),new Point(39,48),new Point(40,48),new Point(41,48)})
            preview.Stroke(p,p,Tool.Restore,0);
        preview.Commit();
        var priorBox=(byte[])preview.Pixels.Clone();
        Check(preview.Residuals(new Point(46,40),new Point(46,40)).Count==0,"框边截断相邻残点");
        var selection=preview.Residuals(new Point(107,89),new Point(35,35));
        Check(selection.Cells.OrderBy(i=>i).SequenceEqual(new[]{ground,40*W+46,40*W+47})&&
            preview.Pixels.SequenceEqual(priorBox),"预览误选或改图");
        Check(preview.ClearGroup(selection)==3,"清理数量");
        foreach(var k in selection.Cells)Check(preview.Pixels[k]==clean[k],"残点未清理");
        var applied=(byte[])preview.Pixels.Clone();
        Check(applied.Where((value,k)=>value!=priorBox[k]).Count()==3,"误擦未选格");
        preview.History(false);Check(preview.Pixels.SequenceEqual(priorBox),"撤销未恢复整批处理");
        preview.History(true);Check(preview.Pixels.SequenceEqual(applied),"重做未恢复整批处理");
        Fails(()=>e.Save(Name("不可用.roi.pgm")));
        Text(Name("尺寸错误.roi.pgm"),"P2\n2 1\n255\n0 255");
        Fails(()=>Inputs.Parse(new[]{path,Name("尺寸错误.roi.pgm")}).Analyze());
        Console.WriteLine("PASS 全图手工擦除、智能边界、残点预览与批量确认、完整撤销重做和尺寸错误");
        Console.WriteLine("PASS 斜坡、薄杆、80 mm、低枝、树冠、缺观测、墙、台阶、灰格、人工编辑、重做、保护与保存");
    }
    static void Indoor() {
        const int w=144,h=100;
        int K(int x,int y)=>y*w+x;
        var points=new List<string>();
        var pixels=Enumerable.Repeat((byte)254,w*h).ToArray();
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=K(x,y);
            void Add(double z)=>points.Add(FormattableString.Invariant($"{(x+.5)*.02:F3} {(h-y-.5)*.02:F3} {z:F3}"));
            void Obstacle(double z){pixels[i]=0;Add(z);}
            // 只缺一格，平移能提高覆盖率，却会让整面墙投到相邻白格。
            if(i==K(70,76)){pixels[i]=0;continue;}
            if(i==K(90,76)){Obstacle(3.44);continue;}
            Add(0);Add(.004);Add(3.44);
            if(i==K(25,25)){Obstacle(1.12);Obstacle(1.14);}
            if(i==K(56,25)||i==K(59,25))Obstacle(1.15);
            if(i==K(92,25)){Obstacle(.7);Obstacle(1.5);}
            if(i==K(25,55))Obstacle(.08);
            if(i==K(55,55))Obstacle(2.82);
            if(i==K(73,55))Obstacle(.62);
            if(i==K(90,55))pixels[i]=0;
            if(i==K(25,77))pixels[i]=155;
            if(x==118&&y>=20&&y<=84)for(int j=1;j<=9;j++)Obstacle(j*.2);
        }
        string path=Name("室内.pgm");
        File.WriteAllBytes(path,Encoding.ASCII.GetBytes($"P5\n{w} {h}\n255\n").Concat(pixels).ToArray());
        Text(Name("室内.yaml"),"image: 室内.pgm\nresolution: 0.02\norigin: [0, 0, 0]\nnegate: 0\noccupied_thresh: 0.65\nfree_thresh: 0.25\n");
        Text(Name("室内.pcd"),"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nCOUNT 1 1 1\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        var input=Inputs.Parse(new[]{path});
        var a=input.Analyze();
        var e=new Editor(a);
        Check(a.Hits==a.Map.Occupied-1&&a.ShiftX==0&&a.ShiftY==0,"为了单个缺测格移动了室内投影");
        Check(a.Indoor&&a.Class[K(25,25)]==Kind.Isolated&&a.Class[K(90,55)]==Kind.High,$"地板和顶面未正确分离 {a.Summary} {a.Indoor} {a.Class[K(25,25)]} {a.Class[K(90,55)]}");
        var expected=(byte[])pixels.Clone();
        expected[K(25,25)]=254;
        e.High=false;
        Check(e.Auto()==1&&e.Pixels.SequenceEqual(expected),"孤点清理误改低障碍、单次低回波、细杆、墙、空洞、灰格或投影");
        expected[K(90,55)]=254;
        e.High=true;
        Check(e.Auto()==1&&e.Pixels.SequenceEqual(expected),"净空不足或混合高度被清除");
        string roi=a.Range.FileName;
        var old=File.ReadAllBytes(roi);
        string tag=Encoding.ASCII.GetString(old,0,old.Length-pixels.Length).Replace(" indoor auto"," auto");
        File.WriteAllBytes(roi,Encoding.ASCII.GetBytes(tag).Concat(new byte[pixels.Length]).ToArray());
        a=input.Analyze();
        Check(a.Range.Automatic&&a.Allowed.SequenceEqual(a.Generated)&&a.RoadCells>0,"沿用了室外自动范围");
        a.SetRange(new byte[pixels.Length]);a.Range.Save(true);
        a=input.Analyze();e=new Editor(a);
        Check(!a.Range.Automatic&&a.RoadCells==0&&e.Auto()==0,"手动范围未保留");
        var pair=e.Scan().Single(g=>g.Count==2);
        Check(e.ClearGroup(pair)==2&&e.Pixels[K(56,25)]==254&&e.Pixels[K(59,25)]==254,"组清理越界或漏格");
        e.History(false);Check(e.Pixels.SequenceEqual(pixels),"组清理未完整撤销");
        e.History(true);Check(e.Changed==2&&e.Manual==2,"组清理重做错误");
        var q=new Point(25,25);
        e.Stroke(q,q,Tool.Smart,0);Check(e.Commit()==1,"室内智能画笔被范围拦截");
        var wall=new Point(118,42);
        e.Box(wall,wall);Check(e.Commit()==0,"框选误擦墙");
        e.Stroke(wall,wall,Tool.Erase,0);Check(e.Commit()==1&&e.Pixels[K(118,42)]==254,"室内强制擦除被范围拦截");
        e.Stroke(wall,wall,Tool.Restore,0);Check(e.Commit()==1&&e.Pixels[K(118,42)]==0&&a.RoadCells==0&&!e.ScopeDirty,"范围外恢复失败或修改了范围");
        var explicitMap=Map.Load(path,null,SliceSettings.SceneMark+"outdoor\n"+a.Map.Text);
        Check(!new Analysis(explicitMap,input.Pcd).Indoor,"显式室外选择被覆盖");
        Console.WriteLine("PASS 室内孤点、障碍保护、范围迁移、手动组清理和恢复");
    }
    static void IndoorRamp() {
        var data=new List<string>();
        // 6 cm 采样间距落在 2 cm 栅格上。左侧缓坡，右侧抬高 16 cm，坡上另有一条低挡板。
        for(int y=0;y<=60;y++)for(int x=0;x<=90;x++){
            double z=.10+.001*x+(x>=55?.16:0);
            void Add(double height)=>data.Add(FormattableString.Invariant($"{x*.06:F3} {y*.06:F3} {height:F3}"));
            Add(z);
            if(x==32&&y>=15&&y<=45)Add(z+.12);
        }
        string source=Name("缓坡_align.pcd");
        Text(source,"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nCOUNT 1 1 1\nPOINTS "+data.Count+"\nDATA ascii\n"+string.Join("\n",data));
        var cut=Slicer.Cut(Cloud.Load(source),SliceSettings.Parse(SliceSettings.Template(0)));
        var input=Slicer.SaveInitial(cut,source,Name("缓坡.pgm"),true,true);
        var a=input.Analyze();
        var e=new Editor(a);
        int At(int x,int y)=>a.Index((float)(x*.06),(float)(y*.06));
        Check(a.Map.Pixels[At(16,30)]==0&&e.Auto()>0&&e.Pixels[At(16,30)]==254,"室内默认切片漏掉低位地板，或稀疏缓坡未清理");
        for(int y=15;y<=45;y++){
            Check(e.Pixels[At(32,y)]==0,"误擦连续低挡板");
            Check(e.Pixels[At(55,y)]==0,"误擦台阶上沿");
        }
        Console.WriteLine("PASS 室内低位切片、稀疏缓坡、连续挡板和台阶上沿");
    }
    static void P2andBinary() {
        Text(Name("tiny.pgm"),"P2\n# P2\n3 2\n255\n0 254 129\n255 250 50\n");
        var map=Map.Load(Name("tiny.pgm"),null,"resolution: 0.05\norigin: [-2, -3, 0]\nnegate: 1\nfree_thresh: 0.25\noccupied_thresh: 0.65\n");
        Check(map.Occupied==3&&map.IsFree(0)&&!map.IsOccupied(129),"PGM P2 / negate");
        using(var bw=new BinaryWriter(File.Create(Name("tiny.pcd")))){
            bw.Write(Encoding.ASCII.GetBytes("FIELDS rgba z y x\nSIZE 4 4 4 4\nTYPE U F F F\nPOINTS 1\nDATA binary\n"));
            bw.Write(0xff998877u);bw.Write(2.4f);bw.Write(10f);bw.Write(1f);
        }
        var pc=Cloud.Load(Name("tiny.pcd"));
        Check(pc.Color[0]==0x998877&&pc.X[0]==1&&pc.Z[0]==2.4f,"binary PCD 字段顺序");
        Console.WriteLine("PASS P2、反色、binary PCD");
    }

    static void PcdBlocks(){
        // 重叠回溯连续跨入下一个解压块、浮点数组和字段，压缩数据本身也超过一次读取。
        const int links=24999,bytes=4+links*264,n=bytes/20;
        string path=Name("分块_origin.pcd");
        using(var w=new BinaryWriter(File.Create(path))){
            w.Write(Encoding.ASCII.GetBytes($"FIELDS intensity rgb x y z\nSIZE 4 4 4 4 4\nTYPE F F F F F\nPOINTS {n}\nDATA binary_compressed\n"));
            w.Write(5+links*3);w.Write(bytes);
            w.Write((byte)3);w.Write(1f);
            for(int i=0;i<links;i++){w.Write((byte)224);w.Write((byte)255);w.Write((byte)3);}
        }
        var pc=Cloud.Load(path,true);
        Check(pc.Count==n&&pc.X.All(v=>v==1)&&pc.Y.All(v=>v==1)&&pc.Z.All(v=>v==1)&&
            pc.Color.All(v=>v==0x800000)&&pc.Intensity.All(v=>v==1),"压缩块边界丢点或字段错位");
        using(var stream=File.OpenWrite(path))stream.SetLength(stream.Length-1);
        Fails(()=>Cloud.Load(path,true,pc));
        string header="FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\n";
        Text(path,header+"POINTS 200000000\nDATA binary\n");
        Fails(()=>Cloud.Load(path));
        Text(path,header+"WIDTH 1\nHEIGHT 1\nDATA ascii\n1 2 3\n");
        var changed=Cloud.Load(path,false,pc);
        Check(changed.Count==1&&changed.Z[0]==3,"更换同名点云后仍在复用旧数据");
        Console.WriteLine("PASS PCD 跨块回溯、字段、超长数据截断及更换同名文件");
    }
    static void ExportBundle() {
        string folder=Path.GetFullPath(Path.Combine("map","新场地"));
        Directory.CreateDirectory(folder);
        string dense=Path.Combine(folder,"park_align.pcd"),loc=Path.Combine(folder,"park_align_loc.pcd");
        File.Copy(Name("斜坡.pcd"),dense);
        File.Copy(Name("tiny.pcd"),loc);
        File.Copy(dense,Path.Combine(folder,"park_align_loc2.pcd"));
        string input=Path.ChangeExtension(dense,".pgm");
        File.Copy(Name("斜坡.pgm"),input);
        File.Copy(Name("斜坡.yaml"),Path.ChangeExtension(input,".yaml"));
        var a=Inputs.Parse(new[]{input}).Analyze();
        var e=new Editor(a);
        Check(e.Auto()>0,"导出前自动清理");
        Directory.CreateDirectory(Map.OutputFolder);
        string blocked=a.Map.NextOutput();
        string oldCloud=Path.ChangeExtension(blocked,".pcd");
        Text(oldCloud,"已有点云");
        Fails(()=>e.Save(blocked));
        Check(!File.Exists(blocked)&&!File.Exists(Path.ChangeExtension(blocked,".yaml"))&&
            File.ReadAllText(oldCloud)=="已有点云"&&e.MapDirty,"同名 PCD 被覆盖或产生半套文件");
        string output=a.Map.NextOutput();
        Check(output!=blocked,"未跳过 PCD 重名");
        e.Save(output);
        var file=Map.Load(output);
        string terrain=TerrainMap.PathFor(output);
        using(var png=new Bitmap(terrain)){
            Check(png.Width==a.W&&png.Height==a.H&&png.GetPixel(40,40)!=png.GetPixel(85,40),
                "地形图尺寸或实测颜色错误");
        }
        Check(file.Pixels.SequenceEqual(e.Pixels)&&file.Text.Contains("image: '"+Path.GetFileName(output)+"'")&&
            File.ReadAllBytes(Path.ChangeExtension(output,".pcd")).SequenceEqual(File.ReadAllBytes(loc)),"三件套内容不符");
        var again=Inputs.Parse(new[]{output});
        Check(again.Pcd==dense,"误用输出的定位点云重新制图");
        var p=new Point(55,54);
        e.Stroke(p,p,Tool.Erase,0);Check(e.Commit()==1,"测试手动擦除");
        string second=a.Map.NextOutput();
        using(var locked=new FileStream(loc,FileMode.Open,FileAccess.Read,FileShare.None))Fails(()=>e.Save(second));
        Check(e.MapDirty&&!Map.Taken(second,true)&&!Directory.EnumerateFiles(Map.OutputFolder,"*.tmp*").Any(),"复制失败未完整回退");
        e.Save(second);
        Check(!e.MapDirty&&Map.Load(second).Pixels.SequenceEqual(e.Pixels)&&
            File.ReadAllBytes(Path.ChangeExtension(second,".pcd")).SequenceEqual(File.ReadAllBytes(loc)),"手改后重试三件套");
        Check(File.ReadAllBytes(terrain).SequenceEqual(File.ReadAllBytes(TerrainMap.PathFor(second))),"改图影响了点云地形");
        string taken=a.Map.NextOutput();
        Text(TerrainMap.PathFor(taken),"用户展示图");
        Fails(()=>e.Save(taken));
        Check(a.Map.NextOutput()!=taken&&!File.Exists(taken)&&File.ReadAllText(TerrainMap.PathFor(taken))=="用户展示图",
            "地形图重名没有整套避让");
        File.Copy(dense,loc,true);
        Check(Inputs.Parse(new[]{output}).Pcd==null,"换场地后复用了同名旧制图点云");
        File.Delete(loc);
        var noLoc=new Editor(a);
        var pgm=a.Map.NextOutput();
        noLoc.Save(pgm);
        Check(Map.Load(pgm).Pixels.SequenceEqual(a.Map.Pixels)&&!File.Exists(Path.ChangeExtension(pgm,".pcd")),
            "缺少定位云时混用了原云或 loc2");
        Console.WriteLine("PASS 同名三件套、原云重开、手动编辑、重名、复制回退和缺少定位云");
    }
    static void EdgeEvidence() {
        // 在同一段墙旁放置黄色标线、植被、悬空回波、台阶与单次回波，核对窄边界。
        const int w=144,h=120;
        var points=new List<string>();
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            if(x==69&&y==40)continue;
            double z=x==69&&y==80?-.16:0;
            int rgb=x>=70&&x<=71&&y>=12&&y<=106?(y>=46&&y<=52?0x438725:0xb18c55):0x999999;
            void point(double dz)=>points.Add(FormattableString.Invariant($"{(x+.5)*.08:F4} {(h-y-.5)*.08:F4} {dz:F4} {rgb}"));
            if(x==70&&y==60){point(4.1);continue;}
            point(z);
            if(x!=70||y!=40)point(z+.002);
            if(x==72&&y>=16&&y<=104)point(1.6);
            if(x==70&&y==70)point(.08);
            if(x==70&&y==90){point(.12);point(4.4);}
        }
        string pcd=Name("路边.pcd");
        Text(pcd,"FIELDS x y z rgb\nSIZE 4 4 4 4\nTYPE F F F U\nCOUNT 1 1 1 1\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        var map=new Map{W=w,H=h,Resolution=.08,Pixels=new byte[w*h],Free=.25,Occ=.65,Occupied=w*h,
            FileName=Path.GetFullPath(Name("路边.pgm")),Text="resolution: 0.08\norigin: [0, 0, 0]\nnegate: 0\noccupied_thresh: 0.65\nfree_thresh: 0.25\n"};
        var a=new Analysis(map,pcd);
        a.Range=RoadFile.Open(a,null);
        var e=new Editor(a);e.Auto();
        int at(int x,int y)=>y*w+x;
        Check(e.Pixels[at(70,31)]==254&&e.Pixels[at(71,31)]==254,"贴地标线被误作植被");
        for(int y=16;y<=104;y++)Check(e.Pixels[at(72,y)]==0,"标线旁墙体误擦");
        foreach(int y in new[]{40,49,60,70,78,80,90})
            Check(e.Pixels[at(70,y)]==0,"路边保护失效，行 "+y);
        Check(e.Pixels[at(69,40)]==0&&e.Pixels[at(69,80)]==0,"缺测或台阶被清掉");
        var p=new Point(70,31);
        e.Stroke(p,p,Tool.Exclude,1);e.Commit();e.SaveRoad();
        var reopen=new Analysis(map,pcd);
        reopen.Range=RoadFile.Open(reopen,null);
        var restored=new Editor(reopen);restored.Auto();
        Check(restored.Pixels[at(70,31)]==0&&restored.Pixels[at(70,20)]==254,"重开后手工排除失效");
        Console.WriteLine("PASS 黄色标线、墙边、疑似植被、缺测及孤立回波、台阶落差、8 cm 障碍、手改重开");
    }
    static void OutdoorPavement() {
        // 墙间窄口把同一坡面分成两片。右端高台与支路一样平整，但有独立高程。
        const int w=252,h=144;
        var points=new List<string>();
        for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
            if(x==35&&y==44)continue;
            double z=.002*x+(x>=204?.20:0);
            int rgb=x>=16&&x<=54&&y>=12&&y<=56?0xd0b49d:
                    x>=70&&x<=108&&y>=12&&y<=50?0x907c68:
                    x>=157&&x<=193&&y>=84&&y<=128?0x688590:
                    x>=16&&x<=54&&y>=78&&y<=116?0x438725:0x909090;
            void point(double dz)=>points.Add(FormattableString.Invariant($"{(x+.5)*.08:F4} {(h-y-.5)*.08:F4} {z+dz:F4} {rgb}"));
            point(0);
            if(x!=35||y!=32)point(.002);
            if(x==148&&(y<68||y>=76))point(1.4);
            if(x==35&&y==26)point(.05);
            if(x==35&&y==38)point(4);
            if(x==35&&y==50)point(-.16);
            if(x==170&&y==45)point(.08);
            if(x==175&&y==92)point(.05);
            if(x==175&&(y==102||y==113)){
                point(.003);point(.004);point(.005);point(-.071);
                if(y==113)point(-.074);
            }
            if(x>=168&&x<=182&&y>=119&&y<=123){point(.12);point(.125);}
        }
        string pcd=Name("铺装.pcd");
        Text(pcd,"FIELDS x y z rgb\nSIZE 4 4 4 4\nTYPE F F F U\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        var map=new Map{W=w,H=h,Resolution=.08,Pixels=new byte[w*h],Free=.25,Occ=.65,Occupied=w*h,Indoor=false,
            FileName=Path.GetFullPath(Name("铺装.pgm")),Text="resolution: 0.08\norigin: [0, 0, 0]\n"};
        var a=new Analysis(map,pcd);
        var e=new Editor(a){High=false};e.Auto();
        bool clear(int x,int y)=>e.Pixels[y*w+x]==254;
        Check(clear(35,21)&&clear(170,75),"暖色铺装或同坡面支路漏识别");
        Check(clear(175,87)&&clear(172,102),"蓝绿色铺装或孤立低尾的邻格漏识别");
        Check(!clear(175,92)&&!clear(175,102)&&!clear(175,113)&&!clear(172,113),"高回波或落差保护失效");
        Check(!clear(90,30)&&!clear(35,95)&&!clear(232,75),"裸土、绿化或高台误擦");
        Check(!clear(148,32)&&!clear(170,45),"墙体或支路低障碍误擦");
        foreach(int y in new[]{26,32,38,44,50})Check(!clear(35,y),"受光区缺测、落差或回波保护失效，行 "+y);
        e.High=true;e.Auto();
        Check(clear(35,38)&&!clear(35,26),"高处投影开关或中间回波判断失效");
        for(int y=119;y<=123;y++)for(int x=168;x<=182;x++)
            Check(!clear(x,y),"重叠的双层路面被自动清理");
        Console.WriteLine("PASS 暖色和蓝绿色铺装、支路、绿化裸土、高台、落差、双层回波与高低障碍");
    }
    static void RepeatedPaving() {
        // 往返轨迹在中段逐渐分离，两端重新重合。在两层之间另放低台，防止只按高度或密度清空。
        const int w=224,h=96;
        foreach(string scene in new[]{"往返","三层","台阶","复制点"}) {
            var map=new Map{W=w,H=h,Resolution=.08,Pixels=new byte[w*h],Free=.25,Occ=.65,Occupied=w*h,Indoor=false,
                FileName=Path.GetFullPath(Name(scene+".pgm")),Text="resolution: 0.08\norigin: [0, 0, 0]\n"};
            string pcd=Name(scene+".pcd");
            using(var data=new MemoryStream())
            using(var writer=new BinaryWriter(data)){
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    if(scene=="往返"&&x==95&&y==65){map.Pixels[y*w+x]=205;map.Occupied--;continue;}
                    void point(double dz,double u,double v) {
                        writer.Write((float)((x+.5+u)*.08));writer.Write((float)((h-y-.5+v)*.08));
                        writer.Write((float)(x*.001+dz));writer.Write(0x929292);
                    }
                    double gap=scene=="台阶" ? (x>=76&&x<=146?.12:0) : .004*Math.Max(0,Math.Min(35,Math.Min(x-54,170-x)));
                    for(int j=0;j<4;j++){
                        double u=scene=="复制点"?0:-.30+.18*j,z=scene=="复制点"?0:.001*j;
                        point(z,u,-u);point(gap+z,u,u);
                        if(scene=="三层"&&j<3)point(gap*.5+z,-u,u);
                    }
                    if(scene!="往返")continue;
                    if(x>=103&&x<119&&y>=30&&y<45){point(.08,.1,.1);point(.082,-.12,-.12);}
                    if(x>=80&&x<=120&&y==84)point(-.115,0,0);
                    if(x==112&&y==10)point(.08,0,0);
                    if(x==112&&y==20)point(1.2,0,0);
                    if(x==96&&y==45)point(4,0,0);
                }
                using(var file=File.Create(pcd)){
                    var header=Encoding.ASCII.GetBytes("FIELDS x y z rgb\nSIZE 4 4 4 4\nTYPE F F F U\nPOINTS "+data.Length/16+"\nDATA binary\n");
                    file.Write(header,0,header.Length);data.Position=0;data.CopyTo(file);
                }
            }
            var e=new Editor(new Analysis(map,pcd)){High=false};e.Auto();
            bool clear(int x,int y)=>e.Pixels[y*w+x]==254;
            if(scene=="台阶"||scene=="复制点"){
                for(int x=80;x<140;x++)Check(!clear(x,56),scene+"被当作往返路面");
                continue;
            }
            for(int x=54;x<=170;x++)Check(clear(x,56),scene+"连续地面中断，列 "+x);
            if(scene!="往返")continue;
            Check(!clear(96,45),"关闭高处投影时误擦");
            e.High=true;e.Auto();
            Check(clear(96,45)&&e.Pixels[65*w+95]==205,"高处投影或缺测格处理异常");
            Check(!clear(112,10)&&!clear(112,20),"夹层孤点或细杆误擦");
            for(int x=80;x<=120;x++)Check(!clear(x,84),"连续低边误擦");
            for(int y=30;y<45;y++)for(int x=103;x<119;x++)Check(!clear(x,y),"双层间低台误擦");
        }
        Console.WriteLine("PASS 往返重叠、三层汇合、重复点、低台、低边、缺测及高处开关");
    }
    static void HtmlPages(){
        string name="彩色 & 样例_align";
        string source=Name(name+".pcd"),loc=Name(name+"_loc.pcd");
        // 不依赖地图或 loc。取非整厘米坐标，防止直接取整或窄整数溢出。
        string points="FIELDS x y z rgb intensity\nSIZE 4 4 4 4 4\nTYPE F F F U F\nPOINTS 2\nDATA ascii\n"+
            "423.003 2 0 16711680 11\n-1 -4.7 3 258 23\n";
        Text(source,points);
        string page=HtmlExport.Save(source);
        string original=File.ReadAllText(page,Encoding.UTF8);
        Check(Path.GetFileName(page)==name+".html"&&Path.GetDirectoryName(page)==HtmlExport.Folder,"原云同名展示文件");
        var payload=original.Split(new[]{"id=\"bin-raw0\">"},StringSplitOptions.None)[1].Split('<')[0];
        using(var input=new MemoryStream(Convert.FromBase64String(payload)))
        using(var zip=new System.IO.Compression.GZipStream(input,System.IO.Compression.CompressionMode.Decompress))
        using(var decoded=new MemoryStream()){
            zip.CopyTo(decoded);
            var p=decoded.ToArray();
            Check(p.Length==32,"应包含两个完整浮点坐标与颜色");
            int x=0,r=0,g=0,b=0;
            for(int i=0;i<2;i++){
                for(int k=0;k<4;k++)x=unchecked(x+(p[i+k*6]<<(8*k)));
                float xx=BitConverter.ToSingle(BitConverter.GetBytes(x),0);
                int color=((r+=p[24+i])&255)<<16|((g+=p[26+i])&255)<<8|((b+=p[28+i])&255);
                Check(xx==423.003f&&color==16711680&&p[30+i]==11||xx==-1&&color==258&&p[30+i]==23,"XYZ 与 RGB、强度必须保持配对");
            }
        }
        File.Copy(source,loc);
        Check(HtmlExport.Save(loc)==page&&Directory.GetFiles(HtmlExport.Folder,"*.html").Length==1,"loc 应解析到原云，重复生成不新增副本");
        string origin=Name("园区_origin.pcd");
        Text(origin,points);
        Check(Path.GetFileName(HtmlExport.Save(origin))=="园区_origin.html"&&
            !HtmlExport.IsOriginal("园区_crop_origin.pcd")&&!HtmlExport.IsOriginal("园区_origin_loc.pcd"),"原云命名或定位云与裁剪云过滤错误");
        var good=File.ReadAllBytes(page);
        File.Copy(Name("斜坡.pcd"),source,true);
        Fails(()=>HtmlExport.Save(source));
        Check(good.SequenceEqual(File.ReadAllBytes(page))&&!Directory.EnumerateFiles(HtmlExport.Folder,"*.tmp").Any(),"缺少真彩时保留上一份完整展示");
        Text(page,"用户页面");Text(source,points);
        Fails(()=>HtmlExport.Save(source));
        Check(File.ReadAllText(page)=="用户页面","不得覆盖其他同名 HTML");
        Console.WriteLine("PASS HTML 独立生成、点色对应、原云匹配、刷新和失败保留");
    }
    static void Terraces() {
        // 两层平台之间有五级楼梯，低处有大厅、细杆和路缘。高空少量回波不能决定整图切片。
        var points=new List<string>{"0 0 -10"}; // 固定原点，让后续回波落在格心。
        for(int y=0;y<132;y++)for(int x=0;x<300;x++){
            double z=x<140?-10:-10+.15*Math.Min(5,(x-140)/5+1);
            if(y>=102)z-=.17;
            void Add(double h)=>points.Add(FormattableString.Invariant($"{(x+.5)*.08:F4} {(y+.5)*.08:F4} {h:F4}"));
            Add(z);Add(z+.003);
            if(x<77)Add(z+5);
            if(x<8)Add(32);
            if(x==55&&y==61)Add(z+.09);
            if(x==201&&y==51)Add(z+.13);
        }
        string source=Name("台阶_align.pcd");
        Text(source,"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nCOUNT 1 1 1\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        var cloud=Cloud.Load(source);
        var p=SliceAdvice.Estimate(cloud).Suggest();
        Check(p.Low< -10.17&&p.High>=6.5&&p.High<32,"漏切低层或跟随高空回波");
        var cut=Slicer.Cut(cloud,p);
        var inputs=Slicer.SaveInitial(cut,source,Name("台阶.pgm"),true);
        var a=inputs.Analyze();
        var e=new Editor(a);e.Auto();
        int At(int x,int y)=>a.Index((float)((x+.5)*.08),(float)((y+.5)*.08));
        bool Free(int x,int y)=>a.Map.IsFree(e.Pixels[At(x,y)]);
        Check(Free(32,45)&&Free(112,45)&&Free(227,45),"顶面覆盖的大厅或独立平台未清理");
        Check(!Free(55,61)&&!Free(201,51),"平台低障碍丢失");
        for(int y=18;y<80;y++)
            Check(!Free(150,y)&&!Free(152,y),"踏步被清空");
        Check(!Free(75,101)||!Free(75,102),"下层路缘消失");
        var trip=new Passage(a.Map,e.Pixels,null,Vehicle.Default).Check(At(112,45),At(227,45));
        Check(!trip.Direct.Clear&&!trip.InBand,"仅凭白格误穿楼梯");
        Console.WriteLine("PASS 高差自适应、大厅、分层平台、台阶禁行、路缘与低障碍");
    }
    static void DiagonalStairs(){
        // 只沿对角线有连续剖面。踏步两端都能拟合平台，但不能用白格跨越台阶。
        var cloud=new Cloud{X=new float[2*220*220],Y=new float[2*220*220],Z=new float[2*220*220]};
        int n=0;
        for(int x=0;x<220;x++)for(int y=0;y<220;y++){
            int along=x+y;
            if(Math.Abs(x-y)>22&&along>=188&&along<244)continue;
            float z=.15f*Math.Min(8,Math.Max(0,(along-180)/8));
            for(int i=0;i<2;i++){
                cloud.X[n]=(x+.5f)*.08f;cloud.Y[n]=(y+.5f)*.08f;
                cloud.Z[n++]=z+(i==1&&x==162&&y==162?.12f:i*.002f);
            }
        }
        Array.Resize(ref cloud.X,n);Array.Resize(ref cloud.Y,n);Array.Resize(ref cloud.Z,n);
        var map=Slicer.Cut(cloud,SliceSettings.Parse(SliceSettings.Template(1)),layered:true).Map;
        map.Layer=1;map.LayerCount=2;map.Indoor=false;
        var a=new Analysis(map,Name("斜梯.pcd"),null,null,null,cloud);
        var e=new Editor(a);e.Auto();
        int At(int x)=>a.Index((x+.5f)*.08f,(x+.5f)*.08f);
        Check(map.IsFree(e.Pixels[At(50)])&&map.IsFree(e.Pixels[At(171)]),"斜梯后的实测平台被漏掉");
        Check(map.IsOccupied(e.Pixels[At(162)])&&map.IsOccupied(e.Pixels[At(110)]),"斜梯平台低障碍或台阶误擦");
        var trip=new Passage(map,e.Pixels,null,Vehicle.Default).Check(At(50),At(171));
        Check(!trip.Direct.Clear&&!trip.InBand,"误连通斜梯两端平台");
        Console.WriteLine("PASS 分层斜梯、平台、低障碍与楼梯禁行");
    }
    static void ChooseBatch(Button trigger,string answer,string batch,bool canReplace=true) {
        using var timer=new Timer{Interval=30};
        bool seen=false;
        Exception failure=null;
        timer.Tick+=(s,e)=>{
            var window=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="重新制图");
            if(window==null)return;
            timer.Stop();seen=true;
            try{
                var buttons=window.Controls.OfType<Button>();
                Check(window.Controls.OfType<Label>().Any(l=>l.Text==batch)&&
                    window.ActiveControl?.Text=="取消"&&buttons.Single(b=>b.Text=="覆盖原有结果").Enabled==canReplace,
                    "批次名称、默认焦点或覆盖保护错误");
                buttons.Single(b=>b.Text==answer).PerformClick();
            }catch(Exception ex){failure=ex;window.Close();}
        };
        timer.Start();trigger.PerformClick();
        var clock=Stopwatch.StartNew();
        while(!seen&&clock.ElapsedMilliseconds<15000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
        if(failure!=null)throw failure;
        Check(seen,"重复制图没有提示");
    }
    static void Layers() {
        // 两条交叉道路共享 XY。上层还有整片顶面，不应当成第三条路。
        var points=new List<string>();
        for(int y=0;y<300;y++)for(int x=0;x<300;x++){
            void Add(double h)=>points.Add(FormattableString.Invariant($"{(x+.5)*.08:F4} {(y+.5)*.08:F4} {h:F4}"));
            if(x>=110&&x<190){
                Add(-5);Add(-4.998);
                if(x==126&&y==135)Add(-4.88);
                if(x==140&&y==170)Add(-3);
            }
            if(y>=110&&y<190&&!(x>=54&&x<59&&y>=145&&y<150)){
                Add(0);Add(.002);Add(3.5);
                if(x==135&&y==135)Add(.12);
            }
        }
        string path=Path.GetFullPath(Name("交叉_align.pcd"));
        Text(path,"FIELDS x y z\nSIZE 4 4 4\nTYPE F F F\nPOINTS "+points.Count+"\nDATA ascii\n"+string.Join("\n",points));
        File.Copy(path,Path.ChangeExtension(path,null)+"_loc.pcd");
        var cloud=Cloud.Load(path);
        var layers=new GroundLayers(cloud);
        Check(layers.Count==2,"楼顶误判或桥下地层丢失");
        var files=layers.Export(cloud,path);
        for(int i=0;i<2;i++){
            string mask=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"roi",Path.GetFileNameWithoutExtension(files[i])+".roi.pgm");
            Check(File.Exists(mask),"未保存与优化图配套的分层范围");
            var expected=Map.Load(mask,null,Map.Load(files[i]).Text).Pixels;
            var a=Inputs.Parse(new[]{files[i],path}).Analyze();
            var m=a.Map;
            Check(expected.SequenceEqual(a.Allowed)&&expected.SequenceEqual(a.Generated)&&
                m.Pixels.Select((v,k)=>!m.IsFree(v)||a.Allowed[k]!=0).All(ok=>ok),"重开优化图后道路范围收缩");
            Check(Math.Abs(m.X/m.Resolution-Math.Round(m.X/m.Resolution))<1e-7&&
                Math.Abs(m.Y/m.Resolution-Math.Round(m.Y/m.Resolution))<1e-7,"分层格线未对齐");
            int At(int x,int y)=>a.Index((float)((x+.5)*.08),(float)((y+.5)*.08));
            bool Occupied(int x,int y)=>m.IsOccupied(m.Pixels[At(x,y)]);
            Check(m.Layer==i+1&&m.LayerCount==2&&m.Text.Contains(Path.GetFileName(files[i]))&&
                File.Exists(TerrainMap.PathFor(files[i]))&&File.Exists(a.Range.FileName),"分层导出文件或重开标记");
            Check(Math.Abs(a.Bottom[At(150,150)]-(i==0?-5:0))<.01&&m.IsFree(m.Pixels[At(150,150)]),"交叉区混入另一层");
            Check(i==0?Occupied(126,135)&&Occupied(140,170):Occupied(135,135),"本层障碍误擦");
            if(i==1){
                byte unknown=m.Pixels[At(56,147)];
                Check(!m.IsFree(unknown)&&!m.IsOccupied(unknown),"缺测区域误判为空闲");
            }
            Check(new Editor(a).Loc==null&&!File.Exists(Path.ChangeExtension(files[i],".pcd")),"整场定位云被误配给单层");
        }
        Check(new GroundLayers(layers.Extract(cloud,1)).Count<2,"单层地面和顶面不应再拆分");
        // 只有局部地板回波的走廊，连续顶板仍不是可单独导出的楼层。
        var hall=new Cloud{X=new float[11000],Y=new float[11000],Z=new float[11000]};
        for(int i=0;i<hall.Count;i++){
            hall.X[i]=i%100*.1f;hall.Y[i]=i/100%80*.1f;hall.Z[i]=i<8000?3:0;
        }
        Check(new GroundLayers(hall).Count<2,"地板缺测导致天花板被提升为独立道路");
        // 露天的第三层横跨中层，最高路面上方没有建筑回波。
        var decks=new Cloud{X=new float[3*60*12],Y=new float[3*60*12],Z=new float[3*60*12]};
        for(int i=0;i<decks.Count;i++){
            int level=i/(60*12);
            decks.X[i]=(level==1?i%12+24:i/12%60)*.5f;
            decks.Y[i]=(level==1?i/12%60:i%12+level*22)*.5f;
            decks.Z[i]=level*6;
        }
        Check(new GroundLayers(decks).Count==3,"露天交叉道路的最高层漏分");
        void Wait(Func<bool> done){
            var clock=Stopwatch.StartNew();
            while(!done()&&clock.ElapsedMilliseconds<15000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
            Check(done(),"分层制图窗口未完成");
        }
        using(var f=new SliceForm(path,false){Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-3500,0)}){
            f.Show();
            var buttons=f.Controls.OfType<Button>();
            var choices=f.Controls.OfType<ListBox>().Single();
            Wait(()=>choices.Visible&&choices.Items.Count==2&&buttons.Any(b=>b.Text=="打开所选层"&&b.Enabled));
            Check(choices.SelectedIndex==0&&!f.Controls.OfType<ComboBox>().Any(c=>c.Visible),"已有地图预览被制图控件覆盖");
            choices.SelectedIndex=1;
            Wait(()=>buttons.Any(b=>b.Text.StartsWith("切换预览")&&b.Text.Contains("L01")&&b.Enabled));
            Check(Map.Saved(path).Count()==2,"预览时重复生成地图");
            buttons.Single(b=>b.Text=="重新制图").PerformClick();
            Wait(()=>buttons.Any(b=>b.Text.Contains("2 层")&&b.Enabled&&b.Visible));
            var export=buttons.Single(b=>b.Text.Contains("2 层"));
            string group=Map.Metadata(files[1]).Batch;
            ChooseBatch(export,"取消",group);
            Wait(()=>export.Enabled);
            Check(Map.Saved(path).Length==2&&!choices.Visible,"取消后生成了重复批次");
            ChooseBatch(export,"另存一份",group);
            Wait(()=>buttons.Any(b=>b.Text.StartsWith("切换预览")&&b.Text.Contains("L02")&&b.Enabled&&b.Visible));
            buttons.Single(b=>b.Text.StartsWith("切换预览")).PerformClick();
            Wait(()=>buttons.Any(b=>b.Text.StartsWith("切换预览")&&b.Text.Contains("L01")&&b.Enabled));
            buttons.Single(b=>b.Text=="打开所选层").PerformClick();
            Wait(()=>f.Result!=null);
            Check(!files.Contains(f.Result.Pgm)&&files.All(File.Exists)&&f.Result.Analyze().Map.Layer==2,
                "窗口分层选择、重开或重复导出失败");
        }
        using(var f=new SliceForm(path,false,true,true,files[1]){Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-3500,0)}){
            f.Show();
            var list=f.Controls.OfType<ListBox>().Single();
            var buttons=f.Controls.OfType<Button>();
            Wait(()=>list.Visible&&buttons.Any(b=>b.Text.Contains("L01")&&b.Enabled));
            Check(list.Items.Count==4&&list.SelectedItem.ToString().EndsWith(Map.Metadata(files[1]).Batch),"返回后未定位原批次和当前层");
            list.SelectedIndex--;
            Wait(()=>buttons.Any(b=>b.Text.Contains("L02")&&b.Enabled));
            buttons.Single(b=>b.Text=="打开所选层").PerformClick();
            Wait(()=>f.Result!=null);
            Check(f.Result.SavedMap&&f.Result.Pgm==files[0]&&f.Result.Pcd==path&&f.Result.Analyze().Map.Layer==1&&Map.Saved(path).Count()==4,
                "返回选层打开了错误批次或重复导出");
        }
        Console.WriteLine("PASS 分层识别、交叉区、顶面排除、低障碍、缺测保护、已有地图预览、返回选层与主动重新导出");
        MapBatch Old()=>MapBatch.Previous(path,2,Map.Metadata(files[1]));
        var original=Old();
        Check(original.Output.SequenceEqual(files)&&original.Conflict(path,2)==null,"选中旧批次 L02 时未找回整批");
        var first=Path.ChangeExtension(original.Initial[0],".yaml");
        var last=Path.ChangeExtension(files[1],".yaml");
        File.AppendAllText(first,"# replace test\n");
        string previous=File.ReadAllText(first);
        using(File.Open(last,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Fails(()=>layers.Export(cloud,path,batch:Old()));
        }
        Check(File.ReadAllText(first)==previous&&Map.Saved(path).Length==4,"跨层替换中断未恢复原批次");
        var edited=Inputs.Parse(new[]{files[0],path}).Analyze().Range;
        edited.Save(true);
        var replaced=layers.Export(cloud,path,batch:Old());
        Check(files.SequenceEqual(replaced)&&File.ReadAllText(first)!=previous&&Map.Saved(path).Length==4&&
            Inputs.Parse(new[]{files[0],path}).Analyze().Range.Automatic,"覆盖未重建原批次或仍沿用手改范围");
        Check(!Directory.EnumerateDirectories(AppDomain.CurrentDomain.BaseDirectory,".GroundBrush-*").Any(),"批次暂存未清理");
        Console.WriteLine("PASS 重新制图取消、整批另存、选中批次覆盖、覆盖重建范围及末层文件占用回退");
    }
    static void Slices() {
        var indoor=SliceSettings.Parse(SliceSettings.Template(0));
        var outdoor=SliceSettings.Parse(SliceSettings.Template(1));
        var pairDir=Path.Combine(Root,"点云");
        Directory.CreateDirectory(pairDir);
        string dense=Path.GetFullPath(Path.Combine(pairDir,"实验_align.pcd")),loc=dense.Replace(".pcd","_loc.pcd");
        File.Copy(Name("斜坡.pcd"),dense);File.Copy(dense,loc);
        Text(Path.Combine(pairDir,"实验_crop.pcd"),"平台");
        Text(dense.Replace(".pcd","_loc2.pcd"),"备用");
        var files=SlicePair.Open(pairDir);
        Check(files.Preferred==dense&&SlicePair.Open(loc).Preferred==dense&&Inputs.Parse(new[]{pairDir}).Pgm==null,"目录配对或候选过滤");
        Check(!SlicePair.Open(dense,true).Both,"单云选择");
        var samples=new Cloud{X=new float[120],Y=new float[120],Z=Enumerable.Range(0,120)
            .Select(i=>i<60?4f:i<100?5.2f:7.3f).ToArray()};
        var elevated=SliceAdvice.Estimate(samples);
        Check(elevated.Preset==0&&Math.Abs(elevated.Suggest().Low-indoor.Low-4)<1e-6,"室内高程修正");
        for(int i=0;i<120;i++)samples.Z[i]=i*.2f;
        Check(SliceAdvice.Estimate(samples).Preset==1,"宽高程室外识别");

        var tiny=new Cloud{X=new[]{-44.45f,-44.3f,-42f,-41.5f,0f,1f},
            Y=new[]{-1f,-.86f,0f,0f,1f,2f},Z=new[]{1f,1f,1f,1f,-2f,2f}};
        var p=new SliceSettings{Low=1,High=1.5,Radius=.5,Neighbors=1,Resolution=.08};
        var cut=Slicer.Cut(tiny,p);
        Check(cut.HeightPoints==4&&cut.Kept==2&&cut.Map.W==2&&cut.Map.H==2&&
            cut.Map.Pixels.SequenceEqual(new byte[]{254,0,0,254}),"半径边界、自身排除、高度下界和上下翻转");
        var destination=Path.ChangeExtension(dense,".pgm");
        var input=Slicer.SaveInitial(cut,dense,destination,false);
        var reopened=Map.Load(input.Pgm);
        Check(reopened.X==tiny.X[0]&&reopened.Pixels.SequenceEqual(cut.Map.Pixels)&&
            reopened.Text.Contains("image: '实验_align.pgm'"),"初版 PGM 和原点精度");
        Fails(()=>Slicer.SaveInitial(cut,dense,destination,false));
        var matched=Inputs.Parse(new[]{loc,input.Pgm,dense,input.Yaml});
        Check(matched.Pcd==dense&&matched.Detail==null,"原云制图重开不能把 loc 当作密集点云");
        var locMap=Path.ChangeExtension(loc,".pgm");
        File.Copy(destination,locMap);
        Check(Inputs.Parse(new[]{pairDir}).Pcd==dense&&Inputs.Parse(new[]{locMap}).Pcd==loc,
            "同一组双图优先原云，仍可单独选择定位云原图");
        File.Copy(destination,Path.Combine(pairDir,"不同场地.pgm"));
        Fails(()=>Inputs.Parse(new[]{pairDir}));
        p.Negative=true;p.Neighbors=0;
        Check(Slicer.Cut(tiny,p).Kept==2,"反选高度与不做半径过滤");
        p.Negative=false;p.Low=4;p.High=6;
        Fails(()=>Slicer.Cut(tiny,p));Fails(()=>SliceSettings.Parse(reopened.Text));
        p.Low=.5;p.High=1.5;p.Pose=new[]{1.0,2,0,0,0,Math.PI/2};
        p=SliceSettings.Parse(p.Yaml());
        var rotated=Slicer.Cut(tiny,p);
        string turn=Name("旋转.pgm");
        Slicer.SaveInitial(rotated,dense,turn,false);
        var pose=Map.Load(turn).SensorPose;
        var projected=SliceSettings.Aligned(tiny,pose);
        Check(Math.Abs(projected.X[1]+2.86)<1e-4&&Math.Abs(projected.Y[1]-45.3)<1e-4&&tiny.X[1]==-44.3f,
            "非零坐标变换回读");
        Console.WriteLine("PASS 切图参数、自动选源、楼层高程、半径和高度、地图方向、非零位姿、配套回读与防覆盖");

        using(var f=new SliceForm(loc,false){Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-3500,0)}){
            f.Show();Application.DoEvents();
            var select=f.Controls.OfType<ComboBox>().Single(c=>c.Items.Count==4);
            var button=f.Controls.OfType<Button>().Single(b=>b.Text=="仅存初版");
            void WaitReady(){
                var sw=Stopwatch.StartNew();
                while(!button.Enabled&&sw.ElapsedMilliseconds<15000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                Check(button.Enabled,"切图窗口预览超时");
            }
            WaitReady();
            var advanced=f.Controls.OfType<Button>().Single(b=>b.Text=="更多参数与保存方式");
            Check(!button.Visible&&!f.Controls.OfType<TextBox>().Any(t=>t.Visible),"初次制图未收起参数");
            advanced.PerformClick();
            var fields=f.Controls.OfType<TextBox>().ToArray();
            Check(button.Visible&&fields.Length==6&&fields.All(t=>t.Visible),"展开参数或保存选项失败");
            fields[0].Text="0.073";advanced.PerformClick();
            Check(!button.Visible&&fields[0].Text=="0.073"&&f.Controls.OfType<Label>().Any(l=>l.Visible&&l.Text.Contains("0.073")),"收起丢失手改参数");
            advanced.PerformClick();
            select.SelectedIndex=2;WaitReady();
            using(var shot=new Bitmap(f.Width,f.Height))f.DrawToBitmap(shot,new Rectangle(Point.Empty,shot.Size));
            var expected=Slicer.Cut(Cloud.Load(dense),outdoor);
            var source=f.Controls.OfType<ComboBox>().Single(c=>c.Items.Count==3);
            source.SelectedIndex=2;WaitReady();
            Check(f.Controls.OfType<Label>().Any(l=>l.Text.StartsWith(Path.GetFileName(loc))),"手动切回定位点云");
            source.SelectedIndex=0;WaitReady();
            button.PerformClick();Application.DoEvents();
            Check(f.Result!=null&&f.SaveOnly&&!f.Optimize&&f.Result.Pcd==dense&&
                Map.Load(f.Result.Pgm).Pixels.SequenceEqual(expected.Map.Pixels),"室外自动原云及仅存初版");
            Check(MapBatch.Next(dense,0).Initial[0]!=f.Result.Pgm,"试切不覆盖原图");
        }
        Console.WriteLine("PASS 切图窗口加载、切换室外、重新预览和仅存初版");
        string raw=Path.Combine(Slicer.Folder,"复测_align.pcd");
        File.Copy(dense,raw);
        string paired=Path.ChangeExtension(raw,null)+"_loc.pcd";
        File.Copy(loc,paired);
        var points=Cloud.Load(raw);
        var initial=Slicer.Cut(points,outdoor);
        using var first=MapBatch.Next(raw,0);
        var saved=first.Generate(initial,raw,points,false,false,null,default);
        string map=first.Output[0],roi=saved.editor.A.Range.FileName;
        Check(saved.input.Pgm==Path.ChangeExtension(raw,".pgm")&&File.Exists(roi)&&
            Inputs.SameCloud(paired,Path.ChangeExtension(map,".pcd"))&&File.Exists(TerrainMap.PathFor(map))&&
            Map.Load(map).Pixels.SequenceEqual(saved.editor.Pixels)&&!saved.editor.Dirty,"单图初次整套保存失败");
        saved.editor.A.Range.Save(true);
        string png=TerrainMap.PathFor(MapBatch.Next(raw,0).Output[0]);
        Text(png,"already exists");
        Check(MapBatch.Next(raw,0).Name=="复测_align_3","新批次未避开既有地形图");
        using(var f=new SliceForm(raw,false){Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-3500,0)}){
            f.Show();
            var buttons=f.Controls.OfType<Button>();
            void Wait(Func<bool> done){
                var clock=Stopwatch.StartNew();
                while(!done()&&clock.ElapsedMilliseconds<15000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                Check(done(),"单图重制窗口未完成");
            }
            Wait(()=>buttons.Any(b=>b.Text=="重新制图"&&b.Enabled));
            buttons.Single(b=>b.Text=="重新制图").PerformClick();
            Wait(()=>buttons.Any(b=>b.Text=="一键生成并优化"&&b.Enabled));
            ChooseBatch(buttons.Single(b=>b.Text=="一键生成并优化"),"覆盖原有结果",first.Name);
            Wait(()=>f.Result!=null);
            Check(f.Result.Pgm==saved.input.Pgm&&f.Output==map&&f.Optimized.A.Range.FileName==roi&&
                Map.Saved(raw).Length==1&&Map.Load(map).Text.Contains("image: '复测_align_ground.pgm'")&&
                f.Result.Analyze().Range.Automatic&&File.ReadAllText(png)=="already exists","重制未更新整套或影响其他批次");
        }
        File.Delete(paired);
        Check(MapBatch.Previous(raw,0,null).Conflict(raw,0)!=null,"定位云缺失仍允许覆盖旧三件套");
        // 后续首页测试会直接打开 map 根目录中的唯一一套地图。
        File.Delete(saved.input.Yaml);File.Delete(saved.input.Pgm);File.Delete(raw);
        Console.WriteLine("PASS 单图一键优化、定位云、初版与优化图配套覆盖、错批次与缺失定位云保护");
    }
    static void Window(string[] files) {
        using(var f=new MainForm(new string[0])) {
            f.ClientSize=new Size(1440,900);
            var handle=f.Handle;
            void Invoke(string method,EventArgs e) {
                typeof(MainForm).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[]{e});
            }
            float dpi=96;
            void Draw(string path=null) {
                using(var image=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)) {
                    image.SetResolution(dpi,dpi);
                    using(var g=Graphics.FromImage(image))Invoke("OnPaint",new PaintEventArgs(g,f.ClientRectangle));
                    if(path!=null)image.Save("validation/"+path+".png",ImageFormat.Png);
                }
            }
            void Mouse(string ev,Point p,MouseButtons b=MouseButtons.Left,int wheel=0) {
                Invoke("OnMouse"+ev,new MouseEventArgs(b,1,p.X,p.Y,wheel));
            }
            void Click(string name) {
                Draw();var p=f.ButtonCenter(name);Mouse("Down",p);Mouse("Up",p);
            }
            void Swipe(Point a,Point b){
                Mouse("Down",a); Mouse("Move",b);Mouse("Up",b);Draw();
            }
            Draw("welcome");
            if(Path.GetFileName(files[0])=="斜坡.pgm") {
                foreach(var ext in new[]{"pcd","pgm","yaml"})File.Copy(Name("斜坡."+ext),Path.Combine("map","斜坡."+ext));
                Click("打开 map 中的地图");
                var timer=Stopwatch.StartNew();
                while(f.Ed==null&&timer.ElapsedMilliseconds<30000){Application.DoEvents();System.Threading.Thread.Sleep(15);}
                Check(f.Ed!=null&&f.View==3&&f.Ed.A.RoadCells>0&&f.Ed.A.AutoCount>0,"首页打开三文件");
                Check(Inputs.Parse(new[]{"map","--single"}).Single,"单点云目录解析");
                Console.WriteLine("PASS 首页直开 map 三件套与单点云参数");
            }
            var previousEditor=f.Ed;
            var obj=new DataObject(DataFormats.FileDrop,files);
            var ev=new DragEventArgs(obj,0,10,10,DragDropEffects.Copy,DragDropEffects.None);
            Invoke("OnDragEnter",ev);
            Check(ev.Effect==DragDropEffects.Copy,"文件拖放未启用");
            Invoke("OnDragDrop",ev);
            var sw=Stopwatch.StartNew();
            while(f.Ed==previousEditor&&sw.ElapsedMilliseconds<60000) {Application.DoEvents();System.Threading.Thread.Sleep(15);}
            Check(f.Ed!=null&&f.Ed!=previousEditor,"地图加载");
            var ed=f.Ed;
            var a=ed.A;
            Draw("overview");
            Click("地形");Draw("terrain");Click("俯视");
            Check(ed.Changed==0&&!ed.Dirty,"切换地形视图不应编辑地图");
            Click("更多工具");
            Click("仅清高处投影");
            Check(ed.Changed==a.HighCount&&ed.Changed>0,"仅清高处投影");
            Click("撤销");Check(ed.Changed==0,"仅清高处后撤销");
            Click("自动清地面");
            Check(ed.Changed==a.AutoCount&&ed.Changed>0,"自动按钮");
            Click("收起工具");
            var restored=new Point(40,40);
            ed.Stroke(restored,restored,Tool.Restore,0);ed.Commit();
            f.FocusOn(40*a.W+40,3);Click("框选残点");
            var c=new Point(f.RightMap.X+f.RightMap.Width/2,f.RightMap.Y+f.RightMap.Height/2);
            Swipe(new Point(c.X-22,c.Y-22),new Point(c.X+22,c.Y+22));
            Check(f.FocusIndex==0&&ed.Changed==a.AutoCount-1,"框选没有预览或提前擦除");
            Invoke("OnKeyDown",new KeyEventArgs(Keys.Escape));
            Check(f.FocusIndex<0&&ed.Changed==a.AutoCount-1,"取消预览改图");
            Invoke("OnKeyDown",new KeyEventArgs(Keys.D9));Swipe(c,c);
            Click("清理选中");Check(ed.Changed==a.AutoCount&&f.FocusIndex<0,"框选残点确认失败");
            Click("撤销");Click("撤销");
            Check(ed.Changed==a.AutoCount,"批量清理及恢复原图的历史记录错误");
            Click("平移");Click("全图");Click("更多工具");
            Mouse("Move",new Point(5,5),MouseButtons.None);
            Draw("clean");
            var first=a.Map.NextOutput();
            Check(Path.GetDirectoryName(first)==Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"output"),
                "保存位置不在 EXE 的 output 内");
            Click("保存 PGM + YAML");
            var firstYaml=Path.ChangeExtension(first,".yaml");
            var savedMap=Map.Load(first);
            Check(savedMap.Pixels.SequenceEqual(ed.Pixels)&&!ed.Dirty&&
                savedMap.Text==a.Map.Text.Replace("image: 斜坡.pgm","image: '"+Path.GetFileName(first)+"'"),
                "保存的栅格或 YAML 不一致");
            string blocked=Path.ChangeExtension(a.Map.NextOutput(),".yaml");
            using(var s=new FileStream(blocked,FileMode.CreateNew)){s.WriteByte(78);}
            string again=a.Map.NextOutput();
            Check(again!=first && Path.ChangeExtension(again,".yaml")!=blocked,"重复保存未跳过同名 YAML");
            Invoke("OnKeyDown",new KeyEventArgs(Keys.Control|Keys.S));
            Check(Map.Load(again).Pixels.SequenceEqual(ed.Pixels)&&File.ReadAllBytes(blocked).SequenceEqual(new byte[]{78})&&
                File.ReadAllText(firstYaml)==savedMap.Text,"快捷键保存覆盖已有结果");
            foreach(string testFile in new[]{first,firstYaml,blocked,again,Path.ChangeExtension(again,".yaml")})
                File.Delete(testFile);
            Console.WriteLine("PASS 一键保存、Ctrl+S、output、YAML 引用和同名保留");
            Click("撤销");Check(ed.Changed==0,"窗口撤销");
            Click("重做");Check(ed.Changed==a.AutoCount,"窗口重做");
            PassageTests.Window(ed);
            Click("树冠复核");Draw();
            Click("残留检查");Draw("review");
            Check((ed.Scan().Count==0)==(f.FocusIndex<0),"残留列表与界面不一致");
            Click("全图");Click("三维旋转");Draw("orbit");
            var p1=new Point(f.LeftMap.X+120,f.LeftMap.Y+100);
            Swipe(p1,new Point(p1.X+90,p1.Y+35));
            Click("俯视");Click("撤销");
            Check(ed.Changed==0,"检查不应修改像素");
            var k=45*a.W+48;
            f.FocusOn(k);Draw();
            var center=new Point(f.RightMap.X+f.RightMap.Width/2,f.RightMap.Y+f.RightMap.Height/2);
            var end=new Point(center.X+40,center.Y-32);
            Click("智能画笔");
            f.Diameter=10;Click("−");
            Swipe(center,center);
            Check(ed.Changed==1&&ed.Pixels[k]==a.Map.Blank,"单格智能画笔扩大到周围格");
            Click("撤销");Click("点选连通");Swipe(center,center);
            Check(ed.Changed>1,"单格档误限制点选连通");
            Click("撤销");Click("智能画笔");Click("＋");
            Check(f.Diameter>0,"未退出单格档");f.Diameter=180;
            Swipe(center,end);int n=ed.Changed;Check(n>0,"智能画笔");
            Click("恢复原图");Swipe(center,end);Check(ed.Changed<n,"恢复画笔");
            Click("智能框选");Swipe(new Point(center.X-100,center.Y-90),new Point(center.X+105,center.Y+80));
            Check(ed.Changed>n,"框选");
            Click("点选连通");Swipe(center,center);Check(ed.Changed>n,"连通点选");
            Click("全图");Mouse("Wheel",center,MouseButtons.None,120);
            Check(f.Zoom>1,"联动缩放");
            Click("全图");Check(f.Zoom==1,"复位");
            string saved=Name("斜坡界面.pgm");
            ed.Save(saved);Check(Map.Load(saved).Pixels.SequenceEqual(ed.Pixels),"界面编辑结果回读");
            dpi=120;Draw();
            int seed=Enumerable.Range(0,a.Class.Length).First(i=>a.Class[i]==Kind.High&&a.Eligible(i));
            f.FocusOn(seed);Draw();
            Click("智能画笔");
            var r=f.RightMap;
            var point=new Point((int)((r.X+r.Width*.5)*1.25),(int)((r.Y+r.Height*.5)*1.25));
            Swipe(point,point);
            Check(ed.Pixels[seed]==a.Map.Blank,"缩放后画笔偏移");
            Click("恢复原图");Click("原图");Swipe(point,point);
            Check(ed.Pixels[seed]==a.Map.Blank,"原图模式下误改");
            Click("编辑图");Swipe(point,point);
            Check(ed.Pixels[seed]==a.Map.Pixels[seed],"125% 显示比例下恢复位置偏移");
            dpi=96;f.ClientSize=new Size(1080,650);Draw();
            Click("道路范围");Draw("compact");
            f.ClientSize=new Size(1440,900);
            f.FocusOn(seed);Click("道路范围");Draw();
            var ctr=new Point(f.RightMap.X+f.RightMap.Width/2,f.RightMap.Y+f.RightMap.Height/2);
            var beforeMask=(byte[])a.Allowed.Clone();
            Click("排除区域");Swipe(ctr,ctr);
            Check(a.Allowed[seed]==0&&ed.ScopeDirty&&f.View==3,"排除区域");
            Click("撤销");Check(a.Allowed.SequenceEqual(beforeMask)&&!ed.ScopeDirty,"撤销范围");
            Click("重做");Check(a.Allowed[seed]==0,"重做范围");
            Click("保存范围");Check(!ed.ScopeDirty,"范围保存");
            var reopened=Inputs.Parse(files).Analyze();
            Check(reopened.Allowed.SequenceEqual(a.Allowed)&&reopened.Range.Origin=="手改范围","重新加载手改范围");
            Click("补选道路");Swipe(ctr,ctr);
            Check(a.Allowed[seed]==255&&ed.ScopeDirty,"补选道路");
            Invoke("OnKeyDown",new KeyEventArgs(Keys.Control|Keys.S));
            Check(!ed.ScopeDirty,"范围 Ctrl+S");
            Click("恢复自动");Check(a.Allowed.SequenceEqual(a.Generated),"恢复自动范围");
            Click("保存范围");Click("地图编辑");Draw("classification");
            Console.WriteLine("PASS 窗口补选、排除、范围历史、保存回读、恢复自动");
            Console.WriteLine("PASS 窗口拖入、双图及三维渲染、自动、树冠、残留定位、笔刷、框选、连通、恢复、撤销重做、缩放和回读");
        }
    }
    [STAThread] static int Main() {
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory("validation");
        try {
            Application.EnableVisualStyles();
            Scene();Indoor();IndoorRamp();P2andBinary();PcdBlocks();Slices();Terraces();DiagonalStairs();Layers();HtmlPages();ExportBundle();
            EdgeEvidence();OutdoorPavement();RepeatedPaving();PassageTests.Synthetic();
            File.Move(Name("斜坡.roi.pgm"),Name("范围.roi.pgm"));
            Window(new[]{Path.GetFullPath(Name("斜坡.pgm")),Path.GetFullPath(Name("斜坡.pcd"))});
            return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
