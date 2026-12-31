using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GroundBrush {
internal sealed class Renderer : IDisposable {
    readonly Editor E;
    readonly Analysis A;
    readonly int[] buffer;
    public Bitmap Photo,Original,Output,Overlay;
    Bitmap terrain;
    internal Bitmap Terrain=>terrain??(terrain=TerrainMap.Render(A));
    public static int RGB(int i)=>unchecked((int)0xff000000)|i;
    public static int Gray(int v)=>RGB(v*0x010101);
    public static Color Green=Color.FromArgb(0,154,117), Blue=Color.FromArgb(24,116,230),
        Red=Color.FromArgb(180,59,54), Amber=Color.FromArgb(231,152,16);
    internal static Bitmap ToBitmap(int w,int h,int[] colors,Bitmap target=null) {
        var result=target??new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        var b=result.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,result.PixelFormat);
        try {Marshal.Copy(colors,0,b.Scan0,w*h);} finally {result.UnlockBits(b);}
        return result;
    }
    public Renderer(Editor ed) {
        E=ed; A=ed.A;
        int w=A.W,h=A.H;
        buffer=new int[w*h];var points=new int[w*h];
        for(int k=0;k<buffer.Length;k++){
            buffer[k]=Gray(A.Map.Pixels[k]);
            if(Analysis.Finite(A.Bottom[k]))points[k]=Tone(A.Colors[k],A.Bottom[k]);
        }
        Original=ToBitmap(w,h,buffer);
        // 俯视显示在稀疏采样之间补色，仅用于看图，分类和编辑只认原始点。
        for(int k=0;k<points.Length;k++) {
            int c=points[k];
            if(c==0) {
                int y=k/w,x=k%w;
                for(int j=Math.Max(0,y-1);j<=Math.Min(h-1,y+1)&&c==0;j++)
                    for(int i=Math.Max(0,x-1);i<=Math.Min(w-1,x+1)&&c==0;i++)c=points[j*w+i];
            }
            buffer[k]=c==0?RGB(0xe8eeef):c;
        }
        Photo=ToBitmap(w,h,buffer);
        Refresh(false);
    }
    internal int Remaining {get;private set;}
    public void RefreshRoad() {
        Remaining=0;
        for(int k=0;k<buffer.Length;k++){
            bool occupied=A.Map.IsOccupied(E.Pixels[k]);
            if(occupied&&A.Allowed[k]!=0)Remaining++;
            int color=A.Allowed[k]==0?
                (A.Generated[k]!=0?0xe99463:occupied?0x253944:0xf2f5f6):
                A.Generated[k]==0?0x6582df:
                A.Class[k]==Kind.High?0x1379ba:
                A.Class[k]==Kind.Ground||A.Class[k]==Kind.Isolated?0x008a70:
                occupied?0xa84536:0x8bdcc2;
            buffer[k]=RGB(color);
        }
        Overlay=ToBitmap(A.W,A.H,buffer,Overlay);
    }
    public void Refresh(bool overlay) {
        int red=Red.ToArgb(), green=Green.ToArgb(),blue=Blue.ToArgb(),orange=Amber.ToArgb();
        for(int i=0;i<buffer.Length;i++) {
            byte v=E.Pixels[i];
            if(!overlay)buffer[i]=Gray(v);
            else if(A.Map.Pixels[i]!=v)
                buffer[i]=E.OverrideAt(i)?RGB(0xb69bec):A.Class[i]==Kind.High?RGB(0x8bb8fa):RGB(0x85d9c6);
            else if(!A.InEditArea(i)&&A.Class[i]!=Kind.Empty)buffer[i]=RGB(0x586977);
            else switch(A.Class[i]) {
                case Kind.Isolated:case Kind.Ground:buffer[i]=green;break;
                case Kind.High:buffer[i]=blue;break;
                case Kind.Solid:buffer[i]=red;break;
                case Kind.Check:buffer[i]=orange;break;
                default:buffer[i]=Gray(A.Map.Negate?255-v:v);break;
            }
        }
        if(overlay)Overlay=ToBitmap(A.W,A.H,buffer,Overlay);
        else Output=ToBitmap(A.W,A.H,buffer,Output);
    }
    static int Tone(int rgb,double z) {
        if(rgb>=0)return RGB(rgb);
        double a=.5+.5*Math.Tanh(z/4);
        return RGB(((int)(40+190*a)<<16)|((int)(110+125*(1-Math.Abs(a-.5)*2))<<8)|(int)(225-155*a));
    }
    // 投影真实 XYZ，按深度缓冲绘制。旋转中心采用当前地图中心附近的拟合路面。
    public Bitmap Orbit(int w,int h,double cx,double cy,double zoom,double yaw,double pitch,bool moving) {
        int[] img=new int[w*h]; float[] depth=new float[img.Length];
        for(int i=0;i<depth.Length;i++){depth[i]=float.NegativeInfinity; img[i]=RGB(0x142632);}
        double z0=0;
        int xi=Math.Max(0,Math.Min((int)cx,A.W-1)), yi=Math.Max(0,Math.Min((int)cy,A.H-1));
        for(int k=0;k<Math.Max(A.W,A.H);k+=5) {
            int ind=-1;
            for(int j=0;j<8;j++) {
                int u=xi+(int)(k*Math.Cos(j*Math.PI/4)),v=yi+(int)(k*Math.Sin(j*Math.PI/4));
                if(u>=0&&u<A.W&&v>=0&&v<A.H&&A.Region[v*A.W+u]>0){ind=v*A.W+u;break;}
            }
            if(ind>=0){z0=A.Floor[ind];break;}
        }
        var pc=A.Points;
        double r=A.R, co=Math.Cos(A.Map.Yaw),si=Math.Sin(A.Map.Yaw);
        double x0=A.OriginX+(cx*co-(A.H-cy)*si)*r,y0=A.OriginY+(cx*si+(A.H-cy)*co)*r;
        double c=Math.Cos(yaw-A.Map.Yaw),s=Math.Sin(yaw-A.Map.Yaw),sp=Math.Sin(pitch),cp=Math.Cos(pitch);
        int hop=Math.Max(1,pc.Count/(moving?320000:2000000));
        int dot=zoom>1?2:1;
        for(int i=0;i<pc.Count;i+=hop) {
            if(A.Cell[i]<0)continue;
            double dx=pc.X[i]-x0,dy=pc.Y[i]-y0,z=pc.Z[i]-z0;
            double lateral=c*dx-s*dy,away=s*dx+c*dy;
            int u=(int)(w*.5+lateral*zoom/r),v=(int)(h*.5-(away*sp+z*cp)*zoom/r);
            if(u<0||v<0||u>w-dot||v>h-dot)continue;
            float d=(float)(-away*cp+z*sp);
            int color=Tone(pc.Color==null?-1:pc.Color[i],pc.Z[i]);
            for(int y=v;y<v+dot;y++)for(int x=u;x<u+dot;x++) {
                int j=y*w+x;
                if(d>depth[j]) {depth[j]=d;img[j]=color;}
            }
        }
        return ToBitmap(w,h,img);
    }
    public void Dispose() {
        Photo?.Dispose();Original?.Dispose();Output?.Dispose();Overlay?.Dispose();terrain?.Dispose();
    }
}
}
