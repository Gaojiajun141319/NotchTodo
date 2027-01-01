using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NotchTodo.Core;

namespace NotchTodo.UI
{
    sealed partial class PlacesWindow
    {
        readonly ScrollViewer railScroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly ScrollViewer editorScroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly Expander advanced=new Expander();
        TextBlock heading,draftTitle,location;
        Button apply,remove;
        bool creating,completed;
        string initial,known="",listKey;
        string Fields()=>string.Join("\n",name.Text,aliases.Text,coords.Text,map.IsChecked,phone.Text,pc.Text,once.IsChecked,leave.IsChecked,delay);
        bool CanLeave()=>initial==Fields()||MessageBox.Show(this,"当前地点尚未保存，放弃修改吗？","保留编辑",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        static bool Moved(PlaceRecord a,PlaceRecord b)=>Math.Abs(a.lon-b.lon)>=1e-7||Math.Abs(a.lat-b.lat)>=1e-7;
        static bool SamePoint(PlaceRecord a,PlaceRecord b)=>a!=null&&a.id==b.id&&a.name==b.name&&a.aliases==b.aliases&&
            a.wr==b.wr&&a.ar==b.ar&&a.once==b.once&&!Moved(a,b);
        string ListKey()=>string.Join("|",book.Ordered().Select(p=>p.id+":"+p.rev+":"+p.dirty));
        string DraftName()=>string.IsNullOrWhiteSpace(name.Text)?"新地点":name.Text.Trim();
        void AddDraft(){
            var row=new DockPanel();
            var tag=Label("编辑中",11,muted);DockPanel.SetDock(tag,Dock.Right);row.Children.Add(tag);
            var plus=Label("＋  ",15,ink);row.Children.Add(plus);
            draftTitle=Label(DraftName(),14);draftTitle.TextTrimming=TextTrimming.CharacterEllipsis;
            draftTitle.TextWrapping=TextWrapping.NoWrap;row.Children.Add(draftTitle);
            var draft=new Border{Background=B("#25F6B741"),BorderBrush=B("#C9EDAB38"),BorderThickness=new Thickness(1),
                Margin=new Thickness(0,5,5,6),Padding=new Thickness(12,10,10,10),CornerRadius=new CornerRadius(10),Child=row};
            draft.MouseLeftButtonDown+=(_,__)=>name.Focus();
            list.Children.Add(draft);
        }
        void KnownPoint(string label){
            known=coords.Text.Trim();map.IsEnabled=false;map.IsChecked=false;location.Text=label;
        }
        string WithDistance(double x,double y,string label){
            if(!creating&&editing!=null){
                double distance=new System.Device.Location.GeoCoordinate(editing.lat,editing.lon).GetDistanceTo(new System.Device.Location.GeoCoordinate(y,x));
                if(distance>=1)label+="  ·  距原位置约 "+Math.Round(distance)+" 米";
            }
            return label;
        }
        void SetPoint(double x,double y,string label){
            coords.Text=FormattableString.Invariant($"{x:F7}, {y:F7}");
            KnownPoint(WithDistance(x,y,label));
        }
        void ManualPreview(){
            if(!map.IsEnabled)return;
            location.Text="手动坐标 · 保存前请核对";
            var pair=coords.Text.Split(new[]{',','，',' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(pair.Length!=2||!double.TryParse(pair[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var x)
                ||!double.TryParse(pair[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var y)
                ||!(Math.Abs(x)<=180&&Math.Abs(y)<=90))return;
            if(map.IsChecked==true){var fix=PlaceRecord.FromMap(x,y);x=fix[0];y=fix[1];}
            location.Text=WithDistance(x,y,map.IsChecked==true?"地图坐标 · 保存时转换":"系统坐标");
        }
        void PasteMap(bool tencent){
            var raw=Clipboard.GetText().Trim().Split(new[]{',','，',' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(raw.Length!=2){message.Text="请只复制一对坐标";return;}
            var value=tencent?raw[1]+", "+raw[0]:raw[0]+", "+raw[1];
            if(value==known)return;
            coords.Text=value;map.IsChecked=map.IsEnabled;ManualPreview();
        }
        bool CheckPrecision(string[] pair){
            if(!map.IsEnabled||!pair.Any(v=>!v.Contains(".")||v.Split('.')[1].Length<=2))return true;
            return MessageBox.Show(this,"坐标只保留了两位或更少小数，可能偏离数百米。建议使用当前位置或更精确的选点。仍要保存吗？",
                "定位精度不足",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void CancelLookup(){

        }

        Button currentRow;
        Button[] rows;
        bool moving;
        Point pressed;
        int origin,target;
        double startY,step;
        readonly DispatcherTimer hold=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(340)};
        readonly DispatcherTimer edge=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        static void Slide(Button row,double y){
            var t=(TranslateTransform)row.RenderTransform;
            var from=t.Y;t.BeginAnimation(TranslateTransform.YProperty,null);t.Y=y;
            if(SystemParameters.ClientAreaAnimation&&Math.Abs(from-y)>.2)
                t.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(from,y,TimeSpan.FromMilliseconds(165)){
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        }
        void WireMove(Button row,string id){
            row.Tag=id;row.RenderTransform=new TranslateTransform();
            row.PreviewMouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;
                if(currentRow!=null)return;
                if(!row.CaptureMouse())return;
                currentRow=row;row.Focus();pressed=e.GetPosition(railScroll);startY=e.GetPosition(list).Y;
                hold.Tick+=Lift;hold.Start();
            };
            row.PreviewMouseMove+=(_,e)=>{
                if(row!=currentRow)return;
                if(!moving&&(pressed-e.GetPosition(railScroll)).Length>7){EndMove(false);return;}
                if(moving)MoveRow();
            };
            row.PreviewMouseLeftButtonUp+=(_,e)=>{
                if(row!=currentRow)return;
                e.Handled=true;bool click=!moving&&row.IsMouseOver;EndMove(true);
                if(click)row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            row.LostMouseCapture+=(_,__)=>{if(currentRow==row)EndMove(false);};
        }
        void Lift(object sender,EventArgs args){
            hold.Stop();rows=list.Children.OfType<Button>().ToArray();
            if(currentRow==null||rows.Length<2||Mouse.LeftButton!=MouseButtonState.Pressed)return;
            moving=true;origin=target=Array.IndexOf(rows,currentRow);
            step=currentRow.ActualHeight+currentRow.Margin.Top+currentRow.Margin.Bottom;
            currentRow.Background=surface;currentRow.Cursor=Cursors.SizeNS;Panel.SetZIndex(currentRow,5);
            currentRow.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=14,ShadowDepth=3,Opacity=.29};
            PreviewKeyDown+=EscapeMove;edge.Tick+=ScrollEdge;edge.Start();MoveRow();
        }
        void EscapeMove(object s,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;EndMove(false);}}
        void ScrollEdge(object sender,EventArgs args){
            if(Mouse.LeftButton!=MouseButtonState.Pressed){EndMove(false);return;}
            double y=Mouse.GetPosition(railScroll).Y;
            int delta=y<27?-6:y>railScroll.ActualHeight-27?6:0;
            if(delta!=0){railScroll.ScrollToVerticalOffset(railScroll.VerticalOffset+delta);MoveRow();}
        }
        void MoveRow(){
            double dy=Math.Max(-origin*step,Math.Min((rows.Length-1-origin)*step,Mouse.GetPosition(list).Y-startY));
            ((TranslateTransform)currentRow.RenderTransform).Y=dy;
            int at=origin+(int)Math.Round(dy/step);if(at==target)return;
            target=at;
            for(int i=0;i<rows.Length;i++)if(i!=origin)
                Slide(rows[i],i>origin&&i<=target?-step:i<origin&&i>=target?step:0);
        }
        void EndMove(bool save){
            if(currentRow==null)return;
            hold.Stop();hold.Tick-=Lift;edge.Stop();edge.Tick-=ScrollEdge;PreviewKeyDown-=EscapeMove;
            var row=currentRow;currentRow=null;row.ReleaseMouseCapture();
            if(!moving)return;
            moving=false;
            var order=rows.Select(r=>(string)r.Tag).ToList();
            var delta=((TranslateTransform)row.RenderTransform).Y;
            if(save&&origin!=target){
                var id=order[origin];order.RemoveAt(origin);order.Insert(target,id);
                try{if(listKey!=ListKey())throw new InvalidOperationException();book.Reorder(order.ToArray());}
                catch{message.Text="地点列表已变动或写入失败，请重新排序";}
            }
            DrawPlaces();
            foreach(var b in list.Children.OfType<Button>()){
                var was=Array.FindIndex(rows,x=>Equals(x.Tag,b.Tag));if(was<0)continue;
                int now=list.Children.IndexOf(b)-(creating?1:0);
                ((TranslateTransform)b.RenderTransform).Y=(was-now)*step+(was==origin?delta:((TranslateTransform)rows[was].RenderTransform).Y);
                Slide(b,0);
            }
        }
    }
}