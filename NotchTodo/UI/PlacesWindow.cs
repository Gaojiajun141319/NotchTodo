using System;
using System.Globalization;
using System.Linq;
using System.Diagnostics;
using System.Device.Location;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using NotchTodo.Core;

namespace NotchTodo.UI
{
    sealed partial class PlacesWindow : Window
    {
        readonly PlaceBook book=PlaceBook.Current;
        readonly TodoItem note;
        readonly Brush ink,muted,gold,surface,field;
        readonly StackPanel list=new StackPanel(),form=new StackPanel();
        readonly TextBox name=new TextBox(),aliases=new TextBox(),coords=new TextBox(),phone=new TextBox(),pc=new TextBox();
        readonly CheckBox map=new CheckBox(),once=new CheckBox(),leave=new CheckBox();
        int delay;
        readonly StackPanel durations=new StackPanel{Orientation=Orientation.Horizontal};
        void Delay(int value){
            delay=value;durations.Children.Clear();
            foreach(int sec in new[]{0,60,180})durations.Children.Add(Btn(sec==0?"立即":(sec/60)+" 分钟",()=>Delay(sec),sec==delay));
            durations.IsEnabled=leave.IsChecked!=true;
            durations.Opacity=durations.IsEnabled?1:.42;
        }
        readonly TextBlock message=new TextBlock(),status=new TextBlock();
        readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        GeoCoordinateWatcher locator;
        PlaceRecord editing;
        static PlacesWindow active;
        static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        internal static void Open(bool dark,TodoItem note=null,string hint="",MapMatch selected=null){
            if(active!=null&&active.note==note&&selected==null){active.Activate();return;}
            active?.Close();if(active!=null)return;active=new PlacesWindow(dark,note,hint);
            if(selected!=null){
                active.Edit(null,selected.name);
                var point=selected.Create();
                active.SetPoint(point.lon,point.lat,selected.address);
                active.once.IsChecked=true;active.message.Text="请核对位置 · "+selected.address;
            }
            active.Show();active.Activate();
        }
        internal static void Shutdown(){if(active!=null){active.completed=true;active.Close();}}
        TextBlock Label(string text,double size=13,Brush color=null)=>new TextBlock{Text=text,FontSize=size,Foreground=color??ink,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        Button Btn(string text,Action click,bool primary=false){
            var b=new Button{Content=text,FontSize=13,FontWeight=FontWeights.Medium,Background=primary?gold:field,
                Padding=new Thickness(13,8,13,8),Foreground=primary?B("#272019"):ink,Cursor=System.Windows.Input.Cursors.Hand,Margin=new Thickness(0,0,7,0)};
            b.Template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border CornerRadius='9' Padding='{TemplateBinding Padding}' Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Opacity' Value='0.78'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.56'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            b.Click+=(_,__)=>{try{click();}catch{message.Text="操作未完成，请检查权限或填写内容";}};return b;
        }
        StackPanel Row(params UIElement[] kids){var box=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,6)};foreach(var k in kids)box.Children.Add(k);return box;}
        Border Input(TextBox t,int max=40){
            t.Foreground=ink;t.CaretBrush=ink;t.Background=Brushes.Transparent;t.BorderThickness=new Thickness(0);t.MaxLength=max;
            return new Border{Background=field,CornerRadius=new CornerRadius(9),Child=t,Padding=new Thickness(11,9,11,9),Margin=new Thickness(0,5,0,9)};
        }
        CheckBox Toggle(CheckBox c,string title,bool value,Action<bool> action=null){
            c.Content=title;c.Foreground=ink;c.IsChecked=value;c.Margin=new Thickness(0,5,12,5);c.VerticalContentAlignment=VerticalAlignment.Center;
            c.Cursor=System.Windows.Input.Cursors.Hand;
            c.Template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'><StackPanel Orientation='Horizontal'><Border x:Name='track' Background='#84848C' Width='33' Height='20' CornerRadius='10' Margin='0,0,9,0'><Ellipse x:Name='thumb' Width='14' Height='14' Margin='3' Fill='White' HorizontalAlignment='Left'/></Border><ContentPresenter VerticalAlignment='Center'/></StackPanel><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='track' Property='Background' Value='#ECA934'/><Setter TargetName='thumb' Property='HorizontalAlignment' Value='Right'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            if(action!=null)c.Click+=(_,__)=>{try{action(c.IsChecked==true);book.Save();book.Tick();UpdateStatus();}catch{status.Text="无法保存设置";}};
            return c;
        }
        PlacesWindow(bool dark,TodoItem item,string hint){
            note=item;Title="NotchTodo  ·  地点提醒";Width=800;Height=Math.Min(775,SystemParameters.WorkArea.Height-24);MinWidth=715;MinHeight=460;
            FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=13;WindowStartupLocation=WindowStartupLocation.CenterScreen;
            ink=B(dark?"#F5F5F7":"#212329");muted=B(dark?"#ACADB6":"#666A74");gold=B("#F5BA4C");
            field=B(dark?"#323237":"#EEEFF3");surface=B(dark?"#232326":"#FFFFFF");Background=B(dark?"#19191C":"#F6F5F2");
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(247)});grid.ColumnDefinitions.Add(new ColumnDefinition());
            var rail=new DockPanel{Margin=new Thickness(20)};
            var header=new StackPanel();
            header.Children.Add(Label("常用地点",21));header.Children.Add(Row(Btn("＋  新增地点",()=>{if(CanLeave()){Edit(null,"");name.Focus();}})));
            header.Children.Add(Label("长按拖动排序",11,muted));
            DockPanel.SetDock(header,Dock.Top);rail.Children.Add(header);
            var controls=new StackPanel();
            controls.Children.Add(Toggle(new CheckBox(),"本机地点提醒",book.data.enabled,v=>book.data.enabled=v));
            controls.Children.Add(Toggle(new CheckBox(),"识别备忘中的地点",book.data.prompt,v=>book.data.prompt=v));
            var smart=new CheckBox();
            controls.Children.Add(Toggle(smart,"智能关联，可撤销",!book.data.askAlways,v=>book.data.askAlways=!v));
            smart.ToolTip="关闭后每次询问。关闭「识别备忘中的地点」可仅手动设置。";
            controls.Children.Add(Row(Btn("定位权限 ↗",()=>OpenUrl("ms-settings:privacy-location"))));
            status.Foreground=muted;status.TextWrapping=TextWrapping.Wrap;status.FontSize=12;controls.Children.Add(status);
            var preferences=new ScrollViewer{Content=controls,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            preferences.SetBinding(MaxHeightProperty,new System.Windows.Data.Binding("ActualHeight"){Source=rail,Converter=new RailLimit()});
            DockPanel.SetDock(preferences,Dock.Bottom);rail.Children.Add(preferences);
            rail.Children.Add(railScroll);railScroll.Content=list;grid.Children.Add(rail);
            form.Margin=new Thickness(23,20,18,20);
            var sheet=new Border{Background=surface,CornerRadius=new CornerRadius(18),Margin=new Thickness(0,12,12,12),
                Child=editorScroll};editorScroll.Content=form;
            Grid.SetColumn(sheet,1);grid.Children.Add(sheet);Content=grid;
            heading=Label("",19);form.Children.Add(heading);
            if(note!=null){var preview=Label(note.Text,13,muted);preview.MaxHeight=38;preview.Margin=new Thickness(0,5,0,3);form.Children.Add(preview);}
            var nameLabel=Label("名称",12,muted);nameLabel.Margin=new Thickness(0,9,0,0);form.Children.Add(nameLabel);form.Children.Add(Input(name));
            form.Children.Add(Label("别名   ·   用逗号分隔",12,muted));form.Children.Add(Input(aliases,160));

            form.Children.Add(Row(Btn("当前位置",Locate),Btn("高德选点 ↗",()=>{advanced.IsExpanded=true;OpenUrl("https://lbs.amap.com/tools/picker/");})));
            location=Label("",12,muted);form.Children.Add(location);
            var panel=new StackPanel();advanced.Content=panel;advanced.Header="高级设置 · 手动输入坐标";
            advanced.Foreground=muted;advanced.Margin=new Thickness(0,8,0,3);form.Children.Add(advanced);
            panel.Children.Add(Input(coords,75));
            panel.Children.Add(Toggle(map,"高德 / 腾讯（GCJ-02）",false));
            panel.Children.Add(Row(Btn("粘贴腾讯坐标",()=>PasteMap(true)),Btn("粘贴高德坐标",()=>PasteMap(false))));
            panel.Children.Add(Label("手填经度在前，纬度在后。「粘贴腾讯坐标」会自动交换顺序。",11,muted));
            map.Click+=(_,__)=>ManualPreview();
            name.TextChanged+=(_,__)=>{if(draftTitle!=null)draftTitle.Text=DraftName();};
            coords.TextChanged+=(_,__)=>{
                CancelLookup();locator?.Dispose();locator=null;
                map.IsEnabled=coords.Text.Trim()!=known&&coords.Text.Trim()!="";
                if(!map.IsEnabled)map.IsChecked=false;
                if(map.IsEnabled)ManualPreview();else location.Text="";
            };
            var a=Input(phone,4);a.Width=74;var b=Input(pc,4);b.Width=74;
            form.Children.Add(Row(Label("手机半径  "),a,Label(" 米       电脑半径  "),b,Label(" 米")));
            if(note!=null){
                form.Children.Add(Row(Toggle(leave,"离开时提醒",false),Toggle(once,"仅用于这条备忘",false)));
                leave.Click+=(_,__)=>Delay(delay);
                form.Children.Add(Row(Label("到达后    ",13,muted),durations));
            }
            message.TextWrapping=TextWrapping.Wrap;message.Foreground=dark?gold:B("#985800");message.MinHeight=26;form.Children.Add(message);
            apply=Btn("",Commit,true);remove=Btn("删除地点",Remove);
            var actions=Row(apply,remove);
            if(item!=null)actions.Children.Add(Btn("解除提醒",()=>{book.Bind(note.Id,null,false,0);completed=true;Close();}));
            form.Children.Add(actions);
            var link=item==null?null:book.Link(item.Id);
            Edit(book.Place(link?.pid)??(item==null?null:book.Match(item.Text)),hint);
            UpdateStatus();pulse.Tick+=(_,__)=>UpdateStatus();pulse.Start();
            Closing+=(_,e)=>{if(!completed&&!CanLeave())e.Cancel=true;};
            Closed+=(_,__)=>{EndMove(false);CancelLookup();pulse.Stop();locator?.Dispose();locator=null;active=null;};
        }
        sealed class RailLimit:System.Windows.Data.IValueConverter {
            public object Convert(object value,Type type,object parameter,System.Globalization.CultureInfo culture)=>Math.Max(150,(double)value-232);
            public object ConvertBack(object value,Type type,object parameter,System.Globalization.CultureInfo culture)=>throw new NotSupportedException();
        }
        void UpdateStatus(){if(!moving&&currentRow==null&&listKey!=ListKey())DrawPlaces();status.Text=book.Status;}
        static void OpenUrl(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
        void Edit(PlaceRecord p,string hint){
            EndMove(false);CancelLookup();locator?.Dispose();locator=null;
            creating=p==null;editing=p?.Copy()??new PlaceRecord{name=hint??""};
            heading.Text=creating?"新增地点":note==null?"编辑地点 · "+p.name:"为备忘设置地点";
            apply.Content=note!=null?"保存并绑定":creating?"添加地点":"保存修改";
            remove.Visibility=creating?Visibility.Collapsed:Visibility.Visible;
            advanced.IsExpanded=false;editorScroll.ScrollToTop();
            name.Text=editing.name;aliases.Text=editing.aliases;map.IsChecked=false;
            phone.Text=editing.ar.ToString();pc.Text=editing.wr.ToString();
            if(p==null){coords.Clear();KnownPoint("");}else SetPoint(p.lon,p.lat,"已保存的位置");
            once.IsChecked=editing.once;once.IsEnabled=p==null||p.once;
            var l=note==null?null:book.Link(note.Id);
            leave.IsChecked=l?.leave??(note?.Text.Contains("离开")==true);
            Delay(l?.dwell??0);
            message.Text=l?.fired==true?"已提醒过，重新绑定可再次触发":"";

            initial=Fields();DrawPlaces();
            if(creating)railScroll.ScrollToTop();
            else list.Children.OfType<Button>().FirstOrDefault(b=>Equals(b.Tag,editing.id))?.BringIntoView();
        }
        void DrawPlaces(){
            listKey=ListKey();list.Children.Clear();draftTitle=null;
            if(creating)AddDraft();
            foreach(var place in book.Ordered()){
                var button=Btn(place.name,()=>{if(CanLeave())Edit(book.Place(place.id),"");});button.Margin=new Thickness(0,3,5,3);
                WireMove(button,place.id);
                var tile=new DockPanel{Width=158};
                var mark=new System.Windows.Shapes.Path{Data=Geometry.Parse("M10,18 C9,17 3,11 3,7 A7,7 0 1 1 17,7 C17,11 11,17 10,18 Z M12.5,7 A2.5,2.5 0 1 1 7.5,7 A2.5,2.5 0 1 1 12.5,7"),Stroke=ink,StrokeThickness=1.5,Margin=new Thickness(0,4,10,0),VerticalAlignment=VerticalAlignment.Center};
                tile.Children.Add(mark);var grip=Label("⠿",15,muted);DockPanel.SetDock(grip,Dock.Right);tile.Children.Add(grip);
                var lines=new StackPanel();
                var title=Label(place.name,14);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;
                lines.Children.Add(title);lines.Children.Add(Label("电脑 "+place.wr+" · 手机 "+place.ar+" m",10.5,muted));tile.Children.Add(lines);button.Content=tile;
                if(!creating&&place.id==editing.id){button.Background=B("#30F6B741");mark.Stroke=B("#E9A42C");}
                button.ToolTip=place.aliases+" · "+place.wr+" 米";list.Children.Add(button);
            }
            if(list.Children.Count==0)list.Children.Add(Label("添加第一个地点，就能在备忘里用别名识别。",12,muted));
        }
        void Locate(){
            CancelLookup();message.Text="正在获取位置…";locator?.Dispose();
            var current=locator=new GeoCoordinateWatcher(GeoPositionAccuracy.High);
            current.PositionChanged+=(_,e)=>Dispatcher.BeginInvoke(new Action(()=>{
                if(current!=locator||e.Position.Location.IsUnknown||DateTimeOffset.UtcNow-e.Position.Timestamp>TimeSpan.FromMinutes(2))return;
                var v=e.Position.Location;SetPoint(v.Longitude,v.Latitude,"当前位置");
                message.Text="定位精度约 "+Math.Ceiling(v.HorizontalAccuracy)+" 米，请核对";current.Dispose();locator=null;
            }));
            current.Start(false);
            var end=new DispatcherTimer{Interval=TimeSpan.FromSeconds(22)};
            end.Tick+=(_,__)=>{end.Stop();if(current==locator){current.Dispose();locator=null;message.Text="未获取到位置，可检查权限或使用高德选点";}};end.Start();
        }
        void Commit(){
            var xy=coords.Text.Split(new[]{',','，',' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(xy.Length==2&&double.TryParse(xy[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var second)&&second>90&&second<=180){
                advanced.IsExpanded=true;message.Text="请把经度放在前面。腾讯网页坐标需要交换顺序并开启 GCJ-02。";return;
            }
            if(name.Text.Trim().Length==0||xy.Length!=2||!double.TryParse(xy[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var x)||
                !double.TryParse(xy[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var y)||!(Math.Abs(x)<=180&&Math.Abs(y)<=90)){
                message.Text=string.IsNullOrWhiteSpace(name.Text)?"请填写地点名称":"请先选定位置，或在高级设置中输入经纬度";return;
            }
            if(!int.TryParse(phone.Text,out int ar)||!int.TryParse(pc.Text,out int wr)||Math.Min(ar,wr)<100||Math.Max(ar,wr)>3000){message.Text="半径范围为 100 到 3000 米";return;}
            var original=editing;
            if(!CheckPrecision(xy)||editing!=original)return;
            if(map.IsChecked==true){var pair=PlaceRecord.FromMap(x,y);x=pair[0];y=pair[1];}
            var p=editing.Copy();p.name=name.Text.Trim();p.aliases=aliases.Text.Trim();p.lon=x;p.lat=y;p.wr=wr;p.ar=ar;p.once=once.IsChecked==true;
            if(book.List.Any(t=>t.id!=p.id&&t.name==p.name)){message.Text="名称已存在，请选择左侧地点";return;}
            if(creating){
                p.id=PlaceRecord.NewId();
                book.Insert(p);
            }else{
            var live=book.Place(p.id);
            if(live==null||!SamePoint(live,editing)){message.Text="此地点已经变动，请重新选择";return;}
            if((editing.name!=p.name||Moved(editing,p))&&MessageBox.Show(this,
                "将修改已有地点「"+editing.name+"」"+(editing.name!=p.name?"的名称为「"+p.name+"」":"")+(Moved(editing,p)?"，并更新位置":"")+"。\n如需另建地点，请选“否”后点击「新增地点」。",
                "确认修改已有地点",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            live=book.Place(p.id);
            if(editing!=original||!SamePoint(live,original)){message.Text="地点已变化，请重新选择";return;}
            if(SamePoint(live,p))p=live;
            else book.Put(p);
            }
            if(note!=null){book.Bind(note.Id,p,leave.IsChecked==true,leave.IsChecked==true?0:delay);completed=true;Close();}
            else {bool added=creating;Edit(added?null:p,"");message.Text=added?"已添加「"+p.name+"」，可继续新增":"已保存修改";}
        }
        void Remove(){
            if(creating||!SamePoint(book.Place(editing.id),editing)){message.Text="请先选择已保存的地点";return;}
            if(MessageBox.Show("删除此地点及其关联的地点提醒？备忘内容会保留。","地点提醒",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            if(!SamePoint(book.Place(editing.id),editing)){message.Text="地点已变化，请重新选择";return;}
            var r=editing.Copy();r.del=true;book.Put(r);Edit(null,"");
        }
    }
}
