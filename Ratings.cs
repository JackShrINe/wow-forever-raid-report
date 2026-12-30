using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

// Follow the P1 DPS categories. The class field in version 22 is not a Retail spec ID.
internal static class Specs {
    public static readonly Dictionary<int,string> Keys = new Dictionary<int,string>{
        {14821,"Arcane Mage"},{14822,"Fire Mage"},{14823,"Frost Mage"},
        {14841,"Balance Druid"},{14842,"Feral Druid"},
        {14851,"Beast Mastery Hunter"},{14852,"Marksmanship Hunter"},{14853,"Survival Hunter"},
        {14863,"Retribution Paladin"},{14873,"Shadow Priest"},
        {14881,"Assassination Rogue"},{14882,"Combat Rogue"},{14883,"Subtlety Rogue"},
        {14891,"Elemental Shaman"},{14892,"Enhancement Shaman"},
        {14901,"Affliction Warlock"},{14902,"Demonology Warlock"},{14903,"Destruction Warlock"},
        {14911,"Arms Warrior"},{14912,"Fury Warrior"}
    };
    public static readonly Dictionary<int,string> Zh=new Dictionary<int,string>{
        {14821,"奥术法师"},{14822,"火焰法师"},{14823,"冰霜法师"},
        {14841,"平衡德"},{14842,"野性德（猫）"},{14843,"恢复德"},
        {14851,"兽王猎"},{14852,"射击猎"},{14853,"生存猎"},
        {14861,"神圣骑"},{14862,"防护骑"},{14863,"惩戒骑"},
        {14871,"戒律牧"},{14872,"神圣牧"},{14873,"暗影牧"},
        {14881,"刺杀贼"},{14882,"战斗贼"},{14883,"敏锐贼"},
        {14891,"元素萨"},{14892,"增强萨"},{14893,"恢复萨"},
        {14901,"痛苦术"},{14902,"恶魔术"},{14903,"毁灭术"},
        {14911,"武器战"},{14912,"狂暴战"},{14913,"防护战"}
    };
    static readonly Dictionary<int,int> signatures=new Dictionary<int,int>();
    static readonly Dictionary<int,int> nodes=new Dictionary<int,int>();
    static void Mark(int tree,params int[] spells){foreach(var s in spells)signatures[s]=tree;}
    static Specs(){
        foreach(var kv in TreeIndex.ByTree)foreach(int n in kv.Value)nodes.Add(n,kv.Key);
        // Fallback: deep-tree abilities. Common fillers and item procs are deliberately absent.
        Mark(14821,12042);Mark(14822,11129,28682);Mark(14823,11426,13031,13032,13033);
        Mark(14841,24858);Mark(14843,408120);
        Mark(14851,19574);Mark(14852,1310687,1310785,1310786);Mark(14853,1310536);
        Mark(14861,1310911);Mark(14862,1328544);Mark(14863,1311701);
        Mark(14871,10060);Mark(14872,401859);Mark(14873,15473);
        Mark(14881,399956,1241582,1241584,399960,399961,1241585,1241586,1241588,1241590);
        Mark(14882,13750);Mark(14883,1316709,1325756,1325757,1325758);
        Mark(14891,16166);Mark(14892,425336,408505);Mark(14893,408521,1239242,1239243);
        Mark(14901,1316697);Mark(14902,425464);Mark(14903,412758,1293812,1293813);
        Mark(14911,12294,21551,21552,21553);Mark(14912,23881,23892,23893,23894);Mark(14913,23922,23923,23924,23925);
    }
    internal static int BySpell(int id){int k;return signatures.TryGetValue(id,out k)?k:0;}
    internal static string Name(int key){string v;return Zh.TryGetValue(key,out v)?v:"待确认";}
    internal static bool IsOutput(int key){return Keys.ContainsKey(key);}
    internal static bool Excluded(int key){return key!=0 && !IsOutput(key);}
    static readonly Regex Entry=new Regex(@"\((\d+),\d+,(\d+)\)",RegexOptions.Compiled);
    internal static int Talent(string info,out int cls,out string split){
        cls=0;split="";
        int start=info.IndexOf('[');if(start<0)return 0;
        int end=info.IndexOf(']',start);if(end<0)return 0;
        string[] cols=info.Substring(0,start).TrimEnd(',').Split(',');
        int id;
        if(cols.Length==26 && int.TryParse(cols[25],out id)&&Zh.ContainsKey(id*10+1))cls=id;
        var ranks=new int[3];var counted=new HashSet<int>();
        string tuples=info.Substring(start+1,end-start-1);
        var hits=Entry.Matches(tuples);
        if(hits.Count==0 || hits.Count>80 || tuples.Split('(').Length!=hits.Count+1)return 0;
        foreach(Match m in hits) {
            int node,key,val;
            if(!int.TryParse(m.Groups[1].Value,out node)||!int.TryParse(m.Groups[2].Value,out val)||
               val>5||!nodes.TryGetValue(node,out key)||!counted.Add(node))return 0;
            if(cls==0)cls=key/10;
            if(key/10!=cls)return 0;
            ranks[(key%10)-1]+=val;
        }
        if(ranks.Sum()>51)return 0;
        split=String.Join("/",ranks);int best=ranks.Max();
        if(best<=0||ranks.Count(v=>v==best)>1)return 0;
        return cls*10+Array.IndexOf(ranks,best)+1;
    }
}

internal sealed class Band {
    public string Boss,Date; public int Low,High,Players;
    public double Percent(double value) {
        double z=.6744897501960817*(value-Low)/(High-Low);
        double x=Math.Abs(z), t=1/(1+.2316419*x);
        double tail=Math.Exp(-x*x/2)/Math.Sqrt(2*Math.PI)*t*
            (.319381530+t*(-.356563782+t*(1.781477937+t*(-1.821255978+t*1.330274429))));
        return 100*(z>=0?1-tail:tail);
    }
}

internal sealed class ReferenceTable {
    internal static readonly string PathName=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dps.tsv");
    readonly Dictionary<long,Band> data=new Dictionary<long,Band>();
    internal string Date=""; internal bool Embedded;
    internal int Count {get{return data.Count;}}
    internal Band Get(int boss,int spec) {Band band;data.TryGetValue((long)boss*100000+spec,out band);return band;}
    public static ReferenceTable Load() {
        if(File.Exists(PathName)){
            try{using(var r=new StreamReader(PathName,Encoding.UTF8))return Read(r);}
            catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        using(var stream=typeof(ReferenceTable).Assembly.GetManifestResourceStream("baseline")){
            if(stream==null)return new ReferenceTable();
            using(var reader=new StreamReader(stream,Encoding.UTF8)){var x=Read(reader);x.Embedded=true;return x;}
        }
    }
    internal static ReferenceTable Read(TextReader reader) {
        var refs=new ReferenceTable(); var keys=Specs.Keys.ToDictionary(p=>p.Value,p=>p.Key);
        string s=reader.ReadLine();
        if(s!="id\tboss\tspec\tp50\tp75\tcount\tdated\turl")throw new InvalidDataException("表头无效");
        while((s=reader.ReadLine())!=null){
            if(s.Length==0)continue;
            string[] v=s.Split('\t');int k,id,a,b,n;DateTime d;
            if(v.Length!=8||!int.TryParse(v[0],out id)||!(id==1084 || (id>=3337&&id<=3349) || (id>=3483&&id<=3491))||!keys.TryGetValue(v[2],out k)
                ||!int.TryParse(v[3],out a)||!int.TryParse(v[4],out b)||!int.TryParse(v[5],out n)
                ||a<=0||b<=a||n<20||!DateTime.TryParseExact(v[6],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)
                ||refs.Get(id,k)!=null)throw new InvalidDataException("基准表数据无效");
            refs.data.Add((long)id*100000+k,new Band{Boss=v[1],Low=a,High=b,Players=n,Date=v[6]});
            refs.Date=v[6];
        }
        if(refs.Count<455)throw new InvalidDataException("基准表不完整");
        return refs;
    }
}
