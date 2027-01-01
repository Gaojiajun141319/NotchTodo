using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Globalization;

namespace NotchTodo.Core
{
    internal sealed class PlaceHit {
        internal string hint;
        internal PlaceRecord found;
        internal bool leave,exact,remote;
        internal MapMatch mapped;
    }
#pragma warning disable CS0649
    internal sealed class MapMatch {
        public string name,address;
        public double lon,lat;
        public bool exact;
        internal PlaceRecord Create(bool once=true){
            var xy=PlaceRecord.FromMap(lon,lat);
            return new PlaceRecord{id=PlaceRecord.NewId(),name=name,lat=xy[1],lon=xy[0],once=once};
        }
    }
#pragma warning restore CS0649
    internal static class PlaceScan
    {
        internal const string split=@"[，,；;。\n\r！!、]|(?:或者(?=去|到|回|离开)|然后|顺便|接着|再(?=去|到|回))(?=.{2})";
        internal const string field=@"^(?:[\s•\-*]*(?:项目|施工|客户|安装|测量|收货|送货|详细|工地|联系|服务|上门|目的)?(?:地址|地点|位置|小区名称|小区|目的地|定位))\s*(?:[:：=]|\s+)\s*";
        internal const string lead=@"(?:到达了|一到(?!周|星期)|(?<![想收看做听找买拿领])到了(?!没|吗|时候)|到达|抵达|回到|路过了|路过|途经|经过|途径|前往|出发去|送到|送往|带到|离开了|离开|走出|进入|来到|(?<![收想得看做迟提遇听找等赶买寄交签领接快拿转办达知学碰接])到(?!期|时候|账)|(?<![过失离除])去(?!掉|年|除|重)|回(?!复|答|顾|收|访|头|扣|调)|(?<![现正存实])在(?!(?:线|意|场|家办公)))(?:一趟|一下|一回)?\s*";
        internal const string tail=@"(?:附近|门口|那里|的时候|后帮|时帮|时提醒|之前|以后|之后|到了|时就|[时后](?=关|请|锁|别|去|记|检查|带|拿|提|买|还|开|发|打|签|把|顺)|时再|后再|路过|记得|别忘|提醒|拿|取|买|找|送|领|打印|检查|还给|签收|签字|交付|开会|办事|接人|收货|装货|卸货|提货|上门|测量|量尺|安装|核对|付款|打电话|喝咖啡|吃饭|办卡|顺路|联系|带(?=货|东西|材料)|带上|停留|绕一圈|出发|回来|带回|带走|就去|就拿|把|看一下|帮我|帮忙|顺手|记一下|看下|采购|谈事|办手续|办业务|加油$|带点|带一|拿走|送货|取货|开门|关门|下车|停车|再去|再到|前提醒|就提醒|时$|后$|\s+|[：:])";
        internal const string suffix=@"(?:小区|花园|家园|广场|大厦|公寓|学校|大学|车站|机场|大院|公园|大楼|医院|商场|市场|酒店|宾馆|地铁站|火车站|银行|超市|商店|门店|分店|仓库|中心|商城|公馆|工作室|公司|大桥|大道|美术馆|博物馆|体育馆|社区|胡同|路口|里坊|小镇|售楼部|一期|二期|三期|四期|大街|村|镇|苑|园|庭|城|湾|里|府|馆|院|站|场|店|路|段|街|巷|弄|区|号)";
        internal const string negative=@"^(?:时候|时|期|了|年|月|看|掉|除|重|时候再说|哪里|哪儿|什么|时候.*|哪个.*|哪家.*|底.*|最后|月底|年底|时再说|现在|目前|明天|今天|后天|昨天|早上|上午|下午|晚上|点|电|复|答|顾|收|事|地方|电话|下班|上班|时候再|工作|过去|开始|会议|办公室里人|哪里了|一下|没了|上次|下次|家办公|手|家里人|家人|家属|收到|几点.*|[零〇一二两三四五六七八九十0-9]+|[零〇一二两三四五六七八九十0-9]+(?:[点时分秒年月日天周]|[:：]).*)$";
        internal const string sensitive=@"(?:[0-9]{7}|[0-9][- ]?[0-9]{3}[- ]?[0-9]{3}|姓名|联系人|电话|手机|业主|客户|先生|女士|师傅|微信|经理|老板|老师|总家|同事|朋友|同学|老家|媳妇|老婆|老公|家里|他家|她家|我家|联系|房间|小姐|单元|房号|卧室|身份证|密码|房间|幢|[0-9]室|提醒|上门|安装|测量|联系|安排|取件|快递|拿东西)";
        internal const string unit=@"(?:第?[A-Za-z0-9一二三四五六七八九十]+(?:号楼|号院内|栋|幢|单元|座|室|层|楼)|[0-9]+[-－][0-9]+[-－][0-9]+|(?:联系人|客户姓名|姓名|业主|电话|手机|面积|备注|施工内容)\s*[:：]).*$";
        internal const string addr=@"(?:路|街|巷|大道|弄|胡同)[0-9]{1,5}号";
        internal const string city=@"^(?:[\u3400-\u9fff]{2,8}省)?([\u3400-\u9fff]{2,8}?市)(?!场)(?<!超市)";
        internal const string meta=@"^(?:姓名|电话|手机|联系人|房产面积|客户姓名|联系人电话|备注|面积|客户电话|业主|微信)\s*[:：]";
        internal const string prefix=@"^(?:(?:今天|明天|后天|早上|上午|下午|晚上|一会儿|待会儿|待会|星期[一二三四五六日天]|周[一二三四五六日天]|[零〇一二两三四五六七八九十0-9]+(?:点半|点|时|分)|\d{1,2}[:：]\d{2}|提醒我|记得|请|下班后|先|再|顺路|如果|我|等我|下次|需要|准备)\s*)+";
        internal const string join=@"(?<=[店站场区园库院馆厦城校街路])(?:或者|和|跟|或)(?=(?:去|到|离开|回)|[^，,；;。\n\r、]{0,16}(?:公园|广场|商场|医院|车站|仓库|商店|小区|中心|店))";
        static MapMatch MapLink(string raw){
            Uri url;
            if(!Uri.TryCreate(Regex.Match(raw,@"https?://\S+").Value,UriKind.Absolute,out url)||
               !Regex.IsMatch(url.Host,@"(^|\.)(amap\.com|map\.qq\.com)$"))return null;
            var args=HttpUtility.ParseQueryString(url.Query);
            var a=(args["coord"]??args["location"]??args["position"]??"").Split(',');
            if(url.Host.EndsWith("qq.com"))Array.Reverse(a);
            if(a.Length!=2||!double.TryParse(a[0],NumberStyles.Float,CultureInfo.InvariantCulture,out double x)
               ||!double.TryParse(a[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double y)
               ||!(x>73&&x<136&&y>3&&y<54))return null;
            var name=args["name"]??args["title"]??"地图选点";
            return new MapMatch{name=name.Substring(0,Math.Min(40,name.Length)),lon=x,lat=y,address="地图链接 · 请核对"};
        }
        internal static List<PlaceHit> Find(string text,IEnumerable<PlaceRecord> places){
            var hits=new List<PlaceHit>();
            void Add(string name,PlaceRecord p,bool leave,bool exact,bool remote,MapMatch m=null){
                if(!string.IsNullOrWhiteSpace(name)&&!hits.Any(h=>h.hint==name&&h.found?.id==p?.id&&h.leave==leave))
                    hits.Add(new PlaceHit{hint=name,found=p,leave=leave,exact=exact,remote=remote,mapped=m});
            }
            var dict=places.Where(p=>!p.del&&p.k==0&&!p.once).SelectMany(p=>(p.name+","+p.aliases).Split(',', '，','、',';','；','\n').Select(a=>new {p,s=a.Trim()}))
                .Where(x=>x.s.Length>0).OrderByDescending(x=>x.s.Length).ToList();
            var normalized=text.Substring(0,Math.Min(12000,text.Length));
            try{normalized=normalized.Normalize(NormalizationForm.FormKC);}catch(ArgumentException){}
            normalized=Regex.Replace(normalized,@"https?://[^\s，]+",m=>m.Value.Replace(",","%2C"));
            normalized=Regex.Replace(normalized,join,m=>Regex.IsMatch(normalized.Substring(m.Index+m.Length),"^(去|到|离开|回)")?",":",去");
            foreach(var part in Regex.Split(normalized,split).Take(80)){
                string raw=part.Trim().TrimEnd('?','？');
                if(raw==""||Regex.IsMatch(raw,meta))continue;
                if(Regex.IsMatch(raw,@"https?://")){
                    var m=MapLink(raw);if(m!=null)Add(m.name,null,false,false,false,m);
                    continue;
                }
                bool tagged=Regex.IsMatch(raw,field);
                var body=Regex.Replace(Regex.Replace(raw,field,""),prefix,"").Trim();
                if(body==""||Regex.IsMatch(body,@"^(?:不用|不要|不再|不需要|暂不|别到|还没到|取消|无需|别去|不去|不到|不想|没有|未到|如果不)"))continue;
                var match=tagged?Match.Empty:Regex.Match(body,lead);
                if(match.Success&&match.Index>0&&Regex.IsMatch(body.Substring(0,match.Index),addr))continue;
                if(match.Success)body=body.Substring(match.Index+match.Length).Trim();
                bool leave=Regex.IsMatch(match.Value,"离开|走出");
                var local=dict.Where(x=>body.StartsWith(x.s,StringComparison.OrdinalIgnoreCase)&&
                    (x.s.Length==body.Length||Regex.IsMatch(body.Substring(x.s.Length),"^"+tail))).ToList();
                if(local.Count>0){
                    foreach(var x in local.Where(x=>x.s.Length==local[0].s.Length))Add(x.p.name,x.p,leave,true,false);
                    continue;
                }
                var hint=Regex.Split(Regex.Replace(body,unit,""),tail)[0].TrimEnd('-','·');
                var number=Regex.Match(hint,addr);
                if(number.Success)hint=hint.Substring(0,number.Index+number.Length);
                if(hint.Length<2||hint.Length>40||Regex.IsMatch(hint,negative+@"|^\d+$"))continue;
                bool structured=number.Success||Regex.IsMatch(hint,".+"+suffix+"$");
                var near=dict.Where(x=>x.s.Length==hint.Length&&hint.Length>=3&&x.s.Where((ch,i)=>hint[i]!=ch).Count()==1).ToList();
                if(near.Count!=0&&(match.Success||tagged||structured)){
                    foreach(var x in near)Add(x.p.name,x.p,leave,false,false);
                    continue;
                }
                if(!tagged&&!match.Success&&!structured)continue;
                if(Regex.IsMatch(hint,@"^(?:收到|想到|做到|联系|通知|打电话|发给|告诉|已到|今天|明天|下午|上午|晚上|送到|不要|不到|不去)|[0-9]{7}"))continue;
                Add(hint,null,leave,false,structured&&(tagged||match.Success||number.Success)&&!Regex.IsMatch(hint,sensitive)&&Regex.IsMatch(hint,@"^[\u3400-\u9fffA-Za-z0-9·（）()\- ]+$"));
            }
            return hits.Take(6).ToList();
        }
    }
}