using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using static NotchTodo.Core.MiniJson;

namespace NotchTodo.Ai
{
    // Codex owns its pending request. Never write answers into hook arguments or
    // type into a chat. Only operate a unique, visible question with a submit action.
    static class CodexChoices
    {
        static readonly object Gate = new object();
        internal const string Unmatched = "没有找到唯一匹配的选择题，未提交。请在 Codex 当前对话中查看原题。";
        internal const string Unverified = "未能核实选中状态，没有点提交。请在 Codex 中检查选项。";
        internal const string Unconfirmed = "已请求提交，但原卡片仍在或无法确认。请查看 Codex，不要重复提交。";

        internal static string Norm(string s) => Regex.Replace((s ?? "").Trim(), @"\s+", " ");
        internal static bool Supported(List<AiQuestion> questions)
        {
            if (questions == null || questions.Count != 1) return false;
            var q=questions[0];
            var names=q.Options.Select(o=>Norm(o.Label)).ToArray();
            return !q.Multi && Norm(q.Text).Length>0 && names.Length>=2 && names.Length<=10 &&
                names.All(n=>n.Length>0 && !IsSubmit(n) && !IsGrant(n)) &&
                names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==names.Length;
        }
        static bool IsGrant(string s) => UiWords.IsGrant(s) || Regex.IsMatch(s,
            @"^(允许一次|本次对话允许|始终允许|批准|同意授权|allow once|allow always|approve|grant access|always allow)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static bool IsSubmit(string s) => Regex.IsMatch(Norm(s),
            @"^(提交|提交答案|提交回答|提交选择|确认提交|送出|提交回覆|submit|submit answers?|submit response)(\s*(↵|⏎|enter|return))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool Matches(string name,AiOption op,int index)
        {
            var n=Norm(name);
            var label=Norm(op.Label);
            string num=(index+1).ToString();
            var withDescription=Norm(label+" "+op.Description);
            foreach (var prefix in new[]{"",num+". ",num+" ",num+"、",num+") "})
            {
                if(!n.StartsWith(prefix,StringComparison.Ordinal)) continue;
                var part=n.Substring(prefix.Length);
                if(part==label || part==withDescription) return true;
            }
            return false;
        }

        // Keep the decision logic testable without an account or a desktop session.
        internal sealed class Card
        {
            internal string Key;
            internal bool Enabled;
            internal Func<int,bool> Selected;
            internal Func<int,bool> Choose;
            internal Action Send;
        }

        internal static string Deliver(int choice, Func<Card> find, Func<bool> valid, Action pause)
        {
            if(!valid())return Unmatched;
            var card=find();
            if(card==null || !valid())return Unmatched;
            if(!card.Selected(choice) && !card.Choose(choice))return Unverified;
            for(int i=0;i<6;i++)
            {
                pause();
                var current=find();
                if(current==null || current.Key!=card.Key || !valid())return Unverified;
                if(!current.Enabled || !current.Selected(choice)) continue;
                if(!valid()) return Unverified;
                try { current.Send(); } catch { return Unconfirmed; } // never retry a click
                for(int j=0;j<5;j++)
                {
                    pause();
                    Card remaining;
                    try { remaining=find(); } catch { return Unconfirmed; }
                    if(remaining==null)return null;
                    if(remaining.Key!=card.Key)return Unconfirmed;
                }
                return Unconfirmed;
            }
            return Unverified;
        }

        internal static string Submit(AiEvent ev,string reply)
        {
            if(!ev.CodexChoice || ev.PreviewOnly || !Supported(ev.Questions) ||
               reply==null || !reply.StartsWith("answers\n",StringComparison.Ordinal))return Unmatched;
            try
            {
                var q=ev.Questions[0];
                var map=Obj(Parse(reply.Substring(8)));
                var label=Str(Get(map,q.Text));
                int idx=q.Options.FindIndex(o=>o.Label==label);
                if(idx<0 || !Monitor.TryEnter(Gate))return Unmatched;
                try { return Deliver(idx,()=>Find(q),()=>DateTime.Now<ev.Deadline,()=>Thread.Sleep(140)); }
                finally { Monitor.Exit(Gate); }
            }
            catch { return Unverified; }
        }

        static readonly TreeWalker Walk=TreeWalker.ControlViewWalker;
        static readonly Condition Controls=new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.RadioButton),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.CheckBox),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
        static bool Visible(AutomationElement el) => !el.Current.IsOffscreen && !el.Current.BoundingRectangle.IsEmpty;
        static bool IsSelected(AutomationElement e)
        {
            if(e.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var item))
                return ((SelectionItemPattern)item).Current.IsSelected;
            if(e.TryGetCurrentPattern(TogglePattern.Pattern,out var toggle))
                return ((TogglePattern)toggle).Current.ToggleState==ToggleState.On;
            var property=AutomationProperty.LookupById(30102); // UIA_AriaPropertiesPropertyId, when exposed by the provider
            if(property==null)return false;
            var aria=e.GetCurrentPropertyValue(property,true) as string;
            return Regex.IsMatch(aria??"", @"(?:^|;)\s*(?:checked|selected|pressed)=true(?:;|$)", RegexOptions.IgnoreCase);
        }
        static bool Choose(AutomationElement e)
        {
            if(!e.Current.IsEnabled || !Visible(e))return false;
            if(e.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var item))
                ((SelectionItemPattern)item).Select();
            else if(e.TryGetCurrentPattern(TogglePattern.Pattern,out var toggle))
                ((TogglePattern)toggle).Toggle();
            else if(e.TryGetCurrentPattern(InvokePattern.Pattern,out var press))
                ((InvokePattern)press).Invoke();
            else return false;
            return true;
        }
        static Card Find(AiQuestion q) => FindCard(q, CodexUi.Windows().Where(window =>
        {
            using (var process = System.Diagnostics.Process.GetProcessById(window.Current.ProcessId))
                return string.Equals(process.ProcessName, "Codex", StringComparison.OrdinalIgnoreCase);
        }));

        static Card FindCard(AiQuestion q, IEnumerable<AutomationElement> windows)
        {
            Card result=null;
            foreach(var window in windows)
            {
                var buttons=window.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
                foreach(AutomationElement send in buttons)
                {
                    if(!IsSubmit(send.Current.Name) || !Visible(send))continue;
                    var area=send;
                    for(int i=0;i<7;i++)
                    {
                        area=Walk.GetParent(area);
                        if(area==null || area.Current.ControlType==ControlType.Document ||
                           area.Current.ControlType==ControlType.Window || Automation.Compare(area,window))break;
                        if(!area.Current.BoundingRectangle.Contains(send.Current.BoundingRectangle))continue;
                        var nodes=area.FindAll(TreeScope.Descendants,Controls).Cast<AutomationElement>()
                            .Where(Visible).ToArray();
                        if(nodes.Length>q.Options.Count+10 || nodes.Any(e=>IsGrant(Norm(e.Current.Name))))break;
                        if(nodes.Count(e=>IsSubmit(e.Current.Name))!=1)break;
                        var options=new List<AutomationElement>();
                        for(int k=0;k<q.Options.Count;k++)
                        {
                            var hits=nodes.Where(e=>e.Current.IsEnabled && Matches(e.Current.Name,q.Options[k],k)).ToArray();
                            if(hits.Length!=1 || options.Any(o=>Automation.Compare(o,hits[0])))break;
                            options.Add(hits[0]);
                        }
                        if(options.Count!=q.Options.Count)continue;
                        var labels=area.FindAll(TreeScope.Descendants,new PropertyCondition(
                            AutomationElement.ControlTypeProperty,ControlType.Text)).Cast<AutomationElement>();
                        if(!labels.Any(x=>Visible(x)&&Norm(x.Current.Name)==Norm(q.Text)) &&
                             Norm(area.Current.Name)!=Norm(q.Text))continue;
                        if(result!=null)return null;
                        result=new Card {
                            Key=window.Current.ProcessId+":"+string.Join(".",area.GetRuntimeId())+":"+string.Join(".",send.GetRuntimeId()),
                            Enabled=send.Current.IsEnabled,
                            Selected=k=>IsSelected(options[k]) && !options.Where((o,j)=>j!=k).Any(IsSelected),
                            Choose=k=>Choose(options[k]),
                            Send=()=>{
                                if(!send.Current.IsEnabled||!Visible(send)||!IsSubmit(send.Current.Name))throw new InvalidOperationException();
                                ((InvokePattern)send.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            }
                        };
                        break;
                    }
                }
            }
            return result;
        }
    }
}