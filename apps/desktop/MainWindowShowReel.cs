using System;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Action inspectChapter;
        private string reelSubject;

        private bool TryShowReel(string words,CommandSource source)
        {
            if(source!=CommandSource.Voice && source!=CommandSource.Desktop)return false;
            var phrase=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(words).TrimEnd('.','!','?').ToLowerInvariant());
            if(phrase!="show off" && phrase!="play the showreel" && phrase!="start the showreel")return false;
            if(!assistant.Preferences.FilmResearch || SystemInformation.HighContrast)
                return TryCadShow("CAD demo of a gear",source,false);
            EndResearch();
            StopCadShow();
            Append("You",words,ink);
            var models=new[]{"gear","lens","motor","speaker","bearing"};
            var area=Screen.FromControl(this).WorkingArea;
            var screen=new Form { Name="EngineeringFilm", Text=RoninIdentity.Display + " · Engineering film", Icon=Icon,
                BackColor=Color.Black,ForeColor=ink,FormBorderStyle=FormBorderStyle.None,AutoScaleMode=AutoScaleMode.None,
                StartPosition=FormStartPosition.Manual,Bounds=area,KeyPreview=true,ShowInTaskbar=false };
            topicWindow=screen;
            TrackPresentation(screen);
            var layout=Grid(1,2);
            layout.BackColor=Color.Black;
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Math.Max(48,Math.Min(90,area.Height/15))));
            var scene=new TopicPhoto { Name="AssemblyFilm",BackColor=Color.Black };
            var bar=Grid(5,1);
            for(int i=0;i<5;i++)bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            int margin=Math.Max(5,Math.Min(area.Width/5,(area.Width-610)/2));
            bar.Margin=new Padding(margin,0,margin,Math.Max(5,area.Height/45));
            var back=MakeButton("Back",false);
            var play=MakeButton("Play",false);
            var next=MakeButton("Next",false);
            var inspect=MakeButton("Inspect",true);
            var close=MakeButton("Close",false);
            var font=new Font("Segoe UI",Math.Max(11,Math.Min(22,area.Width/88)),FontStyle.Regular,GraphicsUnit.Pixel);
            screen.Disposed+=delegate{font.Dispose();};
            foreach(var button in new[]{back,play,next,inspect,close}) {button.Font=font;bar.Controls.Add(button);}
            layout.Controls.Add(scene,0,0);
            layout.Controls.Add(bar,0,1);
            screen.Controls.Add(layout);
            bool motion=!assistant.Preferences.ReduceMotion && DesktopButton.SurfaceMotionEnabled;
            scene.FilmMode(true,accent,motion);
            int current=0;
            var advance=new Timer { Interval=14000 };
            playTopic=on=>{
                advancingTopics=on;
                play.Text=on?"Pause":"Play";
                scene.Hold(!on);
                advance.Enabled=on;
                UpdateActions();
            };
            stepTopic=delta=>{
                current=(current+models.Length+delta)%models.Length;
                var model=EngineeringModel.Demo.Make(models[current]);
                reelSubject=model.Title;
                scene.Assembly(model,current+1,models.Length);
                advance.Stop();
                if(advancingTopics) advance.Start();
            };
            inspectChapter=()=>{
                string selected=models[current];
                screen.Close();
                Submit("CAD demo of a "+selected,CommandSource.Desktop);
            };
            play.Click+=delegate{playTopic(!advancingTopics);};
            back.Click+=delegate{stepTopic(-1);};
            next.Click+=delegate{stepTopic(1);};
            close.Click+=delegate{screen.Close();};
            inspect.Click+=delegate{inspectChapter();};
            advance.Tick+=delegate{
                if(topicWindow!=screen || !advancingTopics || !screen.ContainsFocus || screen.WindowState==FormWindowState.Minimized)return;
                if(current==models.Length-1)playTopic(false);
                else stepTopic(1);
            };
            screen.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape)screen.Close();
                else if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right)stepTopic(e.KeyCode==Keys.Left?-1:1);
                else return;
                e.Handled=e.SuppressKeyPress=true;
            };
            screen.FormClosed+=delegate{
                advance.Dispose();
                if(topicWindow!=screen)return;
                topicWindow=null; playTopic=null;stepTopic=null;inspectChapter=null; reelSubject=null;
                advancingTopics=false;
                if(!closing && !IsDisposed)UpdateActions();
            };
            layout.ResumeLayout(true);bar.ResumeLayout(true);
            stepTopic(0);
            screen.Show(this);
            playTopic(motion && assistant.Preferences.AdvanceFilm);
            assistant.Engine.ProjectUpdate("Reviewed the engineering showreel.",true);
            ReportLocalReply(AddressLine("Five assemblies, sir. Say “Inspect this” to take one apart in CAD."),source);
            return true;
        }
    }
}
