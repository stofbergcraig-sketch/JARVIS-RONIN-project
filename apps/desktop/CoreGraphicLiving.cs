using RoninIdentity = Hermes.Core.RoninIdentity;

using System;
using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class CoreGraphic
    {
        private readonly Stopwatch intro = new Stopwatch();
        private string[] diagnostics;
        private float playful, quiet, angry, curious, excited, ripple, playback = -1;
        private double expressionTime;
        private int expression;
        internal const int Angry = -2, Sad = -1, Neutral = 0, Happy = 1, Curious = 2, Excited = 3;
        internal static readonly int[] Emotions = { Angry, Sad, Happy, Curious, Excited };
        internal static string EmotionName(int mood)
        {
            switch (mood)
            {
                case Angry: return "Angry";
                case Sad: return "Sad";
                case Happy: return "Happy";
                case Curious: return "Curious";
                case Excited: return "Excited";
                default: return "Neutral";
            }
        }
        internal int Emotion { get { return expression; } }
        private float MoodStrength { get { return Math.Min(1, quiet + playful + angry + curious + excited); } }
        internal Func<float> ReadPulse;
        internal bool ToolActive {get; private set;}
        private int workTotal,workCount;
        internal int VisibleSteps {get{return workCount;}}
        internal void ReportJob(bool busy,int total,int done)
        {
            if(!busy||total<1||total>12)total=done=0;
            done=Math.Max(0,Math.Min(total,done));
            if(busy==ToolActive&&total==workTotal&&done==workCount)return;
            ToolActive=busy;workTotal=total;workCount=done;Invalidate();
        }
        private void DrawJobSteps(Graphics g,Color tint,bool contrast)
        {
            if(!ToolActive||workTotal==0||windowSizing||HasAttachment)return;
            using(var pen=new Pen(tint,1.6f))
            {
                float step=88f/workTotal;
                for(int i=0;i<workTotal;i++)
                {
                    pen.Width=i<workCount?2.5f:1.3f;
                    pen.Color=i<workCount||contrast?tint:Color.FromArgb(86,tint);
                    g.DrawArc(pen,-103,-103,206,206,226+i*step,step-3);
                }
            }
        }
        private bool introPrimed;
        internal bool Booting { get { return introPrimed || intro.IsRunning; } }
        private const string ResetMood = @"\b(?:(?:not|no longer)\s+(?:feeling\s+)?(?:(?:very|really|quite|so|a bit|rather)\s+)*(?:stressed|angry|sad|tired|anxious|upset|happy|worried|frustrated|curious|intrigued|inquisitive|excited|thrilled|buzzing)|fine now|better now|back to normal|reset mood)\b" +
            @"|\A\s*(?:(?:hey,? )?" + RoninIdentity.Key + @"[,!.]? )?(?:(?:i['’]m |i am )?(?:feeling )?|i feel )(?:neutral|good)(?: now| again)?[.?!]*\s*\z";

        internal static int Tone(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            if (Regex.IsMatch(text, ResetMood, RegexOptions.IgnoreCase)) return 0;
            if (Regex.IsMatch(text, @"\b(angry|furious|fuming|annoyed|livid|irritated|mad at|fed up)\b", RegexOptions.IgnoreCase)) return Angry;
            if (Regex.IsMatch(text, @"\b(tired|stressed|exhausted|anxious|frustrated|upset|struggling|worried|overwhelmed|sad|nervous|feeling down|rough day)\b", RegexOptions.IgnoreCase)) return Sad;
            // Only explicit first-person cues or a standalone mood. A request
            // about a curious animal or an excited character is not a self-report.
            const string cueWords = @"(?<cue>curious|intrigued|inquisitive|excited|thrilled|buzzing)";
            var feeling = Regex.Match(text, @"(?:\b(?:i['’]m|i am|i feel|i['’]ve been)\s+(?:feeling\s+)?|\Afeeling\s+)" +
                @"(?:(?:very|really|quite|so|a bit|rather)\s+)*" + cueWords + @"\b|\A" + cueWords + @"[.!?]*\s*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (feeling.Success)
            {
                var cue = feeling.Groups["cue"].Value.ToLowerInvariant();
                return cue == "excited" || cue == "thrilled" || cue == "buzzing" ? Excited : Curious;
            }
            if (Regex.IsMatch(text, @"\b(fun(ny)?|jokes?|amuse|laugh|cheer|brilliant|haha|hilarious|happy|delighted|fantastic)\b", RegexOptions.IgnoreCase)) return Happy;
            return Neutral;
        }

        internal void ReactTo(string text)
        {
            int tone = Tone(text);
            // A wake word or ordinary follow-up should not erase the user's last cue.
            if (tone == Neutral && !Regex.IsMatch(text ?? "", ResetMood, RegexOptions.IgnoreCase))
            {
                EndIntro();
                return;
            }
            ShowEmotion(tone);
        }

        internal void ShowEmotion(int tone)
        {
            EndIntro();
            expression = tone;
            expressionTime = 45;
            BlendMood(CanRotateOrb() ? .24f : 1f);
            Invalidate();
        }

        private void BlendMood(float f)
        {
            playful += ((expression == Happy ? 1 : 0) - playful) * f;
            quiet += ((expression == Sad ? 1 : 0) - quiet) * f;
            angry += ((expression == Angry ? 1 : 0) - angry) * f;
            curious += ((expression == Curious ? 1 : 0) - curious) * f;
            excited += ((expression == Excited ? 1 : 0) - excited) * f;
            goldBands.Warmth = quiet;
            goldBands.SetMaterial(Design, quiet, playful, angry, curious, excited, Colour);
        }

        internal void InterruptRipple()
        {
            EndIntro();
            if (!reduceMotion && !freezeOrb) ripple = 1;
        }

        // Never consume the reveal during initial layout, a cold shader
        // load or a slow startup check. Frame one starts the existing clock.
        internal void PrepareIntro(string[] checks)
        {
            if(reduceMotion || HasAttachment || !DesktopButton.SurfaceMotionEnabled || checks.Length==0)return;
            diagnostics=checks;
            introPrimed=true;
        }

        internal void StartIntro(params string[] checks)
        {
            if (!CanAnimate() || !DesktopButton.SurfaceMotionEnabled || HasAttachment || checks.Length == 0) return;
            introPrimed=false;
            diagnostics = checks;
            intro.Restart();
            UpdateAnimation();
            Invalidate();
        }

        internal void UpdateIntro(string[] checks)
        {
            if(!Booting||checks==null||checks.Length==0)return;
            diagnostics=checks;Invalidate();
        }
        internal void EndIntro()
        {
            if (!Booting) return;
            introPrimed=false;
            intro.Reset();
            goldBands.Assembly = 1;
            Invalidate();
        }

        private void AdvanceLiving(double dt)
        {
            if (Booting && (intro.Elapsed.TotalSeconds >= 6.25 || HasAttachment || reduceMotion)) EndIntro();
            if (freezeOrb || reduceMotion) return;
            float f = (float)(1 - Math.Exp(-dt * 4));
            bool listen = activity == CoreActivity.Listening || activity == CoreActivity.Recording;
            bool think = activity == CoreActivity.Thinking || activity == CoreActivity.Working;
            float level = ReadPulse != null && activity == CoreActivity.Speaking ? ReadPulse() : -1;
            // The level meter is non-blocking. A busy sample or the gap between
            // audio chunks should not snap the glass to an unrelated brightness.
            if (level >= 0 || playback >= 0)
            {
                // A lost sample can decay smoothly. It must never manufacture an
                // audio envelope during a silent gap or while preparing speech.
                if (playback < 0) playback = 0;
                playback += (Math.Max(0,Math.Min(1,level)) - playback) * (float)(1 - Math.Exp(-dt * (level<0?9:19)));
            }
            if (activity == CoreActivity.Idle || activity == CoreActivity.Wake || activity == CoreActivity.Muted)
                expressionTime -= dt;
            if (expressionTime <= 0) expression = 0;
            BlendMood(f);
            goldBands.Focus += ((think ? 1 : 0) - goldBands.Focus) * f;
            goldBands.Gather += ((listen ? 1 : 0) - goldBands.Gather) * f;
            double speedup = .18 + .95 * goldBands.Focus + .28 * playful + .64 * Math.Max(0, playback)
                + musicPulse * .8 - .32 * quiet + angry * .8 + curious * .54 + excited * 1.14;
            goldBands.Flow = (goldBands.Flow + dt * speedup) % (2 * Math.PI);
            ripple = Math.Max(0, ripple - (float)dt * 1.75f);
        }

        private void DrawTemper(Graphics g)
        {
            if (!reduceMotion && ripple > 0)
                using (var pen = new Pen(Color.FromArgb((int)(215 * ripple),HermesTheme.Apricot),1.1f))
                    Ring(g, pen, 104 - 71 * ripple);
            float mood = MoodStrength;
            if (mood > .02f)
            {
                var tint = goldBands.InnerLight;
                float wave = reduceMotion ? 0 : (float)Math.Sin(goldBands.Flow * 2);
                using (var rim = new Pen(Color.FromArgb((int)(210 * mood),tint),1.3f))
                {
                    float r = GoldenOrbit ? 37 : 27;
                    Ring(g, rim, r + 1.5f * wave);
                    rim.Color = Color.FromArgb((int)(100 * mood),tint);
                    Ring(g, rim, r + 4 + wave * 2);
                }
            }
            if (curious > .025f || excited > .025f) DrawMoodLights(g, reduceMotion ? 0 : goldBands.Flow);
            if (playful < .04f || reduceMotion) return;
            using (var glint = new SolidBrush(Color.White))
            for (int i=0; i<8; i++)
            {
                double a = i * 2.4 + goldBands.Flow;
                float t = (float)Math.Pow(.5 + .5 * Math.Sin(5*a+i), 5) * playful;
                glint.Color = Color.FromArgb((int)(245 * t),HermesTheme.Current.Glint);
                float x = (float)Math.Cos(a) * (38 + 4*i), y = (float)Math.Sin(a) * (38 + 4*i);
                g.FillEllipse(glint,x-3*t,y-.45f,t*6,.9f);
                g.FillEllipse(glint,x-.45f,y-3*t,.9f,t*6);
            }
        }

        private void DrawMoodLights(Graphics g, double phase)
        {
            var state = g.Save();
            using (var line = new Pen(Color.White, 1.35f))
            using (var light = new SolidBrush(Color.White))
            {
                if (curious > .025f)
                {
                    // Two moving points trace intersecting, tilted ellipses.
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var axis = g.Save();
                        g.RotateTransform(side * 34);
                        double a = phase * side * 2 + (side < 0 ? Math.PI : 0);
                        line.Color = Color.FromArgb((int)(195 * curious), 131, 220, 255);
                        g.DrawArc(line, -66, -28, 132, 56, (float)(a * 180 / Math.PI) - side * 86, side * 86);
                        float x = 66 * (float)Math.Cos(a), y = 28 * (float)Math.Sin(a);
                        light.Color = Color.FromArgb((int)(68 * curious), 84, 180, 255);
                        g.FillEllipse(light, x-7, y-7, 14, 14);
                        light.Color = Color.FromArgb((int)(245 * curious), 220, 249, 255);
                        g.FillEllipse(light, x-2.6f, y-2.6f, 5.2f, 5.2f);
                        g.Restore(axis);
                    }
                }
                if (excited > .025f)
                {
                    // Stagger the sparks so the cycle wraps without a visible jump.
                    for (int i = 0; i < 16; i++)
                    {
                        double cycle = phase / (2 * Math.PI) * 4 + i * .618034;
                        float t = (float)(cycle - Math.Floor(cycle));
                        float strength = excited * (float)Math.Sin(t * Math.PI);
                        float x = (i % 2 == 0 ? -1 : 1) * (14 + i * 1.8f + t * 20);
                        float y = 26 - t * (77 + (i % 5) * 6);
                        line.Color = Color.FromArgb((int)(195 * strength), 126, 255, 182);
                        light.Color = Color.FromArgb((int)(255 * strength), 255, 237, 148);
                        g.DrawLine(line, x, y, x * .95f, y + 8 * strength);
                        g.FillEllipse(light, x - 1.9f, y - 1.9f, 3.8f, 3.8f);
                    }
                }
            }
            g.Restore(state);
        }

        internal static float Ease(double input)
        {
            return SurfaceMotion.Smooth(input);
        }

        internal static float OpeningScale(double seconds)
        {
            return .27f+.73f*SurfaceMotion.Pace(seconds/1.16);
        }

        private float AssemblyScale()
        {
            if (!Booting) return 1;
            if (HasAttachment || reduceMotion || !DesktopButton.SurfaceMotionEnabled || windowSizing)
            {EndIntro();return 1;}
            if(introPrimed)
            {
                introPrimed=false;
                intro.Restart();
                UpdateAnimation();
            }
            double time = intro.Elapsed.TotalSeconds;
            goldBands.Assembly = SurfaceMotion.Pace((time-.16)/1.34);
            return OpeningScale(time);
        }

        private string captionSource,captionFit;
        private int captionWidth,captionDpi;

        // The mini-player can be only 150 logical pixels wide here. Keep the
        // complete status in the accessible description and startup report.
        // Measure at a change of line, size or DPI, never on every frame.
        private string BootCaption(Graphics g,Font font,string full,int width)
        {
            if(full==captionSource && width==captionWidth && DeviceDpi==captionDpi)return captionFit;
            captionSource=full;captionWidth=width;captionDpi=DeviceDpi;
            if(g.MeasureString(full,font).Width<=width-4)return captionFit=full;
            string line=ShortStatus(full);
            return captionFit=g.MeasureString(line,font).Width<=width-4?line:null;
        }

        private static string ShortStatus(string line)
        {
            string[] fields=line.Split('·');
            string subject=fields[0].Trim(),detail=fields.Length>1?fields[1].Trim():"";
            switch(subject)
            {
                case "Voice":
                    switch(detail)
                    {
                        case "System default selected":return "System voice";
                        case "Local profile selected":return "Local voice";
                        case "Trained model files missing":return "Voice files missing";
                        case "Local backup in use":return "Backup voice";
                        case "Trained files present":return "Voice files present";
                        case "Trained":return "Trained voice";
                    }
                    break;
                case "Microphone":return "Mic "+detail;
                case "Ollama":
                    if(detail=="No supported local model")return "No model match";
                    if(detail=="Not responding")return "Ollama · No reply";
                    return detail;
                case "Studio":
                    if(detail.StartsWith("WebView2 ",StringComparison.Ordinal))return "WebView2 found";
                    return detail.EndsWith("missing",StringComparison.Ordinal)?"Studio missing":"Studio unavailable";
                case "Agent":return detail=="Files verified"?"Agent files verified":"Agent unavailable";
                case "Checking local services…":return "Checking tools…";
                case "Local tools":return "Checking tools…";
                case "Planner":return "Checking planner…";
                case "No active network link":return "No network link";
                case "Link status unavailable":return "Link unknown";
                case "Adapter connected":return "Adapter connected";
            }
            return line;
        }

        // At each end of the assembly the glow can be fully transparent
        // while the sweep is still nonzero. GDI+ may fail stroking that arc.
        internal static void DrawBootRims(Graphics g,double time,float diameter,int dpi,Color accent)
        {
            float sweep=Ease(time/.84)*(1-Ease((time-.84)/.71));
            int alpha=(int)(174*sweep);
            if(alpha<=0)return;
            float phase=Ease(time/1.55);
            float radius=diameter*(.23f+.27f*phase);
            using(var rim=new Pen(Color.FromArgb(alpha,accent),Math.Max(1,dpi/68f)))
                for(int side=0;side<2;side++)
                    DrawRingArc(g,rim,radius,side*180+95*phase-68*sweep,136*sweep);
        }

        private void DrawBoot(Graphics g)
        {
            // The circular minimalist window clips a rectangular caption.
            // Keep the animated assembly there and leave its mute controls clear.
            if (standalone) return;
            double time = intro.Elapsed.TotalSeconds;
            if(time<1.55 && Diameter>=48)
            {
                var state=g.Save();
                try
                {
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.TranslateTransform(Width*.5f,Height*.5f);
                    DrawBootRims(g,time,Diameter,DeviceDpi,DesignAccent);
                }
                finally { g.Restore(state); }
            }
            int step = (int)time;
            string line = diagnostics[Math.Min(step,diagnostics.Length-1)];
            float dpi=DeviceDpi/96f;
            int width=Math.Min((int)(310*dpi),Width-8);
            if(width<100||Height<130)return;
            int x=(Width-width)/2,h=(int)(25*dpi),y=Height-h;
            float visible=Ease(time/.24)*(1-Ease((time-5.86)/.39));
            using(var font=new Font("Segoe UI",12*dpi,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var ink=new SolidBrush(Color.FromArgb((int)(255*visible),HermesTheme.Apricot)))
            using(var field=new SolidBrush(Color.FromArgb((int)(225*visible),0,0,0)))
            using(var format=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                Trimming=StringTrimming.None,FormatFlags=StringFormatFlags.NoWrap})
            {
                line=BootCaption(g,font,line,width);
                if(line==null)return;
                g.FillRectangle(field,x,y,width,h);
                float rise=(1-SurfaceMotion.Ease((float)(time-step)*5))*3*dpi;
                g.DrawString(line,font,ink,new RectangleF(x,y+rise,width,h),format);
            }
        }
    }
}
