using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Globalization;
using System.Text;

internal static class UpdaterChecks
{
    static readonly Dictionary<string, string> Pages = new Dictionary<string, string>();
    static void Assert(bool ok, string cause)
    {
        if (!ok) throw new Exception(cause);
    }
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length > 0 && args[0] == "--live") {
            string dest = args.Length > 1 ? args[1] : "build/live.tsv";
            Console.WriteLine(Updater.Refresh(dest, (n, total, boss) => Console.WriteLine("{0}/{1} {2}", n, total, boss)));
            return;
        }
        string path = "build/checks.tsv";
        var rows = File.ReadAllLines("dps.tsv").Skip(1).Select(line => line.Split('\t')).ToArray();
        foreach (var group in rows.GroupBy(c => c[7])) {
            var html = new StringBuilder("<link rel=\"canonical\" href=\"" + group.Key + "\"><h3>Spec performance in kills</h3><table>");
            html.Append("<tr><th>#</th><th>Damage (DPS)</th><th>Players</th><th>Median</th><th>P75</th></tr>");
            int rank = 0;
            foreach (var row in group) html.AppendFormat("<tr><td>{0}</td><td><b>{1}</b></td><td>{2}</td><td>{3}</td><td>{4}</td></tr>",
                ++rank, row[2].Replace(" ", "<!-- --> <!-- -->"), row[5], row[3], row[4]);
            Pages.Add(group.Key, html.Append("</table><table><tr><td>Holy Priest</td></tr></table>").ToString());
        }
        int count = 0;
        File.WriteAllText(path, "old");
        var before = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Console.WriteLine(Updater.RefreshCore(path, (n, total, boss) => {
            Assert(n == ++count && total == 23 && boss != "", "progress");
        }, url => Pages[url]));
        string source = File.ReadAllText(path);
        var dates = File.ReadAllLines(path).Skip(1).Select(line => line.Split('\t')[6]).Distinct().ToArray();
        Assert(dates.Length == 1 && (dates[0] == before ||
            dates[0] == DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "retrieval date");
        Assert(source.Contains("追踪者静风") && File.ReadAllBytes(path).SequenceEqual(
            new UTF8Encoding(false, true).GetBytes(source)), "strict UTF-8 without BOM");
        Assert(count == 23 && File.ReadAllLines(path).Length == rows.Length + 1, "all rows");
        Assert(!source.Contains("Holy Priest"), "HPS");
        Action<Func<string,string>> reject = (change) => {
            bool failed = false;
            try { Updater.RefreshCore(path, null, url => url.EndsWith("/onyxia") ? change(Pages[url]) : Pages[url]); }
            catch (InvalidDataException) { failed = true; }
            Assert(failed && File.ReadAllText(path) == source, "preserve old file");
        };
        reject(html => {throw new IOException("network down");});
        reject(html => {throw new WebException("DNS", WebExceptionStatus.NameResolutionFailure);});
        reject(html => html.Replace("Damage (DPS)", "Healing (HPS)"));
        reject(html => html.Replace("Arcane<!-- --> <!-- -->Mage", "Holy Priest"));
        reject(html => html.Replace("Arcane", "Fire"));
        reject(html => html.Replace("/onyxia\"", "/x\""));
        reject(html => html.Replace("<td>1</td>", "<td>3</td>"));
        reject(html => html.Replace("<td>1</td>", "<td>bad</td>"));
        var valid = source;
        source = valid.Replace("\t" + dates[0] + "\t", "\t2999-01-01\t");
        File.WriteAllText(path, source);
        reject(html => html);
        var missing = rows.Where(row => row[0] != "3488").Select(row => row[2])
            .Except(rows.Where(row => row[0] == "3488").Select(row => row[2])).FirstOrDefault();
        if (missing != null) {
            string[] oldRow = valid.Split('\n').First(line => line.StartsWith("3488\t")).TrimEnd().Split('\t');
            oldRow[2] = missing;
            source = valid + string.Join("\t", oldRow) + Environment.NewLine;
            File.WriteAllText(path, source);
            reject(html => html);
        }
        File.WriteAllText(path, valid, new UTF8Encoding(false));
        Console.WriteLine("Updater tests passed");
    }
}
