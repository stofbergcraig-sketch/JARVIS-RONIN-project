using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal static class StudyTurntable
    {
        internal const int LoopMs=4800;
        internal const float Tilt=.45f,Exploded=.64f;
        internal static float Angle(WorkshopStudy source,int frame,int count)
        {
            float start=source.Design!=null && source.Design.Kind=="bracket"?2.52f:.65f;
            return start+(float)(2*Math.PI*frame/count);
        }
        // GIF timestamps are whole hundredths of a second. Round the cumulative
        // boundaries so the loop takes the same time in all three presets.
        internal static int At(int frame,int count)
        { return (LoopMs/10*frame+count/2)/count; }

        // GDI+ encodes a single indexed frame at a time. Assemble those
        // image blocks with an explicit loop and delay, so memory doesn't
        // grow with frame count and there's no external encoder to install.
        private static void AddFrame(Stream output,Bitmap indexed,int delay)
        {
            using(var buffer=new MemoryStream())
            {
                indexed.Save(buffer,ImageFormat.Gif);
                byte[] bytes=buffer.GetBuffer();
                int length=checked((int)buffer.Length);
                if(length<20 || bytes[0]!='G' || bytes[1]!='I' || bytes[2]!='F' || bytes[length-1]!=0x3B)
                    throw new InvalidDataException("Couldn’t encode frame.");
                int table=(bytes[10]&128)!=0?3*(2<<(bytes[10]&7)):0;
                int at=13+table;
                while(at<length && bytes[at]==0x21)
                {
                    at+=2;while(at<length && bytes[at]>0)at+=bytes[at]+1;at++;
                }
                if(at+10>=length || bytes[at]!=0x2C)throw new InvalidDataException("Missing frame.");
                var control=new byte[]{0x21,0xf9,4,4,(byte)delay,0,0,0};
                output.Write(control,0,control.Length);
                output.Write(bytes,at,9);
                int packed=bytes[at+9];
                if((packed&128)==0)
                {
                    if(table==0)throw new InvalidDataException("Missing frame colours.");
                    output.WriteByte((byte)((packed&0x78)|128|(bytes[10]&7)));
                    output.Write(bytes,13,table);
                }
                else output.WriteByte((byte)packed);
                output.Write(bytes,at+10,length-at-11);
            }
        }

        internal static void Write(Stream output,WorkshopStudy source,int width,int frames,bool exploded,CancellationToken stop,Action<int> progress)
        {
            if(width<160 || width>960 || width%16!=0 || frames<12 || frames>96 || source.Sketch)throw new InvalidDataException("Choose a supported turntable size.");
            stop.ThrowIfCancellationRequested();
            int height=width*3/4;
            var camera=new StudyFrame(width,height);
            var pixels=new byte[width*height];
            using(var writer=new BinaryWriter(output,Encoding.ASCII,true))
            using(var bitmap=new Bitmap(width,height,PixelFormat.Format8bppIndexed))
            {
                var palette=bitmap.Palette;
                Array.Copy(StudyFrame.Lights,palette.Entries,256);
                bitmap.Palette=palette;
                writer.Write(Encoding.ASCII.GetBytes("GIF89a"));
                writer.Write((ushort)width);writer.Write((ushort)height);
                writer.Write(new byte[]{0x70,0,0,0x21,0xff,11});
                writer.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                writer.Write(new byte[]{3,1,0,0,0});writer.Flush();
                for(int k=0;k<frames;k++)
                {
                    stop.ThrowIfCancellationRequested();
                    camera.Render(source,Angle(source,k,frames),Tilt,1,exploded?Exploded:0,-1,-1,true,stop);
                    camera.Pixels(pixels);
                    stop.ThrowIfCancellationRequested();
                    var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format8bppIndexed);
                    try {Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}
                    finally{bitmap.UnlockBits(data);}
                    AddFrame(output,bitmap,At(k+1,frames)-At(k,frames));
                    if(progress!=null)progress(k+1);
                }
                stop.ThrowIfCancellationRequested();
                writer.Write((byte)0x3B);
            }
        }
    }
}
