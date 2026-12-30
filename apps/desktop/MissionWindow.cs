using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MissionWindow : Form
    {
        private readonly MainWindow host;
        private readonly TabControl tabs;
        private readonly SystemPanel samples=new SystemPanel();
        private readonly TextBox services=Readout("Startup report");
        private readonly Button recheck;
        private readonly ListBox jobs=new ListBox {Name="Jobs",AccessibleName="Recent workshop jobs",Dock=DockStyle.Fill,IntegralHeight=false,
            HorizontalScrollbar=true,BorderStyle=BorderStyle.None};
        private readonly TextBox record=Readout("Actions");
        private readonly TextBox routes=Readout("Routes");
        private readonly Label health=Status("Resources"),service=Status("Activity"),message=Status("Notice");
        private readonly Button cancel,pause,start,resume;
        private readonly List<Button> models=new List<Button>();
        private readonly Timer pulse=new Timer{Interval=500};
        private readonly CheckBox paused=Option("Pause proactive notices and automatic briefings","Paused");
        private readonly CheckBox launch=Option("Show memory and microphone status at startup","Startup");
        private readonly CheckBox complete=Option("Show a notice when a workshop job finishes","Complete");
        private readonly CheckBox agenda=Option("Show today’s reminder count at","Agenda");
        private readonly CheckBox quiet=Option("Quiet hours, from","Quiet");
        private readonly NumericUpDown hour=Number("Agenda hour",23),minute=Number("Agenda minute",59),
            from=Number("First quiet hour",23),until=Number("First active hour",23);
        private readonly Process process=Process.GetCurrentProcess();
        private readonly Stopwatch watch=Stopwatch.StartNew();
        private long last;
        private TimeSpan cpu;
        private Mission[] items=new Mission[0];
        private Mission Chosen {get{return jobs.SelectedIndex<0||jobs.SelectedIndex>=items.Length?null:items[jobs.SelectedIndex];}}
        private static Label Status(string id)
        {
            return new Label { Dock=DockStyle.Fill,Name=id,AccessibleName=id,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true };
        }
        private static CheckBox Option(string label,string name)
        {
            return new HermesCheckBox {AutoSize=true,Text=label,Name=name,Margin=new Padding(4,7,4,6)};
        }
        private static NumericUpDown Number(string title,int max)
        {
            var field=new NumericUpDown {Name=title,AccessibleName=title,Minimum=0,Maximum=max,Width=56,Margin=new Padding(4,5,4,4)};
            PlannerStyle.Field(field);return field;
        }
        private static TextBox Readout(string name)
        {
            var box=new TextBox{Name=name,AccessibleName=name,ReadOnly=true,Dock=DockStyle.Fill,Multiline=true,
                BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,Margin=new Padding(9,0,3,0)};
            PlannerStyle.Field(box);return box;
        }
        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var panel=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=new Padding(0,5,0,3)};
            panel.Controls.AddRange(controls);return panel;
        }
        private static TableLayoutPanel Page(TabControl tabs,string title,params int[] heights)
        {
            var page=new TabPage(title){BackColor=tabs.Parent.BackColor,ForeColor=tabs.Parent.ForeColor};
            tabs.TabPages.Add(page);
            // The page owns the viewport. If the grid itself scrolls, an
            // absolute-height action row can overlap the job details when
            // wrapped buttons leave too little room for the percentage row.
            page.AutoScroll=true;
            var grid=new TableLayoutPanel{Dock=DockStyle.Top,Padding=new Padding(12),
                ColumnCount=1,RowCount=heights.Length,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
            page.SizeChanged+=delegate {grid.MinimumSize=new Size(0,page.ClientSize.Height);};
            foreach(int h in heights)grid.RowStyles.Add(h<0?new RowStyle(SizeType.Percent,-h):new RowStyle(h==0?SizeType.AutoSize:SizeType.Absolute,h));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));page.Controls.Add(grid);
            return grid;
        }
        internal MissionWindow(MainWindow parent)
        {
            host=parent;
            SuspendLayout();
            PlannerStyle.Window(this,"Mission control",new Size(810,552),new Size(550,390));
            Font=new Font("Segoe UI",9.25f);
            Icon=parent.Icon;
            var shell=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16,10,16,10),ColumnCount=1,RowCount=4};
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int h in new[]{30,42,0,30})shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);shell.Controls.Add(health,0,0);shell.Controls.Add(service,0,1);shell.Controls.Add(message,0,3);
            if(!SystemInformation.HighContrast){health.ForeColor=message.ForeColor=Paper.Ink;service.ForeColor=Paper.Note;}
            tabs=SystemInformation.HighContrast?new TabControl():new AssistantSettingsDialog.SettingsTabs();
            tabs.Dock=DockStyle.Fill;tabs.Name="Mission tabs";shell.Controls.Add(tabs,0,2);
            var work=Page(tabs,"Jobs",-100,0,0,0);
            var body=new TableLayoutPanel{ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,MinimumSize=new Size(280,98)};
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,43));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,57));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            PlannerStyle.Field(jobs);jobs.SelectedIndexChanged+=delegate{Describe();};
            body.Controls.Add(jobs,0,0);body.Controls.Add(record,1,0);work.Controls.Add(body,0,0);
            cancel=PlannerStyle.Button("Cancel job",()=>{if(Chosen!=null)Chosen.Cancel();RefreshJobs();});cancel.Name="CancelJob";
            pause=PlannerStyle.Button("Pause after part",()=>{if(Chosen!=null)Chosen.RequestPause();RefreshJobs();});pause.Name="PauseJob";
            start=PlannerStyle.Button("New pack…",()=>host.RunPack(false));start.Name="NewPack";
            resume=PlannerStyle.Button("Resume…",()=>host.RunPack(true));resume.Name="ResumePack";
            work.Controls.Add(Row(pause,cancel,start,resume),0,1);
            work.Controls.Add(PlannerStyle.Text("Workshop pack   /   Open a checked study"),0,2);
            for(int i=0;i<WorkshopPack.Kinds.Length;i++)
            {
                int n=i;
                var open=PlannerStyle.Button(CadDesign.Make(WorkshopPack.Kinds[i]).Title,()=>host.OpenPack(n));
                open.Name="Study"+i;models.Add(open);
            }
            work.Controls.Add(Row(models.ToArray()),0,3);
            foreach(var b in models.Concat(new[]{pause,cancel,start,resume})){b.Height=34;b.Width+=10;}
            var decisions=Page(tabs,"Routes",0,-100);
            decisions.Controls.Add(PlannerStyle.Text("Recent local choices   /   newest first, this session only"),0,0);
            decisions.Controls.Add(routes,0,1);
            var routines=Page(tabs,"Notices",0,0,0,0,0,0,0);
            routines.Controls.Add(PlannerStyle.Text("Local time, app open only. No sound, mail or messages."),0,0);
            routines.Controls.Add(launch,0,1);
            routines.Controls.Add(complete,0,2);
            routines.Controls.Add(Row(agenda,hour,PlannerStyle.Text(":"),minute),0,3);
            routines.Controls.Add(Row(quiet,from,PlannerStyle.Text("to"),until,PlannerStyle.Text("(24-hour clock)")),0,4);
            routines.Controls.Add(paused,0,5);
            var save=PlannerStyle.Button("Save notices",Save);save.Name="SaveNotices";
            routines.Controls.Add(Row(save,PlannerStyle.Text("Scheduled reminders keep their own settings.")),0,6);
            var monitor=Page(tabs,"System",-100,0);
            monitor.Controls.Add(samples,0,0);
            var freeze=new HermesCheckBox{Text="Pause readings",AutoSize=true,Name="Pause samples"};
            freeze.CheckedChanged+=delegate{samples.Pause(freeze.Checked);};
            monitor.Controls.Add(Row(freeze),0,1);
            var checks=Page(tabs,"Startup",-100,0);
            checks.Controls.Add(services,0,0);
            recheck=PlannerStyle.Button("Check again",()=>{host.InspectServices();RefreshJobs();});
            checks.Controls.Add(Row(recheck,PlannerStyle.Button("Skip animation",()=>host.SkipIntro())),0,1);
            SetupLink();
            tabs.SelectedIndexChanged+=delegate{RefreshJobs();};
            Resize+=delegate{if(WindowState==FormWindowState.Minimized)samples.SuspendSample();};
            var options=parent.CurrentNotices;
            launch.Checked=options.OnLaunch;complete.Checked=options.Completion;paused.Checked=options.Paused;
            agenda.Checked=options.Agenda;hour.Value=options.Minute/60;minute.Value=options.Minute%60;
            quiet.Checked=options.Quiet;from.Value=options.From;until.Value=options.Until;
            jobs.Items.Add("No workshop jobs");
            pulse.Tick+=delegate{if(Visible && WindowState!=FormWindowState.Minimized)RefreshJobs();};
            Shown+=delegate{cpu=process.TotalProcessorTime;last=watch.ElapsedMilliseconds;RefreshJobs();pulse.Start();};
            KeyPreview=true;
            KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyData==Keys.Escape){e.Handled=e.SuppressKeyPress=true;Close();}};
            Result(host.PackSize<0?"Checkpoint unavailable. Saved files are unchanged.":"One job at a time. Jobs continue if you close this panel.");
            ResumeLayout(true);
        }
        internal void ClearRam(){samples.DisallowMemory();}
        internal void OpenSystem(bool startup)
        {
            tabs.SelectedIndex=startup?4:3;
            Result(startup?"Local checks only. Opening this page does not start a model.":"Readings stop when you leave this page.");
        }
        internal void Result(string text){message.Text=text;}
        internal void SyncPaused(bool value){paused.Checked=value;}
        private void Save()
        {
            Result(host.SaveNotices(new MissionNotices{OnLaunch=launch.Checked,Completion=complete.Checked,Paused=paused.Checked,
                Agenda=agenda.Checked,Minute=(int)(hour.Value*60+minute.Value),Quiet=quiet.Checked,From=(int)from.Value,Until=(int)until.Value}));
        }
        private static void ReplaceText(TextBox box,string text){if(text!=box.Text)box.Text=text;}
        private void Describe()
        {
            var selected=Chosen;
            pause.Enabled=selected!=null&&selected.CanPause;
            cancel.Enabled=selected!=null && selected.Phase<MissionPhase.Stopping;
            if(selected==null)
            {
                ReplaceText(record,"Build a workshop pack to save an editable wall bracket, pulley and gearbox. Each part is checked separately. You can carry on chatting.");
                return;
            }
            string count=selected.Total==0?"":"  ·  "+selected.Completed+"/"+selected.Total+" checked";
            string state=selected.Tool+"   /   "+(int)selected.Elapsed.TotalSeconds+" s"+count+"\r\n"+
                selected.Status+(selected.PauseRequested&&selected.Active?" · Pause requested":"");
            ReplaceText(record,state+"\r\n\r\n"+string.Join("\r\n",selected.Steps.Reverse().Select(s=>"·  "+s)));
        }
        private void RefreshJobs()
        {
            if(IsDisposed||Disposing)return;
            if(tabs.SelectedIndex==3 && WindowState!=FormWindowState.Minimized)samples.UpdateVisible(host.IncludeRam);
            if(tabs.SelectedIndex==4){ReplaceText(services,host.ServiceSummary());recheck.Enabled=!host.CheckingServices;}
            var all=host.Jobs;
            var labels=all.Select(m=>m.Phase+"    "+m.Name).ToArray();
            if(all.Length>0 && (!all.SequenceEqual(items)||!labels.SequenceEqual(jobs.Items.Cast<string>())))
            {
                var selected=all.Length>0&&items.Length>0&&all[0]==items[0]?Chosen:null;items=all;
                jobs.BeginUpdate();
                try {jobs.Items.Clear();jobs.Items.AddRange(labels);jobs.SelectedIndex=Math.Max(0,Array.IndexOf(items,selected));}
                finally{jobs.EndUpdate();}
            }
            Describe();
            for(int i=0;i<models.Count;i++)models[i].Enabled=i<host.PackSize;
            start.Enabled=!host.BuildingPack && host.PackSize>=0;resume.Enabled=start.Enabled&&host.PackSize>0&&host.PackSize<3;
            var log=LocalRouting.History();
            ReplaceText(routes,log.Length==0?"No model decisions in this session.":string.Join("\r\n\r\n",log));
            process.Refresh();
            long now=watch.ElapsedMilliseconds;
            var used=process.TotalProcessorTime;
            string load=now-last>100 ? "   ·   "+Math.Min(100,(used-cpu).TotalMilliseconds*100/(now-last)/Environment.ProcessorCount).ToString("0.0")+"% CPU":"";
            cpu=used;last=now;
            health.Text="RONIN    /    "+(process.WorkingSet64>>20)+" MiB"+load+"    ·    "+all.Count(m=>m.Phase==MissionPhase.Working)+
                " working    ·    "+all.Count(m=>m.Phase==MissionPhase.Waiting)+" queued";
            service.Text=host.MissionStatus();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){if(LinkActive)EndLink();pulse.Dispose();process.Dispose();}
            base.Dispose(disposing);
        }
    }
}
