using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

// No game files or network. Run from v2 alongside Combat, LogFiles, Ratings and TreeIndex.
internal static class LogChecks {
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    const string First = "小满-青山", Second = "微雨-海风";
    static int checks;
    static void Check(bool ok, string what) {
        if (!ok) throw new Exception(what);
        checks++;
    }
    static string At(int seconds, string row) {
        return new DateTime(2026, 12, 1).AddSeconds(seconds).ToString(
            "MM/dd/yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture) + "+8  " + row + "\r\n";
    }
    static string Start(int at) {
        return At(at, "ENCOUNTER_START,3343,\"练习,首领\",9,20,1");
    }
    static string End(int at, bool killed) {
        return At(at+10, "ENCOUNTER_END,3343,\"练习,首领\",9,20," + (killed ? "1" : "0") + ",10000");
    }
    static string GuidFor(string who) {
        return who == First ? "Player-9000-00000001" : "Player-9000-00000002";
    }
    static string Hit(int at, string who, int value) {
        return At(at, "SPELL_DAMAGE," + GuidFor(who) + ",\"" + who +
            "\",0x511,0,Creature-0-1-1-1-9000-00000001,\"练习,首领\",0x10a48,0,1239700,\"法术\",0x40," +
            value + "," + value + ",-1,64,0,0,0,nil,nil,nil,ST");
    }
    static string Fight(int at, string who, int node, int value) {
        string talent = "COMBATANT_INFO," + GuidFor(who) + "," +
            String.Join(",", Enumerable.Repeat("0",23)) + ",1482,[(" + node + ",1,5)]";
        return Start(at) + At(at,talent) + Hit(at+1,who,value) + End(at,true);
    }
    static void Append(string path, byte[] bytes, int start, int length) {
        using (var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            f.Write(bytes, start, length);
    }
    static void Incremental(string folder, string path) {
        File.WriteAllText(path, Fight(0,First,105798,700), Utf8);
        var live = new Live(folder, "");
        live.Poll(true);
        Check(live.Session.Runs.Count == 0, "startup replayed old data");
        File.AppendAllText(path, Start(20), Utf8);
        live.Poll(true);
        var pull = live.Session.Runs.Single();
        Check(pull.Active && pull.Name == "练习,首领", "open pull or quoted CSV");
        string hit = Hit(21,First,230);
        byte[] bytes = Utf8.GetBytes(hit);
        int cut = Utf8.GetByteCount(hit.Substring(0,hit.IndexOf(First,StringComparison.Ordinal)))+1;
        Append(path,bytes,0,cut);
        live.Poll(true);
        Check(pull.Hits == 0 && pull.Player == "", "decoded incomplete UTF-8");
        Append(path,bytes,cut,bytes.Length-cut-1);
        live.Poll(true);
        Check(pull.Hits == 0, "committed CR before LF");
        Append(path,bytes,bytes.Length-1,1);
        live.Poll(true);
        live.Poll(true);
        Check(pull.Player == First && pull.Hits == 1 && pull.Amount == 230, "split hit or double read");
        File.AppendAllText(path, Hit(22,First,230)+End(20,false)+Fight(40,Second,105781,321), Utf8);
        live.Poll(true);
        var next = live.Session.Runs.Last();
        Check(live.Session.Runs.Count == 2 && pull.Ended && !pull.Kill && !pull.Active, "wipe and restart");
        Check(pull.Amount == 460 && pull.Hits == 2 && pull.Dps == 46, "legitimate repeated hit lost");
        Check(next.Kill && next.Player == Second && next.AutoSpec == 14822 && next.Amount == 321, "new player");
        File.AppendAllText(path, Fight(60,Second,105762,456), Utf8);
        live.Poll(true);
        Check(next.AutoSpec == 14822 && live.Session.Runs.Last().AutoSpec == 14823, "respec changed old pull");
        Check(live.Session.Runs.Last().Amount == 456, "new pull kept previous damage");
    }
    static void Rotation(string folder, string path) {
        var live = new Live(folder, "");
        File.AppendAllText(path, Start(80)+Hit(81,First,11)+"trailing fragment", Utf8);
        live.Poll(true);
        var first = live.Session.Runs.Single();
        File.WriteAllText(path, Fight(100,Second,105781,22), Utf8);
        live.Poll(true);
        Check(!first.Active && !first.Ended && first.Amount == 11, "truncate did not close partial pull");
        Check(live.Session.Runs.Count == 2 && live.Session.Runs.Last().Amount == 22, "truncate lost new bytes");
        File.AppendAllText(path, "unclosed row", Utf8);
        live.Poll(true);
        string other = Path.Combine(folder,"WoWCombatLog-new.txt");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(other, Fight(120,First,105798,33), Utf8);
        live.Poll(true);
        live.Poll(true);
        Check(live.FileName == other && live.Session.Runs.Count == 3, "rotation or duplicate poll");
        Check(live.Session.Runs.Last().Amount == 33, "carried fragment into next file");
    }
    static void Offline(string folder) {
        string a = Path.Combine(folder,"one.txt"), b = Path.Combine(folder,"two.LOG");
        File.WriteAllText(a,Fight(140,First,105798,55).TrimEnd('\r','\n'),Utf8);
        File.WriteAllText(b,Fight(160,Second,105781,66)+Start(180)+Hit(181,First,77),Utf8);
        int prev = -1;
        var pulls = LogFiles.Analyze(new[]{b,a,b,Path.Combine(folder,".","one.txt")}, "", p => {
            Check(prev <= p && p <= 100, "bad progress"); prev = p;
        }, CancellationToken.None);
        Check(prev == 100 && pulls.Count == 3, "offline progress or duplicate path");
        Check(pulls[0].Kill && pulls[0].Amount == 55 && pulls[0].AutoSpec == 14821, "EOF without LF or wrong order");
        Check(pulls[1].Kill && pulls[1].Amount == 66 && pulls[1].Player == Second, "offline second file");
        Check(!pulls[2].Active && !pulls[2].Ended && pulls[2].Amount == 77, "incomplete final pull");
        var fixedName = LogFiles.Analyze(new[]{b}, First, null, CancellationToken.None);
        Check(fixedName[0].Amount == 0 && fixedName[1].Amount == 77, "manual name ignored");
        bool canceled = false;
        try { LogFiles.Analyze(new[]{a}, "", null, new CancellationToken(true)); }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled, "ignored cancellation");
        // Put the first byte of the player's name at the end of a 256 KiB read.
        string row = Fight(200,First,105798,99);
        int before = Utf8.GetByteCount(row.Substring(0,row.IndexOf(First,StringComparison.Ordinal)));
        File.WriteAllText(a,new string('x',262144-before-2)+"\n"+row,Utf8);
        bool appended = false;
        var snapshot = LogFiles.Analyze(new[]{a}, "", p => {
            if (appended) return;
            appended = true;
            File.AppendAllText(a,Fight(220,Second,105762,88),Utf8);
        }, CancellationToken.None);
        Check(appended && snapshot.Count == 1 && snapshot[0].Kill, "snapshot included a concurrent append");
        Check(snapshot[0].Player == First && snapshot[0].Amount == 99, "character split across read buffers");
        Check(LogFiles.Analyze(new[]{a},"",null,CancellationToken.None).Count == 2, "next analysis missed append");
    }
    static void Rewrite(string folder) {
        string log = Path.Combine(folder,"WoWCombatLog-test.log");
        string skip = log+".bak";
        string prefix = new string('x',5000)+"\n";
        File.WriteAllText(log,prefix+Fight(240,First,105798,123),Utf8);
        File.SetLastWriteTimeUtc(log,DateTime.UtcNow.AddMinutes(1));
        File.WriteAllText(skip,Fight(240,First,105798,999),Utf8);
        File.SetLastWriteTimeUtc(skip,DateTime.UtcNow.AddMinutes(2));
        var live = new Live(folder,"");
        Check(live.FileName == log, "live ignored .log or selected a backup");
        long oldLength = new FileInfo(log).Length;
        File.WriteAllText(log,prefix+Fight(260,First,105798,456),Utf8);
        Check(new FileInfo(log).Length == oldLength, "rewrite fixture size");
        live.Poll();
        Check(live.Session.Runs.Count == 1 && live.Session.Runs[0].Amount == 456, "equal-length overwrite");
        File.WriteAllText(log,prefix+Fight(280,Second,105781,789)+Fight(300,First,105798,101),Utf8);
        live.Poll();
        live.Poll(true);
        Check(live.Session.Runs.Select(x=>x.Amount).SequenceEqual(new long[]{456,789,101}),
            "longer overwrite lost a pull or read it twice");
        File.AppendAllText(log,Fight(320,Second,105762,222),Utf8);
        live.Poll(true);
        Check(live.Session.Runs.Count == 4 && live.Session.Runs.Last().Amount == 222, "append after overwrite");
        bool rejected = false;
        try { LogFiles.Analyze(new[]{skip},"",null,CancellationToken.None); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected,"offline accepted a backup extension");
    }
    static void Main() {
        string dir = Path.GetFullPath(Path.Combine("build","log-checks-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(dir);
        try {
            string path = Path.Combine(dir,"WoWCombatLog-one.txt");
            var live = new Live(dir,"");
            live.Poll(true);
            Check(live.FileName == "", "empty folder");
            Incremental(dir,path);
            live.Poll(true);
            Check(live.Session.Runs.Count == 4, "new file in initially empty folder");
            Rotation(dir,path);
            Offline(dir);
            Rewrite(dir);
            Console.WriteLine("Log checks passed ({0})", checks);
        } finally {
            foreach (string name in new[]{"WoWCombatLog-one.txt","WoWCombatLog-new.txt","one.txt","two.LOG",
                "WoWCombatLog-test.log","WoWCombatLog-test.log.bak"})
                File.Delete(Path.Combine(dir,name));
            Directory.Delete(dir);
        }
    }
}
