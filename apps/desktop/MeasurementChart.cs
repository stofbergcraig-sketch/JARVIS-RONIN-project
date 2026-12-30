using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class MeasurementChart
    {
        private readonly string[][] rows;
        internal readonly string[] Labels;
        internal readonly int[] Numeric;
        internal readonly int FrameTime;

        internal MeasurementChart(string csv)
        {
            var table = LocalBriefSource.CsvRows(csv).Take(20002).ToArray();
            if (table.Length < 3 || table.Length > 20001)
                throw new InvalidDataException("Choose a header and 2 to 20,000 data rows.");
            Labels = table[0];
            if (Labels.Length > 64 || Labels.Any(x=>x.Length==0 || x.Length>64 || x.Any(char.IsControl)) ||
                Labels.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Labels.Length ||
                table.Any(row=>row.Length!=Labels.Length))
                throw new InvalidDataException("Use unique column headers, up to 64 columns and the same number of fields in every row.");
            rows = table.Skip(1).ToArray();
            Numeric = Enumerable.Range(0, Labels.Length).Where(i=>rows.All(row=>{
                double value;
                return double.TryParse(row[i], NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                    Math.Abs(value) <= 1e15;
            })).ToArray();
            if (Numeric.Length==0) throw new InvalidDataException("Choose a CSV with a complete numeric column using decimal points.");
            FrameTime = Array.FindIndex(Labels,x=>x.Equals("MsBetweenPresents",StringComparison.OrdinalIgnoreCase));
            if (FrameTime<0) return;
            foreach (string name in new[]{"Application","ProcessID","SwapChainAddress"})
            {
                int index=Array.FindIndex(Labels,x=>x.Equals(name,StringComparison.OrdinalIgnoreCase));
                if(index>=0 && rows.Any(row=>row[index]!=rows[0][index]))
                    throw new InvalidDataException("Filter the capture to one application, process and swap chain before plotting.");
            }
            if(!Numeric.Contains(FrameTime) || Values(FrameTime).Any(v=>v<=0))
                throw new InvalidDataException("Remove incomplete or zero frame intervals before plotting.");
        }

        private double[] Values(int column)
        {
            return rows.Select(row=>double.Parse(row[column],NumberStyles.Float,CultureInfo.InvariantCulture)).ToArray();
        }

        internal Bitmap Draw(int column, Color accent, out string summary)
        {
            var y=Values(column);
            summary = y.Length+" samples   ·   min "+y.Min().ToString("G5")+"   ·   mean "+y.Average().ToString("G5")+
                "   ·   max "+y.Max().ToString("G5");
            if (column==FrameTime) summary+="   ·   "+(1000/y.Average()).ToString("F1",CultureInfo.InvariantCulture)+" FPS across this capture";
            var plot=new ScottPlot.Plot(950,480);
            plot.Style(figureBackground:Color.Black,dataBackground:Color.Black,grid:Color.FromArgb(39,39,44),tick:Color.White,axisLabel:Color.White);
            plot.XLabel("Sample in file order");
            plot.YLabel(Labels[column]);
            plot.AddScatter(Enumerable.Range(1,y.Length).Select(i=>(double)i).ToArray(),y,color:accent,markerSize:y.Length<100?4:0);
            return plot.Render();
        }

        internal static void Open(Form owner, Color accent)
        {
            using(var pick=new OpenFileDialog{Filter="Measurement CSV|*.csv",CheckFileExists=true})
            {
                if(pick.ShowDialog(owner)!=DialogResult.OK)return;
                try
                {
                    MeasurementChart data;
                    using(var file=new LocalPaths(pick.FileName,false))
                    using(var stream=new FileStream(file.Pathname,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var reader=new StreamReader(stream,new UTF8Encoding(false,true)))
                    {
                        if(stream.Length>4*1024*1024)throw new InvalidDataException("Select a CSV smaller than 4 MiB.");
                        data=new MeasurementChart(reader.ReadToEnd());
                    }
                    using(var viewer=new Form{Text=RoninIdentity.Display + " · "+Path.GetFileName(pick.FileName),Size=new Size(920,575),
                        MinimumSize=new Size(550,355),StartPosition=FormStartPosition.CenterParent,Padding=new Padding(16),
                        BackColor=Color.Black,ForeColor=owner.ForeColor,Font=owner.Font,Icon=owner.Icon})
                    {
                        var chart=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom};
                        var series=new SettingsChoice{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Measurement"};
                        HermesTheme.StyleChoice(series);
                        var info=new Label{Dock=DockStyle.Bottom,Height=56,ForeColor=accent};
                        viewer.Controls.Add(chart);viewer.Controls.Add(series);viewer.Controls.Add(info);
                        foreach(int i in data.Numeric)series.Items.Add(data.Labels[i]);
                        series.SelectedIndexChanged+=delegate{
                            if(series.SelectedIndex<0)return;
                            string summary;
                            var previous=chart.Image;
                            chart.Image=data.Draw(data.Numeric[series.SelectedIndex],accent,out summary);
                            if(previous!=null)previous.Dispose();
                            info.Text=summary;
                        };
                        try {
                            series.SelectedIndex=Math.Max(0,Array.IndexOf(data.Numeric,data.FrameTime));
                            viewer.ShowDialog(owner);
                        }
                        finally { if(chart.Image!=null)chart.Image.Dispose(); }
                    }
                }
                catch(InvalidDataException error){MessageBox.Show(owner,error.Message,"Measurements");}
                catch(Exception error){
                    if(!(error is IOException || error is ArgumentException || error is UnauthorizedAccessException ||
                        error is System.ComponentModel.Win32Exception || error is OverflowException))throw;
                    MessageBox.Show(owner,"Could not plot this file. Choose a readable local CSV.","Measurements");
                }
            }
        }
    }
}
