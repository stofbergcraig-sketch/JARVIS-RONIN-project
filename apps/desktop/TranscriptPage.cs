using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // RichEdit remains the document, caret, text selection, search/scroll and
    // accessibility provider. This view formats paragraphs in that document
    // and paints only its visible client area. No chat is scraped or re-parsed.
    internal sealed partial class TranscriptView
    {
        internal class MessageRun
        {
            internal int Length,HeadingLength;
            internal string Speaker;
            internal bool User;
            internal long Entered;
        }

        internal IEnumerable<MessageRun> Runs;
        private float requestedScale=1;
        private Bitmap page;
        private bool paintingPage;
        private readonly Timer appear=new Timer{Interval=16};
        private long recent;
        private MessageRun segment;
        private int segmentStart;
        private long segmentAt;

        // A fade never needs another full WM_PRINTCLIENT for the same word
        // pair. Reuse the already composed visible page for at most that pair.
        // Never cache through text/selection changes, resize, scroll or hiding.
        private long shadedAt;
        private Rectangle shadeBox;
        private Point shadeOrigin;
        private float shadeZoom;
        protected override void OnSelectionChanged(EventArgs e)
        {
            shadedAt=0;
            base.OnSelectionChanged(e);
        }
        protected override void OnTextChanged(EventArgs e)
        {
            shadedAt=0;
            base.OnTextChanged(e);
        }

        private bool CanShade()
        {
            return shadedAt!=0 && shadedAt==segmentAt && page!=null && !Focused &&
                animation!=null && !animation.Enabled && SelectionLength==0 && CanAnimate &&
                ScrollPosition==shadeOrigin && Math.Abs(ZoomFactor-shadeZoom)<.001f;
        }

        private static void ShadePair(Graphics output,Rectangle box,float progress)
        {
            if(progress>=1 || box.Width<=0 || box.Height<=0)return;
            using(var dim=new SolidBrush(Color.FromArgb((int)(116*(1-SurfaceMotion.Ease(progress))),Paper.Card)))
                output.FillRectangle(dim,box);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Paragraph
        {
            internal uint Size,Mask;
            internal ushort Numbering,Effects;
            internal int Start,Right,Offset;
            internal ushort Alignment,TabCount;
            [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]
            internal int[] Tabs;
            internal int Before,After,Line;
            internal short Style;
            internal byte Rule,Level;
            internal ushort Weight,Shading,NumberStart,NumberStyle,NumberTab,BorderSpace,BorderWidth,Borders;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintUpdate
        {
            internal IntPtr Dc;
            internal int Erase,Left,Top,Right,Bottom,Restore,Incremental;
            internal long Reserved0,Reserved1,Reserved2,Reserved3;
        }

        [DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr FormatParagraph(IntPtr hwnd,int msg,IntPtr w,ref Paragraph para);
        [DllImport("user32.dll",ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr BeginPaint(IntPtr hwnd,out PaintUpdate paint);
        [DllImport("user32.dll",ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool EndPaint(IntPtr hwnd,ref PaintUpdate paint);

        private void FormatRange(int at,int count,bool user,bool spacing)
        {
            Select(at,count);
            // RichEdit uses unzoomed twips. Reserve a compact role line and a
            // trailing spacer, keeping all original line endings and offsets.
            var p=new Paragraph {Size=(uint)Marshal.SizeOf(typeof(Paragraph)),Mask=0x01cf,Tabs=new int[32],
                Alignment=(ushort)(user?2:1),Start=user?470:260,Right=user?260:470,
                Rule=(byte)(spacing?4:0),Line=spacing?205:0};
            FormatParagraph(Handle,0x447,IntPtr.Zero,ref p);
        }

        internal void FormatMessage(int start,MessageRun run,Font heading,Font body,Color role,Color ink)
        {
            bool plain=SystemInformation.HighContrast;
            // Replacing the welcome document resets RichEdit's zoom on some
            // Windows builds. Restore the shell scale on that first insert.
            if(start==0 && !plain && Math.Abs(ZoomFactor-requestedScale)>.006f)ZoomFactor=requestedScale;
            FormatRange(start,run.Length,run.User,false);
            SelectionFont=body;
            SelectionColor=plain ? SystemColors.WindowText : ink;
            FormatRange(start,run.HeadingLength,run.User,!plain);
            SelectionFont=heading;
            SelectionColor=plain ? SystemColors.WindowText : role;
            FormatRange(start+run.Length-1,1,run.User,!plain);
        }

        private bool CanAnimate
        {
            get{return Visible && !reduceMotion() && SurfaceMotion.Allowed && IsHandleCreated && !IsDisposed;}
        }

        internal void ShowMessage(MessageRun run,bool animate)
        {
            if(animate && CanAnimate)
            {
                var now=Stopwatch.GetTimestamp();
                long step=Stopwatch.Frequency*38/1000;
                run.Entered=recent=Math.Max(now,Math.Min(now+step,recent+step));
                appear.Start();
            }
            Invalidate();
        }

        internal void ShowSegment(MessageRun run,int index,bool follow)
        {
            if(follow && CanAnimate)
            {
                segment=run;
                segmentAt=Stopwatch.GetTimestamp();
                segmentStart=index;
                appear.Start();
            }
            Invalidate();
        }

        private void AnimateLatest(object sender,EventArgs args)
        {
            if(CanShade() && SurfaceMotion.Progress(segmentAt,105)<1)
            {
                Invalidate(shadeBox);
                return;
            }
            if(!CanAnimate || (SurfaceMotion.Progress(recent,SurfaceMotion.Message)>=1 &&
                SurfaceMotion.Progress(segmentAt,105)>=1))FinishAnimation();
            Invalidate();
        }

        internal void FinishAnimation()
        {
            if(appear==null)return;
            appear.Stop();
            if(Runs!=null)foreach(var r in Runs)r.Entered=0;
            segment=null;
            shadedAt=segmentAt=recent=0;
        }

        private void ReleasePage()
        {
            if(page!=null){page.Dispose();page=null;}
        }

        protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified)
        {
            // Capture before RichEdit reflows. A normal resize, pin/fold or
            // mode change must neither strand new replies nor steal a Find hit.
            bool reflow=animation!=null && IsHandleCreated && !Disposing && !IsDisposed &&
                Visible && (Width!=width || Height!=height) && TextLength>0;
            bool follow=reflow && SelectionLength==0 && IsFollowingLatest;
            int anchor=reflow && !follow ? GetCharIndexFromPosition(new Point(ClientSize.Width/2,0)) : -1;
            int oldY=anchor>=0 ? GetPositionFromCharIndex(anchor).Y : 0;
            if(reflow)StopScroll();
            base.SetBoundsCore(x,y,width,height,specified);
            if(!reflow || IsDisposed || !IsHandleCreated || ClientSize.Height<8 || ClientSize.Width<8)return;
            if(follow)FollowEnd();
            else if(anchor>=0 && anchor<TextLength)
            {
                int shift=GetPositionFromCharIndex(anchor).Y-oldY;
                if(shift!=0)ScrollPosition=new Point(0,Math.Max(0,ScrollPosition.Y+shift));
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            FinishAnimation();
            ReleasePage();
            base.OnSizeChanged(e);
        }

        internal void AdjustForSurface(float factor)
        {
            float target=SystemInformation.HighContrast?1f:Math.Max(.77f,Math.Min(1.33f,factor));
            requestedScale=target;
            if(!IsHandleCreated || Math.Abs(ZoomFactor-target)<.006f)return;
            bool follow=IsFollowingLatest && SelectionLength==0;
            int anchor=GetCharIndexFromPosition(new Point(ClientSize.Width/2,0));
            int y=GetPositionFromCharIndex(anchor).Y;
            ZoomFactor=target;
            if(follow)FollowEnd();
            else if(TextLength!=0)ScrollPosition=new Point(0,Math.Max(0,ScrollPosition.Y+GetPositionFromCharIndex(anchor).Y-y));
        }

        internal void FollowEnd()
        {
            Select(TextLength,0);
            ScrollToCaret();
        }

        // WM_PRINT uses only this control's own client DC. Never take a screen
        // capture. Reuse one pixel buffer per view and release it on hiding.
        private bool PaintPage(ref Message message)
        {
            const int Paint=0x0f,Print=0x317,PrintClient=0x318;
            bool paint=message.Msg==Paint;
            if(paintingPage || (!paint && message.Msg!=Print && message.Msg!=PrintClient) ||
                Runs==null || IsDisposed || Disposing || !IsHandleCreated || SystemInformation.HighContrast ||
                (Controls.Count!=0 && Controls[0].Visible) || TextLength==0 || ClientSize.Width<8 || ClientSize.Height<8 ||
                (long)ClientSize.Width*ClientSize.Height>12000000)return false;
            if(message.Msg==Print && (message.LParam.ToInt64() & 4)==0)return false;
            var handle=Handle;
            bool begin=paint && message.WParam==IntPtr.Zero;
            PaintUpdate update=new PaintUpdate();
            paintingPage=true;
            try
            {
                if(message.Msg==Print)base.WndProc(ref message); // native frame/scrollbar
                IntPtr dc=begin ? BeginPaint(handle,out update) : message.WParam;
                if(dc==IntPtr.Zero)return false;
                if(begin && (update.Bottom<=update.Top || update.Right<=update.Left))return true;
                if(begin && CanShade() && SurfaceMotion.Progress(segmentAt,105)<1)
                {
                    using(var output=Graphics.FromHdc(dc))
                    {
                        var area=Rectangle.FromLTRB(update.Left,update.Top,update.Right,update.Bottom);
                        output.DrawImage(page,area,area,GraphicsUnit.Pixel);
                        ShadePair(output,shadeBox,SurfaceMotion.Progress(segmentAt,105));
                    }
                    return true;
                }
                shadedAt=0;
                if(page==null)
                {
                    // Keep the real control usable under GDI/memory pressure.
                    try {page=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppRgb);}
                    catch(OutOfMemoryException)
                    {
                        var native=Message.Create(handle,PrintClient,dc,new IntPtr(4|8));
                        base.WndProc(ref native);
                        return true;
                    }
                }
                using(var g=Graphics.FromImage(page))
                {
                    g.Clear(Paper.Ground);
                    var buffer=g.GetHdc();
                    try
                    {
                        var copy=Message.Create(handle,PrintClient,buffer,new IntPtr(4|8));
                        base.WndProc(ref copy);
                    }
                    finally{g.ReleaseHdc(buffer);}
                    using(var output=Graphics.FromHdc(dc))ComposePage(g,output);
                }
                message.Result=IntPtr.Zero;
                return true;
            }
            finally
            {
                if(begin)EndPaint(handle,ref update);
                paintingPage=false;
            }
        }

        private void ComposePage(Graphics g,Graphics output)
        {
            int index=0,selected=SelectionStart,length=SelectionLength,characters=TextLength;
            int w=page.Width,h=page.Height;
            float scale=DeviceDpi/96f*ZoomFactor;
            int pad=Math.Max(4,(int)Math.Round(scale*11)),gap=Math.Max(3,(int)Math.Round(scale*8));
            int radius=(int)(scale*17);
            bool animate=appear.Enabled && length==0 && CanAnimate;
            int drawn=0;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            foreach(var run in Runs)
            {
                int start=index;
                int body=start+run.HeadingLength;
                index+=run.Length;
                if(index>characters || body>=index-1)break;
                var first=GetPositionFromCharIndex(body);
                if(first.Y-gap>h)break;
                var after=GetPositionFromCharIndex(index-1);
                if(after.Y+gap<0)continue;
                var last=GetPositionFromCharIndex(index-2);
                var before=GetPositionFromCharIndex(start);
                // The original speaker is still present for AT, Find, Ctrl+A
                // and native copy. In reading view its role is conveyed by side.
                if(first.Y>before.Y)
                {
                    // A fixed line can paint its ascenders just above the
                    // paragraph. Clear inside the inter-message gutter only.
                    g.FillRectangle(Brushes.Black,0,before.Y-3,w,first.Y-before.Y+3);
                    if(length>0 && selected<body && selected+length>start)
                    {
                        string name=run.Speaker;
                        using(var f=new Font(Font.FontFamily,Math.Max(7,(first.Y-before.Y)*.70f),FontStyle.Bold,GraphicsUnit.Pixel))
                            TextRenderer.DrawText(g,name,f,new Rectangle(pad,before.Y,w-2*pad,first.Y-before.Y),
                                SystemColors.HighlightText,SystemColors.Highlight,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|
                                (run.User?TextFormatFlags.Right:TextFormatFlags.Left));
                    }
                }
                int left=run.User ? first.X-pad : 1;
                int right=run.User ? w-2 : last.X+pad;
                if(last.Y!=first.Y)
                {
                    left=run.User?Math.Max(1,pad*2):1;
                    right=run.User?w-2:Math.Max(12,w-pad*2);
                }
                left=Math.Max(1,Math.Min(w-4,left));
                right=Math.Min(w-2,Math.Max(left+2,right));
                int top=first.Y-gap, bottom=after.Y+gap;
                if(bottom<=top+1)continue;
                var rect=Rectangle.FromLTRB(left,top,right,bottom);
                using(var path=Glass.Round(rect,radius*2))
                using(var fill=new SolidBrush(Color.FromArgb(run.User?26:13,Color.White)))
                {
                    g.FillPath(fill,path);
                    if(!run.User)using(var pen=new Pen(Color.FromArgb(43,HermesTheme.Current.Accent),Math.Max(1,.92f*scale)))g.DrawPath(pen,path);
                }

                if(animate && run==segment)
                {
                    float t=SurfaceMotion.Progress(segmentAt,105);
                    if(t<1 && segmentStart>=body && segmentStart<index-2)
                    {
                        Point edge=GetPositionFromCharIndex(segmentStart);
                        if(edge.X>=0 && edge.X<w && edge.Y>=0 && edge.Y<h && after.Y>edge.Y && edge.X<right-pad)
                        {
                            var box=Rectangle.FromLTRB(edge.X,edge.Y,right-pad,Math.Min(h,after.Y));
                            // While an entrance is also in flight its transformed
                            // image includes the mask. Do not cache that frame.
                            if(drawn!=0 || SurfaceMotion.Progress(recent,SurfaceMotion.Message)<1 ||
                                Focused || animation.Enabled)ShadePair(g,box,t);
                            else
                            {
                                shadeBox=box;
                                shadeOrigin=ScrollPosition;
                                shadeZoom=ZoomFactor;
                                shadedAt=segmentAt;
                            }
                        }
                    }
                }
                if(!animate || run.Entered==0 || bottom-top>h || top<0 || bottom>h)continue;
                float progress=Math.Max(0,SurfaceMotion.Progress(run.Entered,SurfaceMotion.Message));
                if(progress>=1)continue;
                float ease=SurfaceMotion.Ease(progress);
                int y0=Math.Max(drawn,top-1),y1=Math.Min(h,bottom+2);
                if(y1<=y0)continue;
                if(y0>drawn)output.DrawImage(page,new Rectangle(0,drawn,w,y0-drawn),0,drawn,w,y0-drawn,GraphicsUnit.Pixel);
                int lift=(int)Math.Round(9*scale*(1-ease));
                int bias=(run.User?1:-1)*(int)Math.Round(13*scale*(1-ease));
                int dx=(int)Math.Round(rect.Width*.02f*(1-ease));
                int dy=(int)Math.Round(rect.Height*.02f*(1-ease));
                var dest=Rectangle.FromLTRB(left-1+dx+bias,y0+dy+lift,right+1-dx+bias,y1-dy+lift);
                int end=Math.Min(h,Math.Max(y1,dest.Bottom));
                output.FillRectangle(Brushes.Black,0,y0,w,end-y0);
                using(var colours=new ImageAttributes())
                {
                    var matrix=new ColorMatrix();
                    matrix.Matrix00=matrix.Matrix11=matrix.Matrix22=ease;
                    colours.SetColorMatrix(matrix);
                    if(dest.Width>0 && dest.Height>0)
                        output.DrawImage(page,dest,left-1,y0,rect.Width+2,y1-y0,GraphicsUnit.Pixel,colours);
                }
                drawn=end;
            }
            if(drawn==0)
            {
                output.DrawImageUnscaled(page,0,0);
                if(shadedAt!=0)ShadePair(output,shadeBox,SurfaceMotion.Progress(segmentAt,105));
            }
            else if(drawn<h)output.DrawImage(page,new Rectangle(0,drawn,w,h-drawn),0,drawn,w,h-drawn,GraphicsUnit.Pixel);
        }
    }
}
