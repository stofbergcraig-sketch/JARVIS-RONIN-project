using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly DesktopButton[] taskText=new DesktopButton[3], taskDone=new DesktopButton[3];
        private readonly DesktopButton[] events=new DesktopButton[2];
        private readonly Label[] eventTimes=new Label[2];
        private Label tasksEmpty, dayCaption;
        private DesktopButton taskEditor, calendarEditor;
        private string taskSource;
        private bool showMoreEvents;
        private ScheduledItem[] upcomingRows=new ScheduledItem[0];
        private int shownTasks;

        private Label AgendaCaption(Panel panel, string name)
        {
            var line=MakeLabel("",11,FontStyle.Regular,Paper.Note,ContentAlignment.MiddleLeft);
            line.Name=name;
            line.Dock=DockStyle.None;
            line.UseMnemonic=false;
            panel.Controls.Add(line);
            return line;
        }

        private DesktopButton AgendaLink(Panel parent,string id,string text,string hint,Action click)
        {
            var b=ActionLink(id,text,hint,click);
            b.Dock=DockStyle.None;
            b.UseMnemonic=false;
            b.Face=ButtonFace.Start;
            b.TabIndex=parent.Controls.Count;
            parent.Controls.Add(b);
            return b;
        }

        private void InitializeAgenda()
        {
            var tasks=tasksCard.Content;
            tasksEmpty=AgendaCaption(tasks,"TaskSummary");
            for(int i=0;i<taskText.Length;i++)
            {
                int slot=i;
                taskDone[i]=AgendaLink(tasks,"ReviewDone"+i,"○","Review completion in Morning briefing before saving.",
                    ()=>ReviewTask(slot,true));
                taskDone[i].Face=ButtonFace.Circle;
                taskText[i]=AgendaLink(tasks,"ReviewTask"+i,"","Edit this line in Morning briefing.",()=>ReviewTask(slot,false));
                taskDone[i].Visible=taskText[i].Visible=false;
            }
            taskEditor=AgendaLink(tasks,"NewTask","+ New task","Edit outstanding tasks in Morning briefing. One per line.",
                ()=>ReviewTask(-1,false));
            var dates=calendarCard.Content;
            dayCaption=AgendaCaption(dates,"Upcoming");
            for(int i=0;i<events.Length;i++)
            {
                int slot=i;
                eventTimes[i]=AgendaCaption(dates,"UpcomingTime"+i);
                events[i]=AgendaLink(dates,"UpcomingEvent"+i,"","Open the reminder in This week.",delegate {
                    if(slot<upcomingRows.Length)ShowWeek(upcomingRows[slot]);
                });
                events[i].Visible=eventTimes[i].Visible=false;
            }
            calendarEditor=AgendaLink(dates,"ThisWeek","Open calendar","View and edit reminders in This week.",()=>ShowWeek(null));
            tasks.Resize+=delegate {LayoutAgenda();};
            dates.Resize+=delegate {LayoutAgenda();};
            tasksCard.Header.Click+=delegate {if(tasksCard.Expanded)RefreshTasks();};
            calendarCard.Header.Click+=delegate {if(calendarCard.Expanded)RefreshAgenda();};
            RefreshTasks();
            RefreshAgenda();
        }

        private static string[] TaskLines(string value)
        {
            return (value??"").Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        }

        private void ReviewTask(int slot,bool done)
        {
            if(!assistantItem.Enabled || closing)return;
            // A task is a line of the existing briefing list. Completion opens
            // a reversible edit, it never marks an item done on a single click.
            EditBriefingTasks(taskSource,slot,done);
        }

        private void RefreshTasks()
        {
            if(taskEditor==null || closing)return;
            bool unavailable=settings==null;
            try {taskSource=unavailable?null:settings.PeekBriefingTasks();}
            catch(Exception e)
            {
                if(!Program.IsStorageError(e))throw;
                unavailable=true;
                taskSource=null;
            }
            var lines=TaskLines(taskSource).Select(t=>t.Trim()).Where(t=>t.Length>0).ToArray();
            shownTasks=Math.Min(lines.Length,taskText.Length);
            for(int i=0;i<taskText.Length;i++)
            {
                bool active=i<shownTasks;
                string label=active?lines[i]:"";
                taskText[i].Text=taskText[i].AccessibleName=label;
                taskDone[i].AccessibleName="Review completion of "+label;
                dockTips.SetToolTip(taskText[i],label);
                taskDone[i].Visible=taskText[i].Visible=active;
            }
            tasksEmpty.Visible=shownTasks==0;
            tasksEmpty.Text=unavailable?"Tasks unavailable":"No outstanding tasks";
            taskEditor.AccessibleName=taskEditor.Text=lines.Length>shownTasks ?
                "+ New task   ·   View all "+lines.Length : "+ New task";
            FitAgenda();
        }

        private void RefreshAgenda()
        {
            try {PresentAgenda(settings==null ? null : settings.ListScheduled());}
            catch(Exception e)
            {
                if(!Program.IsStorageError(e))throw;
                PresentAgenda(null);
            }
        }

        private void PresentAgenda(IList<ScheduledItem> scheduled)
        {
            if(dayCaption==null || closing)return;
            var now=DateTime.UtcNow;
            var next=scheduled==null?null:scheduled.FirstOrDefault(i=>!i.Timer && i.DueUtc>now);
            var day=next==null ? DateTime.Today : next.DueUtc.ToLocalTime().Date;
            var entries=next==null ? new ScheduledItem[0] :
                scheduled.Where(i=>!i.Timer && i.DueUtc>now && i.DueUtc.ToLocalTime().Date==day).ToArray();
            upcomingRows=entries.Take(events.Length).ToArray();
            dayCaption.Text=scheduled==null?"Calendar unavailable":next==null?"No upcoming reminders":
                day==DateTime.Today?"Today":day==DateTime.Today.AddDays(1)?"Tomorrow":
                day.ToString(day.Year==DateTime.Today.Year?"ddd d MMMM":"ddd d MMM yyyy");
            for(int i=0;i<events.Length;i++)
            {
                bool active=i<upcomingRows.Length;
                var item=active?upcomingRows[i]:null;
                eventTimes[i].Text=active ? item.DueUtc.ToLocalTime().ToString("HH:mm") : "";
                events[i].Text=active?item.Message:"";
                events[i].AccessibleName=(eventTimes[i].Text+" "+events[i].Text).Trim();
                dockTips.SetToolTip(events[i],events[i].AccessibleName);
                eventTimes[i].Visible=events[i].Visible=active;
            }
            calendarEditor.Visible=showMoreEvents=next==null || entries.Length>events.Length;
            calendarEditor.Text=next==null?"Open calendar":"View all "+entries.Length;
            calendarEditor.AccessibleName=calendarEditor.Text;
            FitAgenda();
        }

        private void FitAgenda()
        {
            if(unit==0 || dayCaption==null)return;
            var small=DashboardFont(12);
            foreach(var label in new[]{tasksEmpty,dayCaption,eventTimes[0],eventTimes[1]})label.Font=small;
            taskEditor.Font=calendarEditor.Font=small;
            // A short empty-state caption and its action can share a line.
            // Measure only when the type or task/agenda changes.
            taskActionWidth=TextRenderer.MeasureText(taskEditor.Text,small).Width+U(4);
            dateActionWidth=TextRenderer.MeasureText(calendarEditor.Text,small).Width+U(4);
            taskSummaryWidth=TextRenderer.MeasureText(tasksEmpty.Text,small).Width+U(6);
            dateSummaryWidth=TextRenderer.MeasureText(dayCaption.Text,small).Width+U(6);
            LayoutAgenda();
        }

        private int taskActionWidth,dateActionWidth,taskSummaryWidth,dateSummaryWidth;
        private void LayoutAgenda()
        {
            if(dayCaption==null || unit==0)return;
            int w=tasksCard.Content.ClientSize.Width,h=U(26),tick=U(22);
            int dates=calendarCard.Content.ClientSize.Width;
            bool tasksInline=shownTasks==0 && w>=taskActionWidth+taskSummaryWidth;
            bool datesInline=upcomingRows.Length==0 && dates>=dateActionWidth+dateSummaryWidth;
            int taskHeight=h*(tasksInline?1:Math.Max(1,shownTasks)+1)+U(14);
            int dateHeight=h*(datesInline?1:1+upcomingRows.Length+(showMoreEvents?1:0))+U(12);
            if(tasksCard.ContentHeight!=taskHeight || calendarCard.ContentHeight!=dateHeight)
            {
                tasksCard.ContentHeight=taskHeight;
                calendarCard.ContentHeight=dateHeight;
                rightRail.PerformLayout();
            }
            tasksEmpty.SetBounds(0,0,tasksInline?w-taskActionWidth:w,h);
            for(int i=0;i<shownTasks;i++)
            {
                taskDone[i].SetBounds(0,i*h,tick,h);
                taskText[i].SetBounds(tick+U(3),i*h,Math.Max(1,w-tick-U(3)),h);
            }
            if(tasksInline)taskEditor.SetBounds(w-taskActionWidth,0,taskActionWidth,h);
            else taskEditor.SetBounds(0,Math.Max(1,shownTasks)*h,w,h);
            w=dates;
            dayCaption.SetBounds(0,0,datesInline?w-dateActionWidth:w,h);
            for(int i=0;i<upcomingRows.Length;i++)
            {
                int x=U(49);
                eventTimes[i].SetBounds(0,(i+1)*h,x,h);
                events[i].SetBounds(x,(i+1)*h,Math.Max(1,w-x),h);
            }
            if(datesInline)calendarEditor.SetBounds(w-dateActionWidth,0,dateActionWidth,h);
            else calendarEditor.SetBounds(0,(1+upcomingRows.Length)*h,w,h);
        }
    }
}
