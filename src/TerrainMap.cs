using System;
using System.Drawing;
using System.IO;

namespace GroundBrush {
// 只读实测高度。颜色和高差线索不参与占用判断，也不填补无回波格。
internal static class TerrainMap {
    internal static string PathFor(string pgm,string folder=null)=>Path.Combine(
        folder??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"terrain"),Path.GetFileNameWithoutExtension(pgm)+".png");

    static readonly int[] palette={0x7da6d3,0x81c9da,0x8ad5c9,0xc3deb5,0xf5dfa8};
    static int Shade(double t,double light) {
        int i=Math.Min((int)t,palette.Length-2);
        double mix=t-i;
        int Channel(int shift) {
            int a=(palette[i]>>shift)&255,b=(palette[i+1]>>shift)&255;
            return Math.Min(255,(int)((a+(b-a)*mix)*light));
        }
        return Renderer.RGB((Channel(16)<<16)|(Channel(8)<<8)|Channel(0));
    }
    internal static Bitmap Render(Analysis a) {
        int w=a.W,h=a.H;
        float min=float.PositiveInfinity,max=float.NegativeInfinity;
        for(int k=0;k<a.Floor.Length;k++) {
            float f=a.Floor[k];
            if(!Analysis.Finite(f)||Math.Abs(a.Bottom[k]-f)>.05)continue;
            min=Math.Min(min,f);max=Math.Max(max,f);
        }
        if(min>max)foreach(float z in a.Bottom)if(Analysis.Finite(z)){
            min=Math.Min(min,z);max=Math.Max(max,z);
        }
        double span=Math.Max(1,max-min),baseZ=(min+max-span)*.5;
        var pixels=new int[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int k=y*w+x;
            float z=a.Bottom[k];
            if(!Analysis.Finite(z)){pixels[k]=Renderer.RGB(0xf3f6f8);continue;}
            int same=0,seen=0;
            bool edge=false;
            for(int v=Math.Max(0,y-1);v<=Math.Min(y+1,h-1);v++)
                for(int u=Math.Max(0,x-1);u<=Math.Min(x+1,w-1);u++) {
                    int b=v*w+u;
                    if(k==b||!Analysis.Finite(a.Bottom[b]))continue;
                    double dz=z-a.Bottom[b];seen++;
                    if(Math.Abs(dz)<.045)same++;
                    if((x==u||y==v)&&dz>.08&&dz<.26)edge=true;
                }
            if(edge&&same>=2&&seen>=4){pixels[k]=Renderer.RGB(0xd1520f);continue;}
            if(same<2||same*2<seen){pixels[k]=Renderer.RGB(0x344c5e);continue;}
            int c=a.Colors[k];
            double luma=c<0?128:((c>>16)*.299+((c>>8)&255)*.587+(c&255)*.114);
            double level=Math.Max(0,Math.Min(1,(z-baseZ)/span));
            pixels[k]=Shade(level*(palette.Length-1),.87+.001*luma);
        }
        return Renderer.ToBitmap(w,h,pixels);
    }
}
}
