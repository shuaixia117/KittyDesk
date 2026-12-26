using System.Text;
using System.Text.RegularExpressions;

namespace KittyDesk.Core;

public sealed class Term
{
    public string English { get; set; } = "";
    public string Chinese { get; set; } = "";
    public string Context { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>她自己改过或添加的译法，优先显示、优先交给模型。</summary>
    public bool Mine { get; set; }
}

public sealed class Glossary
{
    public List<Term> Terms { get; private set; } = [];
    private Dictionary<string, List<Term>> _index = [];
    private int _maxWords = 1;

    public static Glossary Load(string path) => Parse(File.ReadAllText(path));

    public static Glossary Parse(string csv)
    {
        var rows = ReadCsv(csv.TrimStart('\uFEFF'));
        var g = new Glossary();
        if (rows.Count == 0) return g;
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(string n) => header.IndexOf(n);
        int e = Col("english"), c = Col("chinese"), x = Col("context"), n = Col("note"), m = Col("mine");
        if (e < 0 || c < 0) throw new FormatException("术语表第一行需要包含 english 和 chinese 两列。");
        foreach (var r in rows.Skip(1))
        {
            string Get(int i) => i >= 0 && i < r.Count ? r[i].Trim() : "";
            if (Get(e) == "" || Get(c) == "") continue;
            g.Terms.Add(new() { English = Get(e), Chinese = Get(c), Context = Get(x), Note = Get(n), Mine = Get(m) == "1" });
        }
        g.Reindex();
        return g;
    }

    public void Save(string path)
    {
        var sb = new StringBuilder("english,chinese,context,note,mine\r\n");
        foreach (var t in Terms)
            sb.AppendJoin(',', new[] { t.English, t.Chinese, t.Context, t.Note, t.Mine ? "1" : "" }.Select(Quote)).Append("\r\n");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true)); // 带 BOM，Excel 直接打开不乱码
        File.Move(tmp, path, true);
    }

    public void Replace(IEnumerable<Term> terms)
    {
        Terms = terms.Where(t => !string.IsNullOrWhiteSpace(t.English) && !string.IsNullOrWhiteSpace(t.Chinese)).ToList();
        Reindex();
    }

    /// <summary>记下她选定的译法。同一英文的其他释义保留，只是排在后面。</summary>
    public void Prefer(string english, string chinese, string note = "")
    {
        var key = Key(english);
        if (key == "" || string.IsNullOrWhiteSpace(chinese)) return;
        var same = Terms.Where(t => Key(t.English) == key).ToList();
        foreach (var t in same) t.Mine = false;
        var hit = same.Find(t => t.Chinese == chinese.Trim());
        if (hit is null)
        {
            hit = new() { English = english.Trim(), Chinese = chinese.Trim(), Note = note, Context = same.FirstOrDefault()?.Context ?? "" };
            Terms.Add(hit);
        }
        hit.Mine = true;
        Reindex();
    }

    private void Reindex()
    {
        _index = []; _maxWords = 1;
        foreach (var t in Terms)
        {
            var k = Key(t.English);
            if (k == "") continue;
            if (!_index.TryGetValue(k, out var l)) _index[k] = l = [];
            l.Add(t);
            _maxWords = Math.Max(_maxWords, k.Count(ch => ch == ' ') + 1);
        }
        foreach (var l in _index.Values) l.Sort((a, b) => b.Mine.CompareTo(a.Mine));
    }

    /// <summary>整条精确命中（忽略大小写、连字符、断行、末尾冒号和简单复数）。</summary>
    public IReadOnlyList<Term> Exact(string text) => _index.TryGetValue(Key(text), out var l) ? l : [];

    /// <summary>在段落里找术语：长的优先，互不重叠，按出现顺序。每个英文词条只给首选译法。</summary>
    public IReadOnlyList<Term> FindIn(string text)
    {
        // 句读处断开，避免跨句拼出一个并不存在的术语。
        var found = new List<Term>(); var seen = new HashSet<string>();
        foreach (var clause in Regex.Split(text, @"[.,;:!?()\[\]{}""“”](?=\s|$)|[()\[\]{}""“”]"))
        {
            var w = Key(clause).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < w.Length;)
            {
                var step = 1;
                for (var n = Math.Min(_maxWords, w.Length - i); n >= 1; n--)
                {
                    var k = string.Join(' ', w, i, n);
                    if (!_index.TryGetValue(k, out var l)) continue;
                    if (seen.Add(k)) found.Add(l[0]);
                    step = n; break;
                }
                i += step;
            }
        }
        return found;
    }

    internal static string Key(string s)
    {
        s = Regex.Replace(s, @"[\u2010-\u2015\u2212]", "-").Replace("\u00AD", "").Replace("\uFB01", "fi").Replace("\uFB02", "fl");
        s = Regex.Replace(s, @"&(?=\w)", "");                 // 菜单助记符 &File
        var words = Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]+(?:['’.]\p{L}+)*").Select(m => Singular(m.Value));
        return string.Join(' ', words);
    }

    private static string Singular(string w)
    {
        if (w.Length < 5 || !w.EndsWith('s') || w.EndsWith("ss") || w.EndsWith("us") || w.EndsWith("is")) return w;
        if (w.EndsWith("ies")) return w[..^3] + "y";
        if (Regex.IsMatch(w, "(sh|ch|ss|x|z)es$")) return w[..^2];
        return w[..^1];
    }

    private static string Quote(string s) => s.AsSpan().ContainsAny(",\"\r\n") ? $"\"{s.Replace("\"", "\"\"")}\"" : s;

    private static List<List<string>> ReadCsv(string s)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); var q = false;
        void EndRow() { row.Add(cell.ToString()); cell.Clear(); if (row.Exists(c => c.Length > 0)) rows.Add(row); row = []; }
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (q)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < s.Length && s[i + 1] == '"') { cell.Append('"'); i++; }
                else q = false;
            }
            else if (c == '"' && cell.Length == 0) q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        EndRow();
        return rows;
    }

    public const string BuiltInCsv =
        "english,chinese,context,note\r\n" +
        "residual,残差,数值仿真,描述离散方程当前的不平衡程度\r\n" +
        "convergence,收敛,数值仿真,判断时同时核对关心的物理量\r\n" +
        "boundary condition,边界条件,数值仿真,给定在计算域边界上的条件\r\n" +
        "pressure outlet,压力出口,流体仿真,一种出口边界条件\r\n" +
        "pressure drop,压降,流体仿真,需明确上下游位置\r\n" +
        "under-relaxation factor,欠松弛因子,数值仿真,控制迭代更新幅度\r\n" +
        "mesh refinement,网格加密,数值仿真,局部或全局增加网格分辨率\r\n" +
        "may be attributed to,可能归因于,论文,保留推测语气\r\n";
}
