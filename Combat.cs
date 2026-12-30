using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal sealed class Pull {
    public int Id, ClassId, AutoSpec, Override, Hits, Rejected;
    public string Name, Player="", Split="", Identity="", Reason="缺少天赋快照";
    public DateTime Start, Last;
    public bool Active=true, Ended, Kill, Ambiguous, ManualName;
    public long Personal, Pets;
    public int Spec {get{return Blocked?AutoSpec:(Override!=0?Override:AutoSpec);}}
    public bool Blocked {get{return Specs.Excluded(AutoSpec);}}
    public bool CanScore {get{return !Ambiguous && !Blocked && Hits>0 && Rejected==0 && Seconds>0 && Player.Length>0;}}
    public long Amount {get{return Personal+Pets;}}
    public double Seconds {get{return Math.Max(0,(Last-Start).TotalSeconds);}}
    public double Dps {get{return Seconds>0?Amount/Seconds:0;}}
    public string Status {get{return Active?"进行中":!Ended?"未完整":Kill?"击杀":"未击杀";}}
    public string SpecText {get{return Specs.Name(Spec)+(Override==0?"":" *");}}
    public double? Score(ReferenceTable refs) {
        Band b=refs.Get(Id,Spec);return b==null||!CanScore||(!Active&&!Ended)?(double?)null:b.Percent(Dps);
    }
    public string Note(ReferenceTable refs) {
        if(Ambiguous)return "角色标记有冲突，请填写完整的角色名和服务器。";
        if(Player=="")return "未识别本人。填写角色名后重新读取日志。";
        if(Blocked)return "已识别为治疗或坦克专精，本场不计分。";
        if(Rejected>0)return "有 "+Rejected+" 条本人伤害记录格式异常，暂停估分。";
        if(!Active&&!Ended)return "没有完整结束事件，本场不计分。";
        if(Spec==0)return Reason+"，请手动选择本场输出专精。";
        if(refs.Get(Id,Spec)==null)return "该首领缺少此专精的样本，不使用其他基准。";
        if(Hits==0)return "暂未读到本人的有效伤害事件。";
        if(Active)return "用当前累计 DPS 对照完整击杀，起手易偏高。";
        if(!Kill)return "尝试结束时的参考值，不计入击杀均分。";
        return Override!=0?"使用本场手选专精。星号代表手动指定。":"对照完整击杀样本，未按战斗时长分组。";
    }
}

internal sealed class Combat {
    static readonly Regex Head=new Regex(@"^\uFEFF?\s*(\d{1,2})/(\d{1,2})/(\d{2,4})\s+(\d{1,2}):(\d\d):(\d\d)(?:\.(\d{1,3})[\d.+-]*)?(?:\s*[+-]\d{1,4}(?::\d\d)?)?\s+([A-Z_0-9]+),",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    public readonly List<Pull> Runs=new List<Pull>();
    readonly string query;
    public Pull Current;
    public DateTime Clock;
    public int Lines;
    public Combat(string name){query=(name??"").Trim().TrimEnd('-');}
    // Temporary lookup state for a single pull. Only the chosen player's totals reach the UI.
    sealed class Talent {public int Class,Tree; public string Split; public DateTime Time;}
    sealed class Summon {public string Parent;public DateTime Since;}
    sealed class Bucket {public int Hits,Bad;public long Damage;}
    sealed class Swing {public DateTime Time;public long Value;public bool Extra;}
    readonly Dictionary<string,Talent> snapshots=new Dictionary<string,Talent>();
    readonly Dictionary<string,Summon> owners=new Dictionary<string,Summon>();
    readonly HashSet<string> ownPets=new HashSet<string>();
    readonly Dictionary<string,Bucket> potentialPets=new Dictionary<string,Bucket>();
    readonly Dictionary<string,List<Swing>> melee=new Dictionary<string,List<Swing>>();
    string self="";int sig;bool conflict,cat,bear,finalSpec;
    public void Boundary(){
        if(Current!=null) {Sync();Current.Active=false;Current=null;}
        snapshots.Clear();owners.Clear();ownPets.Clear();potentialPets.Clear();melee.Clear();self="";
    }
    static uint Flags(string v) {
        uint n;
        if(v.StartsWith("0x",StringComparison.OrdinalIgnoreCase))uint.TryParse(v.Substring(2),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out n);
        else uint.TryParse(v,out n);
        return n;
    }
    internal static string[] Fields(string row) {
        var a=new List<string>(42);
        int n=row.Length,at=0;bool quotes=false;
        for(int i=0;i<=n;i++){
            if(i<n && row[i]=='"')quotes=!quotes;
            if(i<n && (row[i]!=','||quotes))continue;
            if(i-at>=2 && row[at]=='"' && row[i-1]=='"')a.Add(row.Substring(at+1,i-at-2).Replace("\"\"","\""));
            else a.Add(row.Substring(at,i-at));
            at=i+1;
        }
        return a.ToArray();
    }
    static DateTime Stamp(GroupCollection g) {
        int y=int.Parse(g[3].Value);
        return new DateTime(y<100?y+2000:y,int.Parse(g[1].Value),int.Parse(g[2].Value),
            int.Parse(g[4].Value),int.Parse(g[5].Value),int.Parse(g[6].Value),int.Parse(g[7].Value.PadRight(3,'0')));
    }
    void Identify(string id,string name,uint flags) {
        if(!id.StartsWith("Player-",StringComparison.Ordinal) || name.Length==0 || name=="nil")return;
        name=name.TrimEnd('-');
        bool flagged=(flags&7)==1 && (flags&0x40)==0;
        if(query.Length==0) {if(!flagged)return;}
        else if(!name.Equals(query,StringComparison.OrdinalIgnoreCase)&&!name.StartsWith(query+"-",StringComparison.OrdinalIgnoreCase))return;
        if(self.Length>0 && self!=id){Current.Ambiguous=true;return;}
        if(self.Length==0){
            self=id;Current.Player=name;Current.ManualName=query.Length!=0;
            Current.Identity=Current.ManualName?"手动角色":"本人标记";
        }
    }
    void ReadTalent(string data,DateTime t){
        int i=data.IndexOf(','),j=data.IndexOf(',',i+1);
        if(i<0||j<=i)return;
        string id=data.Substring(i+1,j-i-1);if(!id.StartsWith("Player-"))return;
        if(snapshots.Count>100)snapshots.Clear();
        var snap=new Talent{Time=t};snap.Tree=Specs.Talent(data,out snap.Class,out snap.Split);
        snapshots[id]=snap;
    }
    void Infer(){
        Pull f=Current; Talent t;
        f.AutoSpec=0;f.Split="";f.Reason="缺少可判别的天赋或技能";
        if(snapshots.TryGetValue(self,out t) && t.Time>=f.Start.AddSeconds(-6)){
            f.ClassId=t.Class;f.Split=t.Split;
            if(t.Tree==14842 && (!cat || bear)){
                f.Reason="野性天赋需确认是否为猫德";return;
            }
            if(t.Tree!=0) {
                f.AutoSpec=t.Tree;f.Reason="天赋 "+t.Split;return;
            }
            if(t.Split.Length>0){f.Reason="主天赋点数并列";return;}
        }
        if(!conflict && sig!=0 && (f.ClassId==0||f.ClassId==sig/10)){
            f.AutoSpec=sig;f.Reason="专属技能推断";f.ClassId=sig/10;
        }else if(conflict)f.Reason="专属技能信号冲突";
    }
    public void Sync() {
        if(Current==null)return;
        if(!finalSpec){Infer();finalSpec=Current.Ended;}
        if(Current.Blocked || (Current.ClassId!=0 && Current.Override/10!=Current.ClassId))Current.Override=0;
        int hits=0,rejected=0;long pets=0;
        if(self.Length!=0)foreach(var kv in potentialPets) {
            string id=kv.Key;bool mine=false;
            for(int hop=0;hop<6;hop++){
                if(id==self || (Current.ManualName==false && ownPets.Contains(id))) {mine=true;break;}
                Summon link;
                if(!owners.TryGetValue(id,out link))break;
                id=link.Parent;
            }
            if(!mine)continue;
            hits+=kv.Value.Hits;rejected+=kv.Value.Bad;pets+=kv.Value.Damage;
        }
        Current.Pets=pets;Current.Hits=direct.Hits+hits;Current.Rejected=direct.Bad+rejected;
        Current.Personal=direct.Damage;
        if(Current.Ambiguous){Current.Hits=0;Current.Personal=Current.Pets=0;}
    }
    Bucket direct=new Bucket();
    void Link(string id,string parent,DateTime t){
        if(id==parent||!Other(id)||!(Other(parent)||parent.StartsWith("Player-",StringComparison.Ordinal)))return;
        if(owners.Count>8000)owners.Clear();
        owners[id]=new Summon{Parent=parent,Since=t};
    }
    static bool Other(string id){
        return id.StartsWith("Pet-",StringComparison.Ordinal)||id.StartsWith("Creature-",StringComparison.Ordinal)||
            id.StartsWith("Vehicle-",StringComparison.Ordinal)||id.StartsWith("Guardian-",StringComparison.Ordinal);
    }
    void Begin(int id,string name,DateTime now) {
        if(Current!=null){Sync();Current.Active=false;}
        foreach(string k in snapshots.Where(v=>v.Value.Time<now.AddSeconds(-6) || v.Value.Time>now).Select(v=>v.Key).ToList())snapshots.Remove(k);
        foreach(string k in owners.Where(v=>v.Value.Since<now.AddHours(-2)).Select(v=>v.Key).ToList())owners.Remove(k);
        Current=new Pull{Id=id,Start=now,Last=now,Name=name};Runs.Add(Current);
        self="";sig=0;conflict=cat=bear=finalSpec=false;melee.Clear();potentialPets.Clear();ownPets.Clear();direct=new Bucket();
    }
    // Pair only opposite event types, so two ordinary melee swings at the same time both count.
    bool Duplicate(string key,DateTime t,long n,bool extra) {
        List<Swing> a;
        if(!melee.TryGetValue(key,out a)){a=new List<Swing>();melee.Add(key,a);}
        for(int i=a.Count-1;i>=0;i--) {
            var p=a[i]; if(Math.Abs((t-p.Time).TotalMilliseconds)>150){a.RemoveAt(i);continue;}
            if(p.Extra!=extra && p.Value==n) {a.RemoveAt(i);return true;}
        }
        a.Add(new Swing{Time=t,Value=n,Extra=extra});return false;
    }
    public void Read(string line){
        if(line.Length<18)return;
        Lines++;
        if(Current==null && !line.Contains("ENCOUNTER_START,") && !line.Contains("COMBATANT_INFO,") &&
           !line.Contains("SPELL_SUMMON,") && !line.Contains("COMBAT_LOG_VERSION,"))return;
        Match h=Head.Match(line);if(!h.Success)return;
        DateTime now;try{now=Stamp(h.Groups);}catch(ArgumentException){return;}
        string ev=h.Groups[8].Value;
        Clock=now;
        if(ev=="COMBAT_LOG_VERSION"){Boundary();return;}
        if(ev=="COMBATANT_INFO"){ReadTalent(line.Substring(h.Length-ev.Length-1),now);return;}
        if(ev=="ENCOUNTER_START" || ev=="ENCOUNTER_END"){
            var c=Fields(line.Substring(h.Length));int id;
            if(c.Length<2 || !int.TryParse(c[0],out id))return;
            if(ev=="ENCOUNTER_START") {Begin(id,c[1],now);return;}
            if(Current==null || Current.Id!=id || c.Length<5 || (c[4]!="0" && c[4]!="1"))return;
            Current.Last=now;double ms;
            if(c.Length>=6 && double.TryParse(c[5],NumberStyles.Float,CultureInfo.InvariantCulture,out ms)
               && ms>0 && Math.Abs(ms/1000-Current.Seconds)<3)Current.Last=Current.Start.AddMilliseconds(ms);
            Current.Ended=true;Current.Active=false;Current.Kill=c[4]=="1";Sync();return;
        }
        if(Current!=null && Current.Ended && (now-Current.Last).TotalMilliseconds>100) {
            Sync();Current=null;self="";potentialPets.Clear();melee.Clear();
        }
        if(Current==null && ev!="SPELL_SUMMON")return;
        if(Current!=null && (now<Current.Start || (now-Current.Start).TotalHours>3))return;
        if(Current!=null && Current.Active && now>Current.Last)Current.Last=now;
        bool swing=ev=="SWING_DAMAGE"||ev=="SWING_DAMAGE_LANDED";
        bool damage=swing||ev=="SPELL_DAMAGE"||ev=="SPELL_PERIODIC_DAMAGE"||ev=="RANGE_DAMAGE"||
                    ev=="DAMAGE_SHIELD"||ev=="DAMAGE_SPLIT";
        if(!damage && ev!="SPELL_SUMMON" && ev!="SPELL_CAST_SUCCESS" && ev!="SPELL_AURA_APPLIED"
           && ev!="SPELL_HEAL" && ev!="SPELL_PERIODIC_HEAL" && ev!="SPELL_MISSED" && ev!="SWING_MISSED" && ev!="SPELL_CAST_START")return;
        var a=Fields(line.Substring(h.Length));if(a.Length<8)return;
        if(ev=="SPELL_SUMMON")Link(a[4],a[0],now);
        if(Current==null)return;
        if(Current.Ended && !damage)return;
        uint src=Flags(a[2]),dst=Flags(a[6]);
        Identify(a[0],a[1],src);Identify(a[4],a[5],dst);
        bool directHit=a[0]==self && self.Length>0;
        int baseIndex=swing?8:11;
        int first=baseIndex;
        if(a.Length>=baseIndex+19 && (a[baseIndex]==a[0]||a[baseIndex]==a[4])){
            Link(a[baseIndex],a[baseIndex+1],now);first+=19;
        }
        if(Other(a[0]) && (src&7)==1 && (src&0x40)==0&&(src&0x3000)!=0)ownPets.Add(a[0]);
        if(Other(a[4]) && (dst&7)==1 && (dst&0x40)==0&&(dst&0x3000)!=0)ownPets.Add(a[4]);
        if(directHit&&!swing&&a.Length>=11&&(damage||ev=="SPELL_CAST_SUCCESS"||ev=="SPELL_AURA_APPLIED")) {
            int id;
            if(int.TryParse(a[8],out id)){
                int n=Specs.BySpell(id);
                if(n!=0) {if(sig!=0&&sig!=n)conflict=true;sig=n;}
                if(id==768 || id==407995 || id==1238069 || id==1238070 || id==5221 || id==6800 ||
                    id==8992||id==9829||id==9830 || id==9896 || id==31018)cat=true;
                if(id==5487||id==9634||id==6807||id==9881)bear=true;
            }
        }
        if(!damage || !(a[4].StartsWith("Creature-")||a[4].StartsWith("Vehicle-")) || (dst&0x10)!=0)return;
        if(!directHit && (!Other(a[0]) || (src&0x40)!=0 || ((src&7)!=0&&(src&7)!=1 && !Current.ManualName)))return;
        if(Current.Ended && (!Current.Kill || (now-Current.Last).TotalMilliseconds>100))return;
        Bucket bucket=direct;
        if(!directHit) {
            if((src&7)==0 && (src&0x3000)==0 && !owners.ContainsKey(a[0])&&!a[0].StartsWith("Pet-"))return;
            if(!potentialPets.TryGetValue(a[0],out bucket))potentialPets.Add(a[0],bucket=new Bucket());
        }
        int count=a.Length-first;
        long amount,over=0;
        if((count!=10 && count!=11)||!long.TryParse(a[first],out amount)||amount<0||amount>1000000000L
            ||(a[first+2]!="nil" && !long.TryParse(a[first+2],out over))){bucket.Bad++;return;}
        amount=Math.Max(0,amount-Math.Max(0,over));
        if(swing&&Duplicate(a[0]+" "+a[4],now,amount,ev=="SWING_DAMAGE_LANDED"))return;
        bucket.Damage+=amount;bucket.Hits++;
    }
}
