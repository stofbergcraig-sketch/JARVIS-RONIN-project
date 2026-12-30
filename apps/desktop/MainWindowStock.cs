using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;
using StockItem=Hermes.Storage.WorkshopStock.Line;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Action<StockItem> draftStock;
        private Action<string> viewStock;
        private void InventoryRequest(string prompt,CommandSource source,ref bool handled)
        {
            string text=prompt.ToLowerInvariant();
            if(Regex.IsMatch(text,@"^(?:add|record|log)\b.*\b(?:stock|inventory)$"))
            {
                handled=true;
                var draft=WorkshopStock.Draft(prompt);
                OpenPersonalTool(PersonalTool.Inventory);
                if(draftStock!=null && draft!=null){draftStock(draft);personal.Current.Note("Check the quantity and details, then select Save item. The draft hasn’t changed your stock.");}
                else personal.Current.Note("Try “Add four M6 bolts in drawer 2 to my inventory”.");
                return;
            }
            var query=Regex.Match(text,@"^(?:(?:find|show|check|list|do i have|where (?:are|is)|how (?:many|much)) (?<item>.{1,95}?)(?: do (?:i|we) have| have i got)? (?:in|on) (?:my |the |our )?(?:workshop )?(?:stock|inventory)|(?:check|show|open|search)(?: my| the)? (?:workshop )?(?:inventory|stock) for (?<item>.{1,95})|what(?:'s| is) (?<item>low) (?:in|on) (?:my |the )?(?:workshop )?(?:inventory|stock))$");
            bool implicitStock=!query.Success && viewStock!=null && text!="show low stock" && text!="what's low in the workshop";
            if(implicitStock)
                query=Regex.Match(text,@"^(?:(?:do i have|where are|where is) (?<item>.{1,95}?)|how (?:many|much) (?<item>.{1,95}?) (?:do (?:i|we) have|have i got))$");
            if(!query.Success && text!="show low stock" && text!="what's low in the workshop")return;
            string match=query.Success?query.Groups["item"].Value:"low";
            var rows=settings.ReadPersonal<WorkshopStock>().Search(match).ToList();
            if(implicitStock && rows.Count==0)return;
            handled=true;
            if(viewStock!=null)viewStock(match);
            string reply=rows.Count==0?"I found no matching stock records.":String.Join(". ",rows.Take(3).Select(i=>i.Summary))+".";
            if(rows.Count>3)reply+=" "+(rows.Count-3)+" more in Workshop inventory.";
            ReportFileText(reply,ShouldReadAttachment(source));
        }
        private static bool StockNumber(string text,out decimal n)
        {
            return Decimal.TryParse(text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n);
        }
        private void InventoryPage(ToolSheet sheet)
        {
            var book=settings.ReadPersonal<WorkshopStock>();
            var filter=sheet.Section("Filter by item, size or location");
            bool lowOnly=false;
            var search=sheet.Field("Filter stock","",90);
            var list=sheet.List("Stock list",118);
            var mode=sheet.Section("New item");
            var category=ToolSheet.Picker("Stock category",WorkshopStock.Categories);
            var name=ToolSheet.Editor("Stock name","",80);
            var detail=ToolSheet.Editor("Stock detail","",80);
            var location=ToolSheet.Editor("Location","",75);
            var unit=ToolSheet.Picker("Stock unit",WorkshopStock.Units);
            var amount=ToolSheet.Editor("In stock","1",11);
            var minimum=ToolSheet.Editor("Low at","0",11);
            sheet.Fields(ToolSheet.Titled(name,"Item"),ToolSheet.Titled(category,"Category"));
            sheet.Fields(ToolSheet.Titled(detail,"Dimensions or grade"),ToolSheet.Titled(location,"Location"));
            sheet.Fields(ToolSheet.Titled(amount,"In stock"),ToolSheet.Titled(unit,"Unit"),ToolSheet.Titled(minimum,"Warn at or below"));
            StockItem editing=null;
            Action<StockItem> fill=line=>{
                mode.Text=editing==null?"New item":"Edit selected item";
                name.Text=line==null?"":line.Name;location.Text=line==null?"":line.Location;
                detail.Text=line==null?"":line.Detail;unit.SelectedItem=line==null?"pieces":line.Unit;
                category.SelectedItem=line==null?"Material":line.Category;
                amount.Text=line==null?"1":line.Quantity.ToString(CultureInfo.InvariantCulture);
                minimum.Text=line==null?"0":line.Minimum.ToString(CultureInfo.InvariantCulture);
            };
            Action redraw=()=>{
                list.BeginUpdate();
                list.Items.Clear();
                filter.Text=lowOnly?"Low stock · filter by item, size or location":"Filter by item, size or location";
                list.Items.AddRange(book.Search(search.Text).Where(i=>!lowOnly || i.Low)
                    .OrderByDescending(i=>i.Low).ThenBy(i=>i.Name).Cast<object>().ToArray());
                list.EndUpdate();
                sheet.Note(list.Items.Count+" matching    ·    "+book.Items.Count(i=>i.Low)+" low across the workshop");
            };
            list.SelectedIndexChanged+=delegate {
                if(list.SelectedItem==null)return;
                editing=(StockItem)list.SelectedItem;fill(editing);
            };
            search.TextChanged+=delegate {editing=null;fill(null);redraw();};
            draftStock=draft=>{search.Clear();list.ClearSelected();editing=null;fill(draft);};
            viewStock=q=>{
                lowOnly=q=="low";
                editing=null;fill(null);
                search.Text=lowOnly?"":q;
                redraw();
            };
            sheet.Disposed+=delegate {draftStock=null;viewStock=null;};
            Action save=()=>{
                decimal qty,warn;
                string u=(string)unit.SelectedItem;
                if(String.IsNullOrWhiteSpace(name.Text) || !StockNumber(amount.Text,out qty) || !StockNumber(minimum.Text,out warn) ||
                    !WorkshopStock.AmountValid(qty,u) || !WorkshopStock.AmountValid(warn,u))
                {sheet.Note("Add a name and non-negative amounts up to one million. Use whole pieces, sheets and boxes.");return;}
                var row=new StockItem{Category=(string)category.SelectedItem,Name=name.Text.Trim(),Unit=u,Quantity=qty,
                    Minimum=warn,Location=location.Text.Trim(),Detail=detail.Text.Trim()};
                if(book.Items.Any(i=>i!=editing && WorkshopStock.Same(row,i)))
                {sheet.Note("Already listed. Select the existing entry and update its quantity.");return;}
                var update=new WorkshopStock();update.Items.AddRange(book.Items);
                if(editing!=null)
                {
                    int old=update.Items.IndexOf(editing);
                    if(old<0){sheet.Note("Select the item again.");return;}
                    update.Items[old]=row;
                }
                else update.Items.Add(row);
                settings.SavePersonal(update);book=update;lowOnly=false;search.Clear();redraw();list.SelectedItem=row;
                sheet.Note("Saved "+row.Amount+(row.Low?"    ·    Low stock":""));
            };
            sheet.Line(sheet.Button("Save item",save),sheet.Button("New item",()=>{draftStock(null);name.Focus();}),
                sheet.Button("Low stock",()=>viewStock("low")),sheet.Button("All stock",()=>viewStock("")),
                sheet.Button("Remove item",()=>{
                    if(editing==null || !SanityCheck.Confirm(sheet.FindForm(),"Remove item",
                        "Remove the stock record for "+editing.Name+"? Other stock stays unchanged.",
                        "Cancel to keep the record. Edit the quantity instead if the item is running low."))return;
                    var update=new WorkshopStock();update.Items.AddRange(book.Items.Where(i=>i!=editing));
                    settings.SavePersonal(update);book=update;draftStock(null);redraw();
                }));
            redraw();
        }
    }
}
