// Run from v2 after compiling with Combat.cs, Ratings.cs and TreeIndex.cs.
// No network or logs are needed. To verify the optional public fixture, pipe the
// v22 Shadowfang Keep sample to CombatChecks.exe --shadowfang (UTF-8 stdin).
// https://github.com/uncle-bone/uncle-bone-logs/blob/249d1f5eb934e8ce0650b52f9f7b10f2169cdbdf/server/sample/shadowfang-keep.txt
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

internal static class CombatChecks {
    static int count, failures;
    static ReferenceTable refs;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    const string banner="COMBAT_LOG_VERSION,22,ADVANCED_LOG_ENABLED,0,BUILD_VERSION,1.60.1,PROJECT_ID,18";
    const string guid="Player-10-A01";
    const string hero=guid+",\"小法-山谷\",0x511,0x80000000";
    const string other="Player-10-B02,\"队友-山谷\",0x514,0";
    const string mob="Creature-0-1-2981-9-250076-AA,\"古树,一号\",0x10a48,0";
    const string pet="Pet-0-0-1-6-1,\"小狼\",0x1111,0";
    const string guardian="Creature-0-2-12-7-111-CC,\"图腾\",0x2111,0";
    const string normal="100,145,-1,64,0,0,0,nil,nil,nil,ST";
    const string sw="70,90,-1,1,0,0,0,nil,nil,nil";
    const string arc="(105815,130544,2)";
    const string frost="(105779,130508,5),(105778,130507,3),(105777,130506,3)";
    const string fire="(105781,130510,1)";
    static void Ok(bool pass,string label) {
        count++;
        if(!pass){failures++;Console.Error.WriteLine("FAIL "+label);}
    }
    static void Near(double x,double y,string label){
        Ok(Math.Abs(x-y)<0.0001,label+" expected "+y+" got "+x);
    }
    static void Invalid(string data,string label){
        try {ReferenceTable.Read(new StringReader(data));Ok(false,label);}
        catch(InvalidDataException){Ok(true,label);}
    }
    static void Feed(Combat c,int ms,string line){
        DateTime dt=new DateTime(2026,12,24,18,0,0).AddMilliseconds(ms);
        c.Read(dt.ToString("M/d/yyyy HH:mm:ss.fff",Inv)+"8  "+line);
    }
    static void Start(Combat c,int ms=0,int boss=3344){
        Feed(c,ms,"ENCOUNTER_START,"+boss+",\"古树,一号\",242,20,2981");
    }
    static Combat New(string q="",int id=3344){
        var c=new Combat(q);Start(c,0,id);return c;
    }
    static Pull Finish(Combat c,int ms=10000,int boss=3344,bool kill=true){
        Feed(c,ms,"ENCOUNTER_END,"+boss+",\"古树,一号\",242,20,"+(kill?"1":"0")+","+ms);
        c.Sync();return c.Runs.Last();
    }
    static string Info(int cls,string talents,string id=guid){
        return "COMBATANT_INFO,"+id+",0,57,78,92,58,73,"+String.Concat(Enumerable.Repeat("0,",16))+
            "792,"+cls+",["+talents+"],(0,0,0,0),[(1,2,(3,4,5),(),())],[Player-1,123,1],1,0,0,0";
    }
    static string Spell(int id=10199,string tail=normal,string src=hero,string dst=mob,string ev="SPELL_DAMAGE"){
        return ev+","+src+","+dst+","+id+",\"测试,技能\",0x40,"+tail;
    }
    static string Advanced(string who,string owner){
        return who+","+owner+",115,180,21,0,330,0,0,0,0,350,350,0,-9321.39,552.29,1429,4.0183,9,";
    }
    static string Swing(bool extra,string src=hero,string dst=mob,string value=sw){
        return (extra?"SWING_DAMAGE_LANDED,":"SWING_DAMAGE,")+src+","+dst+","+value;
    }
    static void Tables(){
        var lines=File.ReadAllLines("dps.tsv",Encoding.UTF8);
        refs=ReferenceTable.Read(new StringReader(String.Join("\n",lines)));
        Ok(refs.Count>=455 && refs.Count<=460 && refs.Count==lines.Length-1,"reference count");
        Ok(Specs.Keys.Count==20 && Specs.Zh.Count==27 && TreeIndex.ByTree.Count==27,"class scope");
        Ok(TreeIndex.ByTree.Values.SelectMany(x=>x).Distinct().Count()==467,"unique talents");
        var bosses=new HashSet<int>(new int[]{1084}.Concat(Enumerable.Range(3337,13)).Concat(Enumerable.Range(3483,9)));
        var gaps=new HashSet<int>{14881,14882,14823,14902,14903};
        var visited=new HashSet<string>();
        foreach(string line in lines.Skip(1)){
            string[] a=line.Split('\t');
            int boss=int.Parse(a[0],Inv),spec=Specs.Keys.Single(k=>k.Value==a[2]).Key;
            string key=boss+"/"+spec;
            Ok(bosses.Contains(boss)&&visited.Add(key),"unique known pair "+key);
            Band b=refs.Get(boss,spec);
            Ok(b!=null&&b.Boss==a[1]&&b.Players>=20&&b.Low>0&&b.High>b.Low,"valid metrics "+key);
            Near(b.Percent(double.Parse(a[3],Inv)),50,"median "+key);
            Near(b.Percent(double.Parse(a[4],Inv)),75,"upper quartile "+key);
            Ok(0<=b.Percent(0)&&b.Percent(0)<b.Percent(b.Low)&&b.Percent(2*b.High)>75&&b.Percent(2*b.High)<=100,"range "+key);
        }
        foreach(int key in Specs.Keys.Keys)foreach(int boss in bosses){
            if(refs.Get(boss,key)==null)Ok(boss==3488&&gaps.Contains(key),"unexpected gap "+boss+"/"+key);
        }
        foreach(int key in gaps){
            var p=new Pull{Id=3488,Player="本人",Hits=12,AutoSpec=key,Personal=400,Start=DateTime.Today,Last=DateTime.Today.AddSeconds(1)};
            if(refs.Get(3488,key)==null)Ok(!p.Score(refs).HasValue,"no borrowing from another spec "+key);
        }
        Ok(refs.Get(2753,14882)==null && refs.Get(3344,0)==null,"unknown boss and spec");
        Invalid("bad\n","invalid heading");
        Invalid(String.Join("\n",lines.Take(10)),"short baseline");
        Invalid(String.Join("\n",lines)+"\n"+lines[1],"duplicate baseline");
        Console.WriteLine("Reference: {0} rows, {1} bosses, {2} DPS categories",refs.Count,bosses.Count,Specs.Keys.Count);
    }
    static void Trees(){
        foreach(var t in TreeIndex.ByTree){
            foreach(int node in t.Value){
                int cls;string split;
                int seen=Specs.Talent(Info(t.Key/10,"("+node+",600,1)"),out cls,out split);
                Ok(cls==t.Key/10 && seen==t.Key,"node "+node);
            }
            Combat c=New();
            Feed(c,5,Info(t.Key/10,"("+t.Value[0]+",600,1)"));
            Feed(c,500,Spell(t.Key==14842?5221:77777));
            Pull f=Finish(c);
            Ok(f.AutoSpec==t.Key&&f.Blocked==!Specs.IsOutput(t.Key),"classify "+t.Key);
            Ok(f.Score(refs).HasValue==Specs.IsOutput(t.Key),"gate "+t.Key);
            if(!Specs.IsOutput(t.Key)){
                f.Override=14821;
                Ok(f.Blocked && f.Spec==t.Key && !f.Score(refs).HasValue,"manual DPS cannot replace healer or tank "+t.Key);
            }
        }
        int cl;string sp;
        Ok(Specs.Talent(Info(1482,arc+","+frost),out cl,out sp)==14823&&sp=="2/0/11","realistic mage split");
        foreach(string bad in new[]{"",arc+","+arc,arc+",(999999,77,1)",arc+",(104923,77,1)",arc+",(105779,77,6)",arc+",(105779,77,2)","(105815,11,999999999999)","(105815,11,x)"}){
            Ok(Specs.Talent(Info(1482,bad),out cl,out sp)==0,"bad or tied talents "+bad);
        }
        Ok(Specs.Talent(Info(1482,String.Join(",",TreeIndex.ByTree[14821].Take(11).Select(i=>"("+i+",2,5)"))),out cl,out sp)==0,"more than 51 talents");
        Ok(Specs.Talent(Info(62,""),out cl,out sp)==0&&cl==0,"retail ID alone is insufficient");
        var c1=New(); Feed(c1,1,Info(1484,"(104938,129598,5)"));Feed(c1,10,Spell(5487));
        Ok(!Finish(c1).Score(refs).HasValue,"bear must not become a cat");
        var c2=New(); Feed(c2,1,Info(1484,"(104938,129598,5)"));Feed(c2,20,Spell());
        Ok(!Finish(c2).Score(refs).HasValue,"ambiguous feral");
        var cuts=new Combat("");
        Feed(cuts,-1500,Info(1482,arc));Start(cuts);Feed(cuts,1000,Spell());Finish(cuts);
        Start(cuts,15000);Feed(cuts,15001,Info(1482,fire));Feed(cuts,16000,Spell());Finish(cuts,25000);
        Start(cuts,27000);Feed(cuts,28000,Spell());Finish(cuts,37000);
        Ok(cuts.Runs.Select(r=>r.AutoSpec).SequenceEqual(new[]{14821,14822,0}),"spec switching and expiry");
        // No ordinary events between pulls. A new pre-pull talent snapshot may arrive
        // before the next encounter marker, while the previous pull is still Current.
        var gap=New();
        Feed(gap,1,Info(1482,arc));Feed(gap,100,Spell());var prior=Finish(gap);
        Ok(prior.AutoSpec==14821 && prior.Split=="2/0/0","original pull classified as Arcane");
        Feed(gap,30000,Info(1482,fire));gap.Sync();Start(gap,30500);
        Feed(gap,31000,Spell());var next=Finish(gap,40500);
        Ok(prior.AutoSpec==14821 && prior.Split=="2/0/0","new pre-pull snapshot must not relabel previous pull");
        Ok(next.AutoSpec==14822 && next.Split=="0/1/0","new pull consumes its pre-pull Fire snapshot");
    }
    static void Signals(){
        foreach(int[] pair in new[]{new[]{12042,14821},new[]{11129,14822},new[]{11426,14823},
            new[]{24858,14841},new[]{19574,14851},new[]{1310687,14852},new[]{1310536,14853},new[]{1311701,14863},
            new[]{15473,14873},new[]{399956,14881},new[]{13750,14882},new[]{1316709,14883},
            new[]{16166,14891},new[]{425336,14892},new[]{1316697,14901},new[]{425464,14902},new[]{412758,14903},
            new[]{12294,14911},new[]{23881,14912},new[]{23922,14913},new[]{408521,14893},new[]{10060,14871}}){
            var c=New();Feed(c,5,Spell(pair[0],ev:"SPELL_CAST_SUCCESS"));Feed(c,20,Spell());
            var f=Finish(c);Ok(f.AutoSpec==pair[1]&&f.Score(refs).HasValue==Specs.IsOutput(pair[1]),"spell "+pair[0]);
            if(!Specs.IsOutput(pair[1])){
                f.Override=14882;
                Ok(f.Blocked && !f.Score(refs).HasValue,"manual choice cannot override healer/tank spell "+pair[0]);
            }
        }
        var x=New();Feed(x,1,Spell(11129,src:other));Feed(x,2,Spell());var p=Finish(x);
        Ok(p.AutoSpec==0&&!p.Score(refs).HasValue,"ordinary spell and ally signal");
        p.Override=14822;Ok(p.Score(refs).HasValue,"manual selection");p.Override=0;
        x=New();Feed(x,1,Spell(12042));Feed(x,2,Spell(11129));Ok(Finish(x).AutoSpec==0,"conflicting spells");
        x=New();Feed(x,1,Info(1482,arc));Feed(x,2,Spell(11129));Ok(Finish(x).AutoSpec==14821,"snapshot takes precedence");
    }
    static void Identity(){
        var c=New(); Feed(c,1,Info(1488,"(105708,123,1)","Player-10-B02"));Feed(c,2,Info(1482,arc));
        Feed(c,100,Spell(src:mob,dst:hero));c.Sync();
        Ok(c.Current.Player=="小法-山谷"&&c.Current.Amount==0&&c.Current.AutoSpec==14821,"destination identifies self");
        Feed(c,120,Spell(src:other));Feed(c,200,Spell(src:hero.Replace("0x511","1297")));
        var f=Finish(c);Ok(f.Hits==1&&f.Amount==100&&f.Name=="古树,一号","ignore peers and parse quoted comma");
        c=New();Feed(c,100,Spell(src:hero.Replace("0x511","0x551")));Ok(Finish(c).Player=="","hostile mine");
        c=New();Feed(c,100,Spell(src:other));Ok(Finish(c).Player=="","no recorder is not first player");
        string twin=other.Replace("队友-山谷","小法-山林");
        c=New("小法");Feed(c,100,Spell());Feed(c,102,Spell(src:twin));f=Finish(c);
        Ok(f.Ambiguous&&f.Amount==0&&!f.Score(refs).HasValue,"ambiguous short name");
        c=New(" 小法-山谷- ");Feed(c,100,Spell());Feed(c,110,Spell(src:twin));f=Finish(c);
        Ok(!f.Ambiguous&&f.ManualName&&f.Player=="小法-山谷"&&f.Amount==100,"qualified name");
        c=New("小");Feed(c,100,Spell());Ok(Finish(c).Amount==0,"partial character match");
        c=New();Feed(c,100,Spell());Feed(c,105,Spell(src:other.Replace("0x514","0x511")));
        Ok(Finish(c).Ambiguous,"multiple recorders");
        c=New();Feed(c,100,Spell(src:hero.Replace("0x511","0x80511")));Ok(Finish(c).Amount==100,"extra flag bits");
    }
    static void Damage(){
        var c=New(); Feed(c,1,Info(1482,arc));
        Feed(c,100,Spell(tail:Advanced(mob.Split(',')[0],"0000000000000000")+"120,180,20,4,0,0,10,nil,nil,nil,AOE"));
        Feed(c,110,Spell(ev:"SPELL_PERIODIC_DAMAGE"));Feed(c,120,Spell(ev:"DAMAGE_SHIELD"));
        Feed(c,130,Spell(ev:"RANGE_DAMAGE"));Feed(c,140,Spell(tail:"20,60,20,4,0,0,0,nil,nil,nil"));
        Feed(c,150,Spell(ev:"SPELL_HEAL"));Feed(c,155,Spell(ev:"SPELL_MISSED"));
        Feed(c,160,Spell(dst:other));Feed(c,170,Spell(dst:mob.Replace("0x10a48","0x10a18")));
        var f=Finish(c);Ok(f.Amount==400&&f.Rejected==0,"damage, overkill, friendly units, status tails");
        c=New();Feed(c,1,Info(1482,arc));Feed(c,100,Spell());
        foreach(string t in new[]{"99,120",normal.Replace("100,","oops,"),normal.Replace("-1,","x,"),"-1,145,-1,4,0,0,0,nil,nil,nil,ST"})
            Feed(c,200,Spell(tail:t));
        f=Finish(c);Ok(f.Amount==100&&f.Rejected==4&&!f.Score(refs).HasValue,"corrupt damage blocks estimates");
        c=New();Feed(c,100,Swing(false));Feed(c,100,Swing(false));Feed(c,110,Swing(true));Feed(c,118,Swing(true));
        Feed(c,300,Swing(true));Feed(c,350,Swing(false));Feed(c,550,Swing(true));Feed(c,900,Swing(false));
        f=Finish(c);Ok(f.Hits==5&&f.Amount==350,"dual wield, reversed pairs, late solitary hit");
        c=New();Feed(c,100,Swing(false));Feed(c,100,Swing(true,dst:mob.Replace("250076","250077")));f=Finish(c);
        Ok(f.Amount==140,"independent targets");
        c=New();Feed(c,100,Spell(src:pet));Feed(c,110,Spell(src:guardian));Feed(c,140,Spell(src:pet.Replace("0x1111","0x1114").Replace("Pet-0","Pet-8")));
        Feed(c,200,Spell());f=Finish(c);Ok(f.Personal==100&&f.Pets==200&&f.Hits==3,"pets before recorder, other pet excluded");
        c=New("小法-山谷");Feed(c,1,Spell());Feed(c,20,Spell(src:pet,tail:Advanced(pet.Split(',')[0],guid)+normal));
        Feed(c,30,Spell(src:guardian));f=Finish(c);Ok(f.Pets==100&&f.Amount==200,"manual mode relies on explicit ownership");
        c=new Combat("");Feed(c,-1500,Spell(src:hero,dst:pet,ev:"SPELL_SUMMON"));Start(c);
        Feed(c,150,Spell(src:pet,dst:guardian,ev:"SPELL_SUMMON"));Feed(c,205,Spell(src:guardian.Replace("0x2111","0x2100")));Feed(c,350,Spell());
        f=Finish(c);Ok(f.Pets==100&&f.Personal==100,"pre-pull summon and nested guardian");
    }
    static void Boundaries(){
        var pending=New();pending.Current.Override=14882;Feed(pending,1,Info(1482,arc));Feed(pending,500,Spell());pending.Sync();
        Ok(pending.Current.Override==0&&pending.Current.Spec==14821,"ignore conflicting manual class after late snapshot");
        var c=New();Feed(c,1,Info(1482,arc));Feed(c,1000,Spell());c.Sync();
        Ok(c.Current.Active&&c.Current.Score(refs).HasValue,"in-progress estimate");
        Feed(c,1100,"ENCOUNTER_END,9999,\"其他\",242,20,1,1100");Ok(c.Current.Active,"ignore mismatched end");
        Feed(c,1200,banner);Ok(!c.Runs[0].Ended&&!c.Runs[0].Active&&!c.Runs[0].Score(refs).HasValue,"relog marks incomplete");
        Start(c,2000);Feed(c,3000,Spell());c.Sync();Ok(c.Current.AutoSpec==0,"relog clears talent");
        var f=Finish(c,5000,kill:false);Ok(f.Ended&&!f.Active&&!f.Kill,"wipe");
        c=new Combat("");c.Read("\uFEFF12/31/2026 23:59:59.0128  ENCOUNTER_START,3344,\"古树\",242,20,2981");
        c.Read("1/1/2027 00:00:00.5558  "+Spell());
        c.Read("1/1/2027 00:00:01.0258  ENCOUNTER_END,3344,\"古树\",242,20,1,2000");
        f=c.Runs.Single();Near(f.Seconds,2,"end event duration correction");Near(f.Dps,50,"year rollover");
        c=New();c.Read("2/30/2026 08:05:27.000-7  "+Spell());c.Read("unrelated");
        c.Read("12/24/2026 18:00:01.350-7  "+Spell());c.Sync();
        Near(c.Current.Seconds,1.35,"US timezone suffix");Ok(c.Current.Hits==1,"reject invalid date");
        c=New();Feed(c,500,Spell(12042));Finish(c,1000);Feed(c,1300,Spell());c.Sync();
        Ok(c.Runs[0].Amount==100,"exclude late damage");
    }
    static void Shadowfang(){
        var c=new Combat("");string line;
        while((line=Console.ReadLine())!=null)c.Read(line);
        c.Sync();var f=c.Runs.Single(p=>p.Id==2753);
        Console.WriteLine("2753: {0}, {1}, hits {2}, sum {3}, duration {4:F3}s, DPS {5:F3}, rejected {6}",
            f.Spec,f.Split,f.Hits,f.Amount,f.Seconds,f.Dps,f.Rejected);
        Ok(f.Ended&&f.Kill&&f.Personal==513&&f.Pets==0&&f.Hits==22&&f.Rejected==0,"shadowfang independent totals");
        Ok(f.AutoSpec==14882&&f.Split=="0/13/0"&&!f.Ambiguous&&f.Player!="","shadowfang recorder");
        Near(f.Seconds,20.298,"shadowfang official duration");Near(f.Dps,513/20.298,"shadowfang DPS");
        Ok(!f.Score(refs).HasValue,"no raid estimate for a dungeon");
    }
    public static int Main(string[] args){
        Console.InputEncoding=new UTF8Encoding(false);
        Console.OutputEncoding=new UTF8Encoding(false);
        if(args.Length>1||(args.Length==1&&args[0]!="--shadowfang"))return 2;
        Tables();Trees();Signals();Identity();Damage();Boundaries();
        if(args.Length==1)Shadowfang();
        Console.WriteLine("Checks {0}; failed {1}",count,failures);
        return failures==0?0:1;
    }
}
