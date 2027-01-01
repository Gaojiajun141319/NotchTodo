using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Device.Location;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace NotchTodo.Core
{
    internal sealed class PlaceRecord
    {
        public string id, name="", aliases="", pid, ticket, dirty;
        public string[] order;
        public int k,rev,ar=200,wr=500,dwell;
        public double lat,lon;
        public bool del,once,leave,fired;
        internal PlaceRecord Copy() => (PlaceRecord)MemberwiseClone();
        internal static string NewId()=>Guid.NewGuid().ToString("N");
        internal static string Hint(string text)=>PlaceScan.Find(text??"",Array.Empty<PlaceRecord>()).FirstOrDefault()?.hint;
        internal static PlaceRecord Match(IEnumerable<PlaceRecord> places,string text)=>PlaceScan.Find(text??"",places).FirstOrDefault(x=>x.exact)?.found;
        // The picker returns GCJ-02. System location fixes and stored points use WGS84.
        internal static double[] FromMap(double x,double y)
        {
            if(x<72.004||x>137.8347||y<0.8293||y>55.8271)return new[]{x,y};
            double a=x-105,b=y-35,pi=Math.PI;
            double Wave(double t)=>Math.Sin(t*pi);
            double common=(20*Wave(6*a)+20*Wave(2*a))*2/3;
            double dx=300+a+2*b+.1*a*a+.1*a*b+.1*Math.Sqrt(Math.Abs(a))+common+
                (20*Wave(a)+40*Wave(a/3)+150*Wave(a/12)+300*Wave(a/30))*2/3;
            double dy=-100+2*a+3*b+.2*b*b+.1*a*b+.2*Math.Sqrt(Math.Abs(a))+common+
                (20*Wave(b)+40*Wave(b/3)+160*Wave(b/12)+320*Wave(b/30))*2/3;
            double r=y*pi/180,q=1-.006693421622965943*Math.Sin(r)*Math.Sin(r);
            return new[]{x-dx*180*Math.Sqrt(q)/(6378245*Math.Cos(r)*pi),y-dy*180*q*Math.Sqrt(q)/(6335546.44*pi)};
        }
    }

    internal sealed class PlaceData
    {
        public bool enabled, prompt=true, dedup=true, askAlways;
        public List<PlaceRecord> items=new List<PlaceRecord>();
        public Dictionary<string,long> snoozes=new Dictionary<string,long>();
    }

    internal sealed class PlaceBook : IDisposable
    {
        internal static PlaceBook Current;
        internal PlaceData data=new PlaceData();
        internal string Status="尚未启用电脑定位";
        internal Action<TodoItem,string> Notify;
        internal Action Changed;
        internal readonly TodoStore store;
        readonly string file=Path.Combine(Paths.DataDir,"places.local");
        static readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly DispatcherTimer timer=new DispatcherTimer();
        GeoCoordinateWatcher watcher;
        readonly Dictionary<string,DateTime> arrived=new Dictionary<string,DateTime>();
        readonly HashSet<string> claiming=new HashSet<string>();
        public PlaceBook(TodoStore s){
            Current=this;store=s;
            try{
                if(File.Exists(file))data=json.Deserialize<PlaceData>(Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser)));
            }catch{locked=true;Status="地点库无法解锁，已保留原文件";}
            timer.Interval=TimeSpan.FromSeconds(5);
            timer.Tick+=(_,__)=>Tick();timer.Start();
        }
        internal IEnumerable<PlaceRecord> List=>data.items.Where(x=>!x.del&&x.k==0&&!x.once);
        const string OrderId="00000000000000000000000000000000";
        internal IEnumerable<PlaceRecord> Ordered(){
            var ids=data.items.Find(x=>x.k==2)?.order??Array.Empty<string>();
            var ranks=new Dictionary<string,int>();
            foreach(var id in ids)if(id!=null)ranks[id]=ranks.Count;
            return List.OrderBy(x=>ranks.TryGetValue(x.id,out var i)?i:int.MaxValue)
                       .ThenBy(x=>x.name,StringComparer.Ordinal).ThenBy(x=>x.id,StringComparer.Ordinal);
        }
        internal void Reorder(string[] ids){
            if(ids.Distinct().Count()!=ids.Length||!new HashSet<string>(List.Select(x=>x.id)).SetEquals(ids))
                throw new InvalidOperationException();
            var old=data.items.Find(x=>x.k==2);
            try{Put(new PlaceRecord{k=2,id=OrderId,order=ids});}
            catch{data.items.RemoveAll(x=>x.k==2);if(old!=null)data.items.Add(old);throw;}
        }
        internal PlaceRecord Link(string id)=>data.items.Find(x=>x.k==1&&!x.del&&x.id==id);
        internal PlaceRecord Place(string id)=>data.items.Find(x=>x.k==0&&!x.del&&x.id==id);
        internal PlaceRecord Match(string text)=>PlaceRecord.Match(List,text);
        internal void Save(){
            if(locked)throw new IOException("地点文件不可用");
            var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(data)),null,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(file+".tmp",bytes);
            if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);
        }
        void Upsert(PlaceRecord r){
            var old=data.items.Find(x=>x.id==r.id);
            r.rev=old?.rev??0;r.dirty=PlaceRecord.NewId();
            if(old!=null)data.items.Remove(old);
            data.items.Add(r);
        }
        internal void Insert(PlaceRecord r){
            if(r.k!=0||r.rev!=0||string.IsNullOrEmpty(r.id)||data.items.Any(x=>x.id==r.id))throw new InvalidOperationException();
            Put(r);
        }
        internal void Put(PlaceRecord r){
            Upsert(r);
            if(r.k==0&&r.del)
                foreach(var l in data.items.Where(x=>x.pid==r.id&&!x.del).ToList()){l.del=true;Upsert(l);}
            Save();Changed?.Invoke();Tick();
        }
        internal void Bind(string id,PlaceRecord p,bool leave,int dwell){
            if(store.Find(id)==null)return;
            var old=Link(id);
            if(old!=null){arrived.Remove(old.ticket);data.snoozes.Remove(id);}
            Put(new PlaceRecord{id=id,k=1,pid=p?.id,ticket=PlaceRecord.NewId(),leave=leave,dwell=dwell,del=p==null});
        }
        internal void UndoLink(string id,string ticket){
            var link=Link(id);
            if(link==null||link.ticket!=ticket)return;
            var p=Place(link.pid);
            Bind(id,null,false,0);
            if(p!=null&&p.once&&!data.items.Any(x=>!x.del&&x.pid==p.id)){
                var copy=p.Copy();copy.del=true;Put(copy);
            }
        }
        internal void Snooze(string id,int min){
            data.snoozes[id]=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+min*60;Save();
        }
        bool disposed,locked; DateTime watchStart; void Fire(PlaceRecord l,PlaceRecord p){
            if(l.fired||!claiming.Add(l.ticket))return;
            try{

                var item=store.Find(l.id);
                if(disposed||!data.enabled||item==null||item.Done!=null||Link(l.id)?.ticket!=l.ticket||Place(l.pid)==null)return;
                Link(l.id).fired=true;Save();arrived.Remove(l.ticket);
                Notify?.Invoke(item,(l.leave?"已离开":"已到达")+p.name);
                Changed?.Invoke();
            }catch{Status="地点提醒暂不可用";}
            finally{claiming.Remove(l.ticket);}
        }
        internal void Tick(){
            if(disposed||locked)return;
            try{
                foreach(var pair in data.snoozes.ToArray()){
                    var t=store.Find(pair.Key);
                    if(t!=null&&t.Done==null&&pair.Value>DateTimeOffset.UtcNow.ToUnixTimeSeconds())continue;
                    data.snoozes.Remove(pair.Key);Save();
                    if(t!=null&&t.Done==null)Notify?.Invoke(t,"地点提醒");
                }
                var links=data.items.Where(x=>x.k==1&&!x.del&&!x.fired&&Place(x.pid)!=null&&store.Find(x.id) is TodoItem t&&t.Done==null).ToArray();
                if(!data.enabled||links.Length==0){
                    StopWatch();arrived.Clear();Status=data.enabled?"没有待触发的地点提醒":"电脑定位已关闭";return;
                }
                if(watcher==null||DateTime.UtcNow-watchStart>TimeSpan.FromMinutes(10)){
                    StopWatch();watcher=new GeoCoordinateWatcher(GeoPositionAccuracy.Default){MovementThreshold=30};
                    watcher.Start(true);watchStart=DateTime.UtcNow;
                }
                var pos=watcher.Position;
                if(watcher.Permission==GeoPositionPermission.Denied){Status="请在系统设置中允许定位";return;}
                if(pos.Location.IsUnknown||DateTimeOffset.UtcNow-pos.Timestamp>TimeSpan.FromMinutes(4)){
                    Status="等待新的定位信号";return;
                }
                var fix=pos.Location;
                Status="正在监听 "+links.Length+" 条 · 精度约 "+Math.Ceiling(fix.HorizontalAccuracy)+" 米";
                Evaluate(links,fix,DateTime.UtcNow);
            }catch{Status="无法获取位置，请检查系统权限";}
        }
        internal void Evaluate(PlaceRecord[] links,GeoCoordinate fix,DateTime now){
                foreach(var l in links){
                    var p=Place(l.pid);
                    if(double.IsNaN(fix.HorizontalAccuracy)||fix.HorizontalAccuracy>p.wr){Status="当前定位误差较大，等待更准的位置";continue;}
                    var d=fix.GetDistanceTo(new GeoCoordinate(p.lat,p.lon));
                    bool inside=d<=p.wr;
                    if(inside&&!arrived.ContainsKey(l.ticket))arrived[l.ticket]=now;
                    if(!arrived.TryGetValue(l.ticket,out var since))continue;
                    if(!inside&&d>p.wr+Math.Max(30,p.wr*.1)){
                        arrived.Remove(l.ticket);if(l.leave)Fire(l,p);
                    }else if(inside&&!l.leave&&(now-since).TotalSeconds>=l.dwell)Fire(l,p);
                }
        }
        void StopWatch(){watcher?.Dispose();watcher=null;}
        public void Dispose(){disposed=true;timer.Stop();StopWatch();Current=null;}
    }
}
