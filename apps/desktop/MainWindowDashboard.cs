using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // These hosts move the original controls. No second copy of a setting,
        // editor, renderer, transport or command handler exists in the rails.
        private TableLayoutPanel dashboard, centre, switchStack, workButtons, lowerPins, dockLinks, commands;
        private Panel statusLine, headerLeft, headerHistory, headerSettings;
        private DashboardRail leftRail, rightRail;
        private RailCard pcCard, workCard, galleryCard, quickCard, tasksCard, calendarCard, settingsCard, voiceCard;
        private DesktopButton historyButton, addPin, galleryChoice;
        private Label channel;
        private int unit, headline;
        private bool narrowPins,shortGutters,wideDashboard;
        private bool UseWideDashboard {get{return unit>0 && ClientSize.Width>U(1460);}}
        // The native scrollbar can cost half a column when Windows caps the
        // minimum to a laptop work area. Reclaim padding before shrinking text.
        private bool UseShortGutters { get { return ClientSize.Width<ScalePixels(800); } }
        private bool UseNarrowPins { get { return ClientSize.Width<Math.Max(U(1180),ScalePixels(990)); } }
        private readonly int[] pinWidths=new int[3],pinFloors=new int[3];

        private Panel ReplaceHost(TableLayoutPanel grid, Control original, int col, int row)
        {
            grid.Controls.Remove(original);
            var panel=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Paper.Ground};
            grid.Controls.Add(panel,col,row);
            panel.Controls.Add(original);
            return panel;
        }

        private RailCard Section(DashboardRail rail, string id, string label, bool expanded)
        {
            var section=new RailCard(id,label,expanded);
            rail.Add(section);
            return section;
        }

        private static DesktopButton Pill(Button original)
        {
            var button=(DesktopButton)original;
            button.Face=ButtonFace.Pill;
            button.GlassIcon=false;
            button.BackColor=Paper.Control;
            button.ForeColor=Paper.Ink;
            return button;
        }

        private DesktopButton ActionLink(string id,string title,string help,Action action)
        {
            var button=Pill(MakeButton(title,false));
            button.Name=id;
            button.AccessibleDescription=help;
            button.Margin=Padding.Empty;
            dockTips.SetToolTip(button,help);
            button.Click+=delegate {action();};
            return button;
        }

        private void InitializeDashboard(Button work, Button workPanelButton)
        {
            var stage=ReplaceHost(root,body,0,1);
            body.Visible=false;
            dashboard=Grid(3,1);
            dashboard.Name="Dashboard";
            dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,24));
            dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
            dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,24));
            stage.Controls.Add(dashboard);
            leftRail=new DashboardRail("ControlsRail"){Dock=DockStyle.Fill,Margin=Padding.Empty,TabIndex=1};
            rightRail=new DashboardRail("PlannerRail"){Dock=DockStyle.Fill,Margin=Padding.Empty,TabIndex=2};
            centre=Grid(1,4);
            centre.Name="Centre";
            centre.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
            centre.RowStyles.Add(new RowStyle(SizeType.Absolute,162));
            centre.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
            centre.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            dashboard.Controls.Add(leftRail,0,0);
            dashboard.Controls.Add(centre,1,0);
            dashboard.Controls.Add(rightRail,2,0);

            // Keep the existing media header and its inline/wrapped sizing logic.
            headerLeft=ReplaceHost(header,headerIdentity,0,0);
            headerHistory=ReplaceHost(header,miniPin,5,0);
            headerSettings=ReplaceHost(header,miniClose,6,0);
            statusLine=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            headerLeft.Controls.Add(statusLine);
            statusLine.Controls.AddRange(new Control[]{status,voiceStatus,mode});
            status.Dock=voiceStatus.Dock=mode.Dock=DockStyle.None;
            status.TextAlign=ContentAlignment.MiddleLeft;
            statusLine.Resize+=delegate {ArrangeStatus();};
            voiceStatus.TextChanged+=delegate {ArrangeStatus();};
            status.TextChanged+=delegate {ArrangeStatus();};
            mode.TextChanged+=delegate {ArrangeStatus();};
            statusLine.MouseDown+=DragMiniPlayer;

            historyButton=ActionLink("History","History","Open saved exchanges and privacy settings.",delegate {
                var link=SettingsIndex().FirstOrDefault(l=>l.Page=="Saved exchanges");
                if(link!=null && link.Owner.Enabled)link.Open();
            });
            headerHistory.Controls.Add(historyButton);
            headerSettings.SizeChanged+=PositionTopIcons;
            headerHistory.SizeChanged+=PositionTopIcons;
            Pill(compactToggle); Pill(miniPin); Pill(miniClose);
            historyButton.Face=ButtonFace.History;
            Pill(settingsButton).Face=ButtonFace.Settings;
            Pill(timerButton).Face=ButtonFace.Clock;
            dockTips.SetToolTip(historyButton,"History · saved exchanges and privacy");

            dockLinks=(TableLayoutPanel)dockSwitch.Parent;
            pcCard=new RailCard("PC","PC controls",false,dockSwitch);
            leftRail.Add(pcCard);
            pcCard.Content.Controls.Add(console);
            console.HandleCreated+=delegate { MeasurePinColumns(); };
            console.Resize+=delegate { AlignPinColumns(); };
            console.BackColor=Paper.Card;
            console.Padding=Padding.Empty;
            console.Controls.Remove(orbStack);
            lowerPins=(TableLayoutPanel)calendar.Parent;
            // Keep the fixed actions outside the editable pin count.
            console.SuspendLayout();
            console.Controls.Clear();
            console.RowCount=dockRows.Length+2;
            console.RowStyles.Clear();
            for(int i=0;i<console.RowCount;i++)console.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
            for(int i=0;i<dockRows.Length;i++)console.Controls.Add(dockRows[i],0,i);
            console.Controls.Add(lowerPins,0,dockRows.Length);
            console.Controls.Add(dockLinks,0,dockRows.Length+1);
            console.ResumeLayout(true);
            var edit=(DesktopButton)dockLinks.GetControlFromPosition(1,0);
            var all=(DesktopButton)dockLinks.GetControlFromPosition(2,0);
            dockLinks.SetCellPosition(edit,new TableLayoutPanelCellPosition(0,0));
            dockLinks.ColumnStyles[0].SizeType=SizeType.Absolute;
            dockLinks.ColumnStyles[1].SizeType=SizeType.Percent;
            dockLinks.ColumnStyles[1].Width=100;
            edit.ForeColor=all.ForeColor=Paper.Note;
            edit.Face=ButtonFace.Start;
            all.Face=ButtonFace.End;
            edit.Margin=all.Margin=Padding.Empty;
            foreach(var button in dockButtons.Values)Pill(button).Face=ButtonFace.GridPin;
            lowerPins.Controls.Remove(workPanelButton);
            lowerPins.SetCellPosition(calendar,new TableLayoutPanelCellPosition(1,0));
            addPin=ActionLink("AddPcControl","+ Add","Pin a control without moving your other shortcuts.",ShowAddPin);
            var addMenu=HermesTheme.Menu();
            addPin.ContextMenuStrip=addMenu;
            addPin.Disposed+=delegate {addMenu.Dispose();};
            lowerPins.Controls.Add(addPin,2,0);
            Pill(work).Face=Pill(calendar).Face=addPin.Face=ButtonFace.GridPin;
            dockTips.SetToolTip(work,"Open Work");
            dockTips.SetToolTip(calendar,"Open this week");
            edit.EnabledChanged+=delegate {addPin.Enabled=edit.Enabled;};

            workCard=Section(leftRail,"Work","Work panel",false);
            workButtons=Grid(2,1);
            workButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            workButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            workButtons.Controls.Add(Pill(workPanelButton),0,0);
            workButtons.Controls.Add(ActionLink("ChatShortcut","Work chat","Open the existing Work chat window.",()=>ShowWorkChat()),1,0);
            workCard.Content.Controls.Add(workButtons);
            galleryCard=Section(leftRail,"Gallery","Orb gallery · Ctrl+G",false);
            galleryChoice=ActionLink("ShowGallery","Orb gallery","Preview or choose an orb. Ctrl+G.",OpenOrbGallery);
            galleryCard.Content.Controls.Add(galleryChoice);
            galleryCard.Header.AccessibleName="Orb gallery, Ctrl+G";
            galleryCard.Header.KeyHint="Ctrl+G";
            galleryCard.Header.AccessibleDescription=galleryChoice.AccessibleDescription;
            RefreshGalleryChoice();
            quickCard=Section(leftRail,"Commands","Quick commands",false);
            commands=Grid(1,4);
            for(int i=0;i<4;i++)commands.RowStyles.Add(new RowStyle(SizeType.Percent,25));
            commands.Controls.Add(ActionLink("SearchCommands","Commands   ·   Ctrl+K","Select a command for review.",FindCommand),0,0);
            commands.Controls.Add(ActionLink("QuickFeatures","Features   ·   F1","Browse the feature guide.",ShowAbout),0,1);
            commands.Controls.Add(ActionLink("QuickSettings","Find a setting   ·   Ctrl+,","Search settings.",FindSetting),0,2);
            var personal=ActionLink("QuickPersonal","Personal tools","Open the personal tools and testing checklist.",()=>OpenPersonalTool(Hermes.Core.PersonalTool.Checks));
            personal.Enabled=personalEntry.Enabled;
            commands.Controls.Add(personal,0,3);
            quickCard.Content.Controls.Add(commands);

            tasksCard=Section(rightRail,"Tasks","Tasks",false);
            calendarCard=Section(rightRail,"Calendar","Calendar",false);
            InitializeAgenda();
            settingsCard=Section(rightRail,"Preferences","Settings",false);
            switchStack=Grid(1,4);
            for(int i=0;i<4;i++)switchStack.RowStyles.Add(new RowStyle(SizeType.Percent,25));
            voiceCard=Section(rightRail,"Voice","Voice settings",false);
            InstallInlineSettings(switchStack);
            channel=(Label)chatTitle.GetControlFromPosition(0,0);
            channel.Name="ConversationHeading";
            channel.ForeColor=Paper.Note;
            channel.Text="Conversation";
            chat.BackColor=conversation.BackColor=Paper.Ground;
            historyButton.TabIndex=0;
            command.TabIndex=0;
            miniCommandHost.TabIndex=0;
            stage.TabIndex=1;
            header.TabIndex=2;
            footer.TabIndex=3;
            MountDashboard(false);
        }

        private void RefreshGalleryChoice()
        {
            if(galleryChoice==null)return;
            var style=StyleNames[(int)core.Design];
            galleryChoice.Text=style+"   ›";
            galleryChoice.AccessibleDescription=style+" selected. Open Orb gallery. Ctrl+G.";
        }

        private void MountDashboard(bool mini)
        {
            leftRail.Finish();rightRail.Finish();
            // TableLayout caches the old cell and span on a reparented child
            // until Add(child,x,y) completes. Don't measure a half-moved grid.
            var grids=new[]{footer,commands,body,centre,headerIdentity,switchStack};
            foreach(var grid in grids)grid.SuspendLayout();
            var checks=new[]{minimalBox,readReplies,microphoneMute,mute};
            if(mini)
            {
                dashboard.Visible=false;
                body.Controls.Add(chat,2,0);
                compactCoreHost.Controls.Add(orbStack);
                headerIdentity.Controls.Add(brand,0,0);
                headerIdentity.Controls.Add(greeting,0,1);
                footer.Controls.Add(timerButton,1,0);
                header.SetColumn(compactToggle,4);
                footer.SetRowSpan(timerButton,2);
                footer.Controls.Add(settingsButton,2,0);
                footer.SetRowSpan(settingsButton,2);
                for(int i=0;i<4;i++)footer.Controls.Add(checks[i],3+i/2,i%2);
            }
            else
            {
                body.Visible=false;
                centre.Controls.Add(brand,0,0);
                centre.Controls.Add(orbStack,0,1);
                centre.Controls.Add(greeting,0,2);
                centre.Controls.Add(chat,0,3);
                header.SetColumn(compactToggle,3);
                header.Controls.Add(timerButton,4,0);
                headerSettings.Controls.Add(settingsButton);
                for(int i=0;i<4;i++)switchStack.Controls.Add(checks[i],0,i);
            }
            for(int i=0;i<4;i++)
            {
                var box=(HermesCheckBox)checks[i];
                box.SwitchFace=true;
                box.RightSwitch=!mini;
                box.Margin=Padding.Empty;
                box.BackColor=mini?Paper.Ground:Paper.Card;
                box.TabIndex=i;
            }
            ((HermesWordmark)brand).Centred=!mini;
            greeting.TextAlign=mini?ContentAlignment.MiddleLeft:ContentAlignment.MiddleCenter;
            greeting.ForeColor=Paper.Note;
            greeting.Margin=Padding.Empty;
            miniPin.Visible=miniClose.Visible=headerIdentity.Visible=body.Visible=footer.Visible=mini;
            historyButton.Visible=statusLine.Visible=dashboard.Visible=!mini;
            status.Visible=voiceStatus.Visible=!mini;
            miniStatus.Visible=mini;
            headerLeft.Margin=headerHistory.Margin=headerSettings.Margin=Padding.Empty;
            // A visible dock-filled child leaves a one-pixel text sliver
            // when WinForms collapses the mini-player title row.
            chatTitle.Visible=!mini || undoColumn.Width>0;
            settingsButton.Dock=mini?DockStyle.Fill:DockStyle.None;
            settingsButton.Anchor=mini?AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right:AnchorStyles.None;
            foreach(var grid in grids)grid.ResumeLayout(true);
            headerSettings.PerformLayout();
        }

        private int U(int pixels) {return Math.Max(1,(pixels*unit+50)/100);}
        private Font DashboardFont(int size,FontStyle style=FontStyle.Regular)
        {
            // Keep compact headings and button labels readable even when
            // the frame is at its smallest supported physical size.
            int px=Math.Max(U(size),ScalePixels(size<13?11:12));
            int key=px*16+(int)style;
            Font font;
            if(!shellFonts.TryGetValue(key,out font))
            {
                font=HermesTheme.ScreenFont("Segoe UI",px,style);
                shellFonts.Add(key,font);
            }
            return font;
        }

        private void ArrangeStatus()
        {
            if(statusLine==null || compact || closing || unit<1 || statusLine.Width<10)return;
            int w=statusLine.Width,h=statusLine.Height;
            // Show the gallery hint in its own section. Keep timer and special
            // activity captions even when the composer is occupied.
            bool special=FocusCaption!=null || movieMode;
            int dot=U(14);
            int sw=Math.Min(w/2,TextRenderer.MeasureText(status.Text,status.Font).Width+dot+U(3));
            int remaining=Math.Max(1,w-sw-U(14));
            bool wrap=special || TextRenderer.MeasureText(voiceStatus.Text,voiceStatus.Font).Width>remaining;
            int first=wrap?h/2:h;
            status.Padding=new Padding(dot,0,0,0);
            status.SetBounds(0,0,sw,first);
            voiceStatus.SetBounds(wrap?0:sw+U(14),wrap?first:0,wrap?w:remaining,wrap?h-first:h);
            mode.Visible=special;
            if(special)mode.SetBounds(sw+U(6),0,remaining,first);
            dockTips.SetToolTip(status,status.Text);
            dockTips.SetToolTip(voiceStatus,voiceStatus.Text);
        }

        // Keep the outside edges flush with Edit and All apps. Use the
        // interior space between cells for the only horizontal gutters.
        private Padding PinSpacing(int column)
        {
            int gap=U(5);
            return new Padding(column*gap/3,0,(2-column)*gap/3,U(6));
        }

        // Offer each column the space its longest label actually needs.
        // Solve once per type size/slot change, never during button painting.
        private void MeasurePinColumns()
        {
            if(unit<=0 || lowerPins==null || !console.IsHandleCreated)return;
            // Framework's context-free MeasureText can include overhang
            // padding even with NoPadding. Measure just as the button draws.
            Array.Clear(pinWidths,0,pinWidths.Length);
            Array.Clear(pinFloors,0,pinFloors.Length);
            using(var g=console.CreateGraphics())
            foreach(var row in dockRows.Concat(new[]{lowerPins}))
            foreach(Control pin in row.Controls)
            {
                int col=row.GetColumn(pin);
                var title=pin==watchButton ? "Monitor RAM" : pin.Text;
                const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
                int w=TextRenderer.MeasureText(g,title,pin.Font,Size.Empty,flags).Width;
                int space=pin.Margin.Horizontal+2*Math.Max(2,(int)(3*pin.Font.Height/17f))+1;
                pinWidths[col]=Math.Max(pinWidths[col],space+U(3)+w);
                // Mirror the existing two-line button drawing. Keep an
                // unbroken word such as Calendar or Calculator legible.
                int narrow=w;
                for(int i=title.IndexOf(' ');i>0 && i<title.Length-1;i=title.IndexOf(' ',i+1))
                {
                    int a=TextRenderer.MeasureText(g,title.Substring(0,i),pin.Font,Size.Empty,flags).Width;
                    int b=TextRenderer.MeasureText(g,title.Substring(i+1),pin.Font,Size.Empty,flags).Width;
                    narrow=Math.Min(narrow,Math.Max(a,b));
                }
                pinFloors[col]=Math.Max(pinFloors[col],space+narrow);
            }
            AlignPinColumns();
        }

        private void AlignPinColumns()
        {
            int width=console.ClientSize.Width;
            if(width<=0 || pinWidths[0]==0 || compact || closing)return;
            // Keep equal columns when possible, then allow two-line labels
            // to lend spare space to the longest unbroken word.
            int[] need=pinWidths;
            int spare=width-need[0]-need[1]-need[2];
            if(spare<0)
            {
                need=pinFloors;
                spare=width-need[0]-need[1]-need[2];
            }
            float third=width/3f;
            float first=third, second=third;
            if(spare>=0 && (need[0]>third || need[1]>third || need[2]>third))
            {
                first=need[0]+spare/3f;
                second=need[1]+spare/3f;
            }
            foreach(var row in dockRows.Concat(new[]{lowerPins}))
            {
                if(Math.Abs(row.ColumnStyles[0].Width-100*first/width)<.001f &&
                    Math.Abs(row.ColumnStyles[1].Width-100*second/width)<.001f)continue;
                row.SuspendLayout();
                try
                {
                    row.ColumnStyles[0].Width=100*first/width;
                    row.ColumnStyles[1].Width=100*second/width;
                    row.ColumnStyles[2].Width=100-100*(first+second)/width;
                }
                finally {row.ResumeLayout(true);}
            }
        }

        private void FitDashboard()
        {
            if(dashboard==null || closing)return;
            unit=DashboardScale();
            conversation.AdjustForSurface(compact ? .80f:U(15)*6f/DeviceDpi);
            headline=Math.Max(U(55),ScalePixels(41));
            chat.RowStyles[4].Height=0;
            if(compact)
            {
                miniCommandHost.Padding=Padding.Empty;
                miniPin.Dock=miniClose.Dock=DockStyle.None;
                miniPin.Anchor=miniClose.Anchor=AnchorStyles.Left|AnchorStyles.Top;
                headerHistory.Padding=headerSettings.Padding=Padding.Empty;
                PositionTopIcons(null,EventArgs.Empty);
                return;
            }
            // Commit the top-row measurement in the same layout pass as its
            // icons. A nested DPI fit may otherwise defer caption refresh.
            if(!mediaVisible)root.RowStyles[0].Height=headline;
            shortGutters=UseShortGutters;
            int x=U(shortGutters?14:21);
            root.Padding=new Padding(x,0,x,U(16));
            root.RowStyles[3].Height=0;
            header.Padding=Padding.Empty;
            headerSettings.Padding=headerHistory.Padding=Padding.Empty;
            status.Font=voiceStatus.Font=mode.Font=DashboardFont(13);
            status.ForeColor=voiceStatus.ForeColor=Paper.Note;
            var titleFont=DashboardFont(12);
            timerButton.Margin=Padding.Empty;
            int height=U(36);
            int gap=U(8);
            workButtons.GetControlFromPosition(0,0).Margin=new Padding(0,0,gap/2,0);
            workButtons.GetControlFromPosition(1,0).Margin=new Padding(gap-gap/2,0,0,0);
            foreach(var b in new[]{timerButton,compactToggle,historyButton,settingsButton})
            {
                b.Dock=DockStyle.None;
                b.Margin=new Padding(gap,0,0,0);
                b.Font=DashboardFont(13);
                b.Size=new Size(b==compactToggle?U(98):height,height);
                b.Anchor=b==historyButton||b==settingsButton?AnchorStyles.Top|AnchorStyles.Left:AnchorStyles.None;
            }
            header.ColumnStyles[4].Width=height+gap;
            header.ColumnStyles[3].Width=U(98)+gap;
            header.ColumnStyles[5].Width=header.ColumnStyles[6].Width=height+gap;
            PositionTopIcons(null,EventArgs.Empty);
            ArrangeStatus();
            narrowPins=UseNarrowPins;
            // The narrowest Windows grid needs room for an unbroken
            // "Calendar" label. Trade the two empty gutters for rail width.
            wideDashboard=UseWideDashboard;
            int side=shortGutters?28:narrowPins?27:wideDashboard?21:24;
            dashboard.ColumnStyles[0].Width=dashboard.ColumnStyles[2].Width=side;
            dashboard.ColumnStyles[1].Width=100-2*side;
            int gutter=U(shortGutters?10:narrowPins?14:wideDashboard?56:30);
            centre.Margin=new Padding(gutter,0,gutter,0);
            brand.Font=DashboardFont(24,FontStyle.Bold);
            greeting.Font=DashboardFont(14);
            channel.Font=DashboardFont(12);
            chatTitle.Font=DashboardFont(13);
            ((DesktopButton)undoButton).Face=ButtonFace.End;
            ((DesktopButton)undoButton).GlassIcon=false;
            undoButton.ForeColor=Paper.Note;
            int title=Math.Max(CaptionHeight(brand)+2,U(32));
            int hello=Math.Max(U(27),CaptionHeight(greeting));
            centre.RowStyles[0].Height=title;
            centre.RowStyles[1].Height=Math.Min(U(238),Math.Max(U(105),ClientSize.Height*33/100-title-hello));
            centre.RowStyles[2].Height=hello;
            chat.Padding=Padding.Empty;
            chat.RowStyles[0].Height=U(33);
            var sheetFont=DashboardFont(13);
            leftRail.Font=rightRail.Font=sheetFont;
            console.Font=dockLinks.Font=sheetFont;
            var pinFont=DashboardFont(narrowPins?11:12);
            var rowHeight=Math.Max(U(43),2*pinFont.Height+U(6)+ScalePixels(narrowPins?9:6));
            int count=0;
            foreach(var pinsRow in dockRows.Concat(new[]{lowerPins}))
            {
                pinsRow.Font=sheetFont;
                pinsRow.BackColor=Paper.Card;
                console.RowStyles[count++].Height=pinsRow.Controls.Count==0?0:rowHeight;
                foreach(Control button in pinsRow.Controls)
                {
                    button.Margin=PinSpacing(pinsRow.GetColumn(button));
                    button.Font=pinFont;
                }
            }
            // Unmounted choices must also be ready for an immediate swap.
            foreach(var b in dockButtons.Values)if(b.Parent==null)b.Font=pinFont;
            MeasurePinColumns();
            console.RowStyles[dockRows.Length+1].Height=U(23);
            dockLinks.ColumnStyles[0].Width=U(39);
            dockLinks.ColumnStyles[2].Width=U(75);
            dockLinks.Font=titleFont;
            // Content reserves the rail inset below the final row.
            pcCard.ContentHeight=((dockSlots.Length+2)/3+1)*rowHeight+U(23)+U(12);
            workCard.ContentHeight=galleryCard.ContentHeight=U(49);
            quickCard.ContentHeight=4*Math.Max(U(39),sheetFont.Height+U(13))+U(12);
            foreach(Control b in commands.Controls){b.Margin=new Padding(0,0,0,U(5));b.Font=pinFont;}
            FitInlineSettings();
            foreach(var box in new[]{minimalBox,readReplies,microphoneMute,mute})box.Font=sheetFont;
            int inset=U(shortGutters?7:12);
            leftRail.Metrics(titleFont,U(49),U(10),inset);
            rightRail.Metrics(titleFont,U(49),U(10),inset);
            FitAgenda();
        }

        private void PositionTopIcons(object sender, EventArgs e)
        {
            if(closing)return;
            if(compact)
            {
                foreach(Button b in new[]{miniPin,miniClose})
                {
                    var host=b.Parent;
                    int h=Math.Min(compactToggle.Height,Math.Max(1,host.ClientSize.Height-2));
                    int left=ScalePixels(4);
                    b.SetBounds(left,(host.ClientSize.Height-h)/2,Math.Max(1,host.ClientSize.Width-left),h);
                }
                return;
            }
            foreach(Button b in new Button[]{historyButton,settingsButton})
            {
                var parent=b.Parent;
                b.Location=new Point(parent.ClientSize.Width-b.Width,(parent.ClientSize.Height-b.Height)/2);
            }
        }
    }
}
