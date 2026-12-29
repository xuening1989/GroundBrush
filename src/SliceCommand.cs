using System;
using System.IO;
using System.Text;

namespace GroundBrush {
internal static class SliceCommand {
    internal static int Run(string[] args) {
        if(args.Length<3)throw new InvalidDataException("用法：--slice 初版.pgm PCD或目录 [--preset auto|indoor|outdoor|切图.yaml] [--optimize 结果.pgm [--html]] [--single]");
        string preset="auto",final=null;
        bool single=false,html=false;
        for(int i=3;i<args.Length;i++) {
            switch(args[i]){
                case "--single":single=true;break;
                case "--html":html=true;break;
                case "--preset":if(++i>=args.Length)throw new InvalidDataException("缺少模板。");preset=args[i];break;
                case "--optimize":if(++i>=args.Length)throw new InvalidDataException("缺少优化输出名。");final=args[i];break;
                default:throw new InvalidDataException("未知参数 "+args[i]);
            }
        }
        string Target(string path,bool export) {
            string dir=export?Map.OutputFolder:Slicer.Folder;
            if(!path.EndsWith(".pgm",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("输出应为 .pgm 文件。");
            string result=string.IsNullOrEmpty(Path.GetDirectoryName(path))?Path.Combine(dir,path):Path.GetFullPath(path);
            if(Map.Taken(result,export))throw new IOException("目标已存在："+result);
            return result;
        }
        if(html&&final==null)throw new InvalidDataException("同步生成 HTML 需要 --optimize，请用 --html 原始点云.pcd 单独生成展示。");
        string initial=Target(args[1],false);
        if(final!=null){
            final=Target(final,true);
            if(string.Equals(initial,final,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("初版和结果需要不同的文件名。");
        }
        string source=SlicePair.Open(args[2],true).Preferred;
        var pc=Cloud.Load(source,html);
        SliceSettings p;
        bool? indoor=null;
        switch(preset) {
            case "auto":
                var advice=SliceAdvice.Estimate(pc);p=advice.Suggest();
                if(advice.Preset==0)indoor=true;
                break;
            case "indoor":indoor=true;p=SliceSettings.Parse(SliceSettings.Template(0));break;
            case "outdoor":indoor=false;p=SliceSettings.Parse(SliceSettings.Template(1));break;
            default:p=SliceSettings.Parse(File.ReadAllText(preset,new UTF8Encoding(false,true)));break;
        }
        var result=Slicer.Cut(pc,p);
        var inputs=Slicer.SaveInitial(result,source,initial,single,indoor);
        if(final!=null){
            inputs.Prepared=pc;
            var editor=new Editor(inputs.Analyze());
            editor.Auto();editor.Save(final);
            if(html) {
                try{HtmlExport.Save(source,final,prepared:pc);}
                catch(Exception ex){throw new IOException("地图已保存至 "+final+"，HTML 未生成。"+ex.Message,ex);}
            }
        }
        return 0;
    }
}
}
