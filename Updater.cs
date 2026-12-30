using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// WoW Forever Progress 的公开击杀统计。口径见 /en/about#methodology-boss。
// 仅 GET 固定首领页。页面只在内存中解析。个人日志不参与更新。
internal static class Updater
{
    const string Header = "id\tboss\tspec\tp50\tp75\tcount\tdated\turl";
    const string Base = "https://wowforeverprogress.com/en/raids/";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    sealed class Boss
    {
        internal readonly int Id;
        internal readonly string Name, Url;
        internal Boss(int id, string name, string path) { Id = id; Name = name; Url = Base + path; }
    }

    // ENCOUNTER_START 编号核自 BigWigsMods/BigWigs_Forever，提交 4dc90c9。
    static readonly Boss[] Bosses = {
        new Boss(1084, "奥妮克希亚", "onyxias-lair/onyxia"),
        new Boss(3337, "班达拉尔", "hyjal-summit/bandalar"),
        new Boss(3338, "老暮暗潜伏者", "hyjal-summit/old-gloomlurker"),
        new Boss(3339, "迷时军团", "hyjal-summit/time-lost-battalion"),
        new Boss(3340, "希尔维斯翠丝与风暴怨灵", "hyjal-summit/sylvestris-dusksong"),
        new Boss(3341, "月蚀女祭司", "hyjal-summit/anara-chillwind"),
        new Boss(3342, "阿拉罗的复苏", "hyjal-summit/elder-minderel"),
        new Boss(3343, "追踪者静风", "hyjal-summit/tracker-stillwind"),
        new Boss(3344, "腐朽古树", "hyjal-summit/ancient-of-decay"),
        new Boss(3345, "深渊者加拉里斯", "hyjal-summit/gharalis-the-abyssal"),
        new Boss(3346, "鬼影缠身的卡斯里斯", "hyjal-summit/kathris-the-haunted"),
        new Boss(3347, "荆棘议会", "hyjal-summit/council-of-thorns"),
        new Boss(3348, "缚梦者尼苏斯", "hyjal-summit/nythus-the-dreambound"),
        new Boss(3349, "荒野之王", "hyjal-summit/the-wild-king"),
        new Boss(3483, "悲伤之井", "barrow-deeps/well-of-sorrow"),
        new Boss(3484, "阿梅斯拉克斯", "barrow-deeps/amethrax"),
        new Boss(3485, "萨亚德的折磨", "barrow-deeps/ravus-and-darlissa"),
        new Boss(3486, "长者纠爪", "barrow-deeps/elder-tangleclaw"),
        new Boss(3487, "德利纳尔·歌木", "barrow-deeps/dellynar-songwood"),
        new Boss(3488, "翁布里诺斯", "barrow-deeps/umbrinoth"),
        new Boss(3489, "恐网者卡利斯", "barrow-deeps/khalith-the-dreadspinner"),
        new Boss(3490, "索尼娅·暗影之谷", "barrow-deeps/sonya-darkhallow"),
        new Boss(3491, "寒嚎", "barrow-deeps/chillhowl"),
    };
    static readonly HashSet<string> Dps = new HashSet<string>(StringComparer.Ordinal) {
        "Balance Druid", "Feral Druid", "Beast Mastery Hunter", "Marksmanship Hunter",
        "Survival Hunter", "Arcane Mage", "Fire Mage", "Frost Mage", "Retribution Paladin",
        "Shadow Priest", "Assassination Rogue", "Combat Rogue", "Subtlety Rogue",
        "Elemental Shaman", "Enhancement Shaman", "Affliction Warlock", "Demonology Warlock",
        "Destruction Warlock", "Arms Warrior", "Fury Warrior"
    };

    public static string Refresh(string dest, Action<int,int,string> report)
    {
        // 兼容较旧的 .NET Framework 默认协议设置，保留系统原有的协议选择。
        if ((int)ServicePointManager.SecurityProtocol != 0)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        return RefreshCore(dest, report, Download);
    }

    static string Download(string url)
    {
        for (int attempt = 0; ; attempt++)
        {
            try {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "ForeverPersonalStats/2.0";
                // 不把 Windows 本机缓存里的旧页面当成本次更新。
                req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.AllowAutoRedirect = false;
                req.Timeout = req.ReadWriteTimeout = 15000;
                using (var response = (HttpWebResponse)req.GetResponse()) {
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new InvalidDataException("页面未正常返回");
                    using (var stream = response.GetResponseStream())
                    using (var data = new MemoryStream()) {
                        var buf = new byte[32768];
                        int n;
                        while ((n = stream.Read(buf, 0, buf.Length)) > 0) {
                            if (data.Length + n > 8 * 1024 * 1024)
                                throw new InvalidDataException("页面大小异常");
                            data.Write(buf, 0, n);
                        }
                        return Utf8.GetString(data.GetBuffer(), 0, (int)data.Length);
                    }
                }
            } catch (WebException ex) {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null) resp.Dispose();
                if (ex.Status == WebExceptionStatus.NameResolutionFailure ||
                    ex.Status == WebExceptionStatus.ProxyNameResolutionFailure)
                    throw new IOException("无法解析统计站或代理地址，请检查网络与 DNS", ex);
                if (attempt >= 1 || ex.Status == WebExceptionStatus.ProtocolError) throw;
                Thread.Sleep(1200);
            }
        }
    }

    static int Number(string value)
    {
        if (!Regex.IsMatch(value, @"^(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)$"))
            throw new InvalidDataException("数值格式不正确");
        return int.Parse(value.Replace(",", ""), NumberStyles.None, Inv);
    }

    static List<string> Parse(string page, Boss boss, string date)
    {
        if (!page.Contains("rel=\"canonical\" href=\"" + boss.Url + "\""))
            throw new InvalidDataException("首领页地址不符");
        int i = page.IndexOf("Spec performance in kills", StringComparison.Ordinal);
        int j = i < 0 ? -1 : page.IndexOf("</table>", i, StringComparison.Ordinal);
        if (j < 0 || j - i > 256000) throw new InvalidDataException("未找到完整击杀统计表");
        // 页面第一张专精表是 DPS，后面的 HPS 表不读取。
        string table = page.Substring(i, j - i);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        bool first = true;
        foreach (Match row in Regex.Matches(table, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.Singleline)) {
            var cells = new List<string>();
            foreach (Match field in Regex.Matches(row.Groups[1].Value, @"<t[hd]\b[^>]*>(.*?)</t[hd]>", RegexOptions.Singleline)) {
                string text = WebUtility.HtmlDecode(Regex.Replace(field.Groups[1].Value, "<[^>]*>", " "));
                cells.Add(Regex.Replace(text, @"\s+", " ").Trim());
            }
            if (first) {
                if (string.Join("|", cells) != "#|Damage (DPS)|Players|Median|P75")
                    throw new InvalidDataException("输出统计表头不匹配");
                first = false;
                continue;
            }
            if (cells.Count != 5 || Number(cells[0]) != result.Count + 1)
                throw new InvalidDataException("输出统计行不完整");
            string spec = cells[1];
            if (!Dps.Contains(spec) || !names.Add(spec))
                throw new InvalidDataException("输出专精缺失、重复或无法识别");
            int count = Number(cells[2]), p50 = Number(cells[3]), p75 = Number(cells[4]);
            if (count < 20 || p50 <= 0 || p75 <= p50)
                throw new InvalidDataException("样本数或分位线无效");
            result.Add(string.Format(Inv, "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}",
                boss.Id, boss.Name, spec, p50, p75, count, date, boss.Url));
        }
        // 翁布里诺斯目前有 15 个专精达到网站的 20 人下限，其余 22 个首领已齐全。
        if (result.Count < (boss.Id == 3488 ? 15 : Dps.Count))
            throw new InvalidDataException("网站本次提供的专精数量不足");
        return result;
    }

    // 测试时允许以模拟的公开页面代替网络请求，不改变解析和原子替换逻辑。
    internal static string RefreshCore(string dest, Action<int,int,string> report, Func<string,string> fetch)
    {
        dest = Path.GetFullPath(dest);
        // 同一批次使用相同的本地获取日期，并非官方榜单的更新时间。
        string date = DateTime.Now.ToString("yyyy-MM-dd", Inv);
        var data = new List<string>[Bosses.Length];
        int finished = 0;
        try {
            Parallel.For(0, data.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => {
                Boss boss = Bosses[i];
                try { data[i] = Parse(fetch(boss.Url), boss, date); }
                catch (Exception ex) { throw new InvalidDataException(boss.Name + "更新失败，" + ex.Message, ex); }
                lock (data) {
                    finished++;
                    if (report != null) report(finished, data.Length, boss.Name);
                }
            });
        } catch (AggregateException errors) {
            throw new InvalidDataException(errors.Flatten().InnerExceptions[0].Message, errors);
        }
        var lines = new List<string> { Header };
        foreach (var block in data) lines.AddRange(block);
        // 翁布里诺斯可能逐步从 15 个专精增至 20 个。仅检查总行数，
        // 无法拦住后续更新回退到旧样本或漏掉已公布专精的情况。
        if (File.Exists(dest)) {
            var available = new HashSet<string>(StringComparer.Ordinal);
            foreach (string row in lines) {
                var cols = row.Split('\t');
                available.Add(cols[0] + "\t" + cols[2]);
            }
            foreach (string row in File.ReadLines(dest, Encoding.UTF8)) {
                var cols = row.Split('\t');
                DateTime previous;
                if (cols.Length != 8 || !Dps.Contains(cols[2]) ||
                    !DateTime.TryParseExact(cols[6], "yyyy-MM-dd", Inv, DateTimeStyles.None, out previous)) continue;
                if (string.CompareOrdinal(cols[6], date) > 0)
                    throw new InvalidDataException("现有表的获取日期晚于今天，请检查系统时间");
                if (cols[0] == "3488" && !available.Contains(cols[0] + "\t" + cols[2]))
                    throw new InvalidDataException("翁布里诺斯的统计缺少原表已收录的专精");
            }
        }
        string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllLines(tmp, lines, Utf8);
            if (File.Exists(dest)) File.Replace(tmp, dest, null);
            else File.Move(tmp, dest);
        } finally {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        return string.Format(Inv, "已更新 {0} 个首领，{1} 条输出基准", finished, lines.Count - 1);
    }
}
