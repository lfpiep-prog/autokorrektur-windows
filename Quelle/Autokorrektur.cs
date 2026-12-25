// Autokorrektur Deutsch/Englisch: Wortkorrektur bei Leertaste, Satzpruefung bei Satzende oder Enter.
// Laeuft komplett lokal (LanguageTool auf 127.0.0.1). Getippter Text wird nirgends gespeichert.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;

static class Native
{
    public delegate IntPtr HookProc(int n, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct KB { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct U { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public U u; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] public struct GUITHREADINFO { public int cb; public int flags; public IntPtr active, focus, capture, menu, move, caret; public RECT rc; }
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint tid);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int cb);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint tid);
    [DllImport("user32.dll")] public static extern int ToUnicodeEx(uint vk, uint scan, byte[] st, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder sb, int n, uint flags, IntPtr hkl);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO g);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, uint f, StringBuilder sb, ref int n);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] public static extern bool SetInformationJobObject(IntPtr j, int c, IntPtr p, int len);
    [DllImport("kernel32.dll")] public static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);

    public static readonly IntPtr OWN = new IntPtr(0x4C4B4F31);    // eigene Korrektur, wird ignoriert
    public static readonly IntPtr REPLAY = new IntPtr(0x4C4B4F32); // zurueckgehaltene Taste, zaehlt als echt
    public static readonly IntPtr TEST = new IntPtr(0x4C4B4F33);   // Tipptest, wird wie die echte Tastatur behandelt

    public static INPUT Key(ushort vk, ushort scan, uint flags, IntPtr extra)
    {
        var i = new INPUT(); i.type = 1; i.u.ki.vk = vk; i.u.ki.scan = scan; i.u.ki.flags = flags; i.u.ki.extra = extra; return i;
    }
    // Windows nimmt manchmal nur einen Teil an: den Rest nachreichen, sonst fehlt das Satzende. Ergebnis: nicht angenommene Tasten
    public static int Send(List<INPUT> l)
    {
        int pos = 0, leer = 0;
        while (pos < l.Count && leer < 50)
        {
            var teil = l.GetRange(pos, l.Count - pos).ToArray(); int n = (int)SendInput((uint)teil.Length, teil, Marshal.SizeOf(typeof(INPUT)));
            pos += n; if (n == 0) leer++; else leer = 0; if (pos < l.Count) Thread.Sleep(10);
        }
        return l.Count - pos;
    }
}

class Match { public int Off, Len; public string Rule, Cat, Type; public List<string> Rep = new List<string>(); }

// ---------------------------------------------------------------- Sprachlogik
class Engine
{
    public const int Port = 8931;
    readonly string dir, wordsFile, rulesFile;
    readonly HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> off = new HashSet<string>();
    readonly Dictionary<string, Match> cache = new Dictionary<string, Match>();
    public string LastLang = "de-DE";
    Process java, node; IntPtr job; int nodeStarts;
    readonly HashSet<string> leave = new HashSet<string>();                      // zurueckgenommene Texte, nur im Arbeitsspeicher
    public void Leave(string t) { lock (leave) leave.Add(t.Trim()); }
    bool Left(string t) { lock (leave) return leave.Contains(t.Trim()); }
    public volatile bool Ready;

    static readonly HashSet<string> DE = Set("ich du er wir ihr mich dich sich uns euch mir dir ihm ihn ihnen der die das dem den des ein eine einen einem einer eines und oder aber nicht kein keine ist sind war waren wird werden wurde hat habe haben hatte bin bist mit von zu zum zur auf für fuer im am bei nach aus wenn weil dass daß ob als wie was wer wo auch nur noch schon mal ja nein doch dann denn hier heute morgen gestern kann können muss soll will möchte hallo danke bitte sehr gut geht gibt es mein meine dein deine sein seine unser über unter vor alle immer jetzt etwas nichts mehr viel");
    static readonly HashSet<string> EN = Set("i you he she we they me him them the a an and or but not no is are was were be been has have had do does did don't dont with of to on for in at by from if because that whether as how what who where also only still already yes then than here today tomorrow yesterday can could must should will would like hello thanks please very good my your his our their about under before all always now something nothing more much this these those it its there when which just get got go goes");
    static readonly HashSet<string> Umgang = Set("hoff glaub find mach komm geh sag denk hab wär könnt würd grad ne nem nen n mal nix gehts haste biste");
    static HashSet<string> Set(string s) { return new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase); }

    public Engine(string d)
    {
        dir = d; wordsFile = Path.Combine(d, "Meine Wörter.txt"); rulesFile = Path.Combine(d, "Abgeschaltete Regeln.txt");
        Reload();
    }
    public void Reload()
    {
        lock (own) { own.Clear(); foreach (var w in Read(wordsFile)) own.Add(w); }
        lock (off) { off.Clear(); foreach (var w in Read(rulesFile)) off.Add(w); }
    }
    public static IEnumerable<string> Read(string f)
    {
        if (!File.Exists(f)) return new string[0];
        return File.ReadAllLines(f, Encoding.UTF8).Select(x => x.Trim()).Where(x => x != "" && !x.StartsWith("#")).ToArray();
    }
    public void LearnWord(string w) { lock (own) if (own.Add(w)) File.AppendAllText(wordsFile, w + Environment.NewLine, Encoding.UTF8); }
    public void DisableRule(string k) { lock (off) if (off.Add(k)) File.AppendAllText(rulesFile, k + Environment.NewLine, Encoding.UTF8); }
    bool Known(string w) { lock (own) return own.Contains(w); }
    bool IsOff(string k) { lock (off) return off.Contains(k); }

    public void StartServer()
    {
        var p = new ProcessStartInfo(Path.Combine(dir, @"Java\bin\java.exe"),
            "-Xms128m -Xmx1g -XX:+UseSerialGC -cp languagetool-server.jar org.languagetool.server.HTTPServer --port " + Port + " --config ..\\languagetool.properties");
        p.WorkingDirectory = Path.Combine(dir, "LanguageTool"); p.UseShellExecute = false; p.CreateNoWindow = true;
        job = Native.CreateJobObject(IntPtr.Zero, null);
        // KILL_ON_JOB_CLOSE: der Pruefdienst endet immer mit dem Programm
        int len = IntPtr.Size == 8 ? 144 : 112; IntPtr mem = Marshal.AllocHGlobal(len);
        for (int i = 0; i < len; i++) Marshal.WriteByte(mem, i, 0);
        Marshal.WriteInt32(mem, 16, 0x2000); Native.SetInformationJobObject(job, 9, mem, len); Marshal.FreeHGlobal(mem);
        java = Process.Start(p); Native.AssignProcessToJobObject(job, java.Handle);
        if (node != null && !node.HasExited) try { node.Kill(); } catch { }
        nodeStarts = 0; StartNode();
    }
    // Satzzeichen-Modell; fehlt der Ordner, laeuft alles andere normal weiter
    public void StartNode()
    {
        string z = Path.Combine(dir, "Satzzeichen"), exe = Path.Combine(z, "node.exe"); if (!File.Exists(exe) || !File.Exists(Path.Combine(z, "model.onnx")) || nodeStarts++ > 3) return;
        try { node = Process.Start(new ProcessStartInfo(exe, "dienst.js") { WorkingDirectory = z, UseShellExecute = false, CreateNoWindow = true }); Native.AssignProcessToJobObject(job, node.Handle); } catch { }
    }
    public bool NodeDead { get { return node != null && node.HasExited && nodeStarts <= 3; } }
    public bool ServerDead { get { return java != null && java.HasExited; } }
    public void WarmUp()
    {
        for (int i = 0; i < 120; i++)
        {
            try { Check("de-DE", "Das ist ein kurzer Tetst, damit es schnel geht.", 60000); Check("en-US", "This is a shrot test, so that it are fast.", 60000); break; }
            catch { Thread.Sleep(500); }
        }
        try { foreach (var w in new[] { "korregiert", "automatishc", "schreibn", "Er hat mir gesagt, das ich kommen soll weil es regnet.", "Wegen dem Wetter weiß ich nicht ob wir morgen fahrn, aber ich hoffe es.", "Kannst du mir bitte die datei schicken?" }) Check("de-DE", w, 60000);
              Check("en-GB", "becuase", 60000);
              foreach (var w in new[] { "becuase", "He go to school every day and dont like it.", "However, I think this are a apple." }) Check("en-US", w, 60000);
              for (int i = 0; i < 3; i++) foreach (var w in new[] { "ich hätte gerne eine korektur auf meinem rechner " + i + ".", "er hat gesagt das ich komen soll weil es regnet " + i, "i dont recieve teh mail " + i + "." }) FixSentence(w, true, 60000, new List<string>());
              LastLang = "de-DE"; Ready = true; } catch { }
    }
    public void Stop() { try { if (java != null && !java.HasExited) java.Kill(); } catch { } try { if (node != null && !node.HasExited) node.Kill(); } catch { } }

    public List<Match> Check(string lang, string text, int timeout)
    {
        var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Port + "/v2/check");
        rq.Method = "POST"; rq.Proxy = null; rq.Timeout = timeout; rq.ReadWriteTimeout = timeout; rq.ContentType = "application/x-www-form-urlencoded";
        rq.ServicePoint.Expect100Continue = false; rq.ServicePoint.ConnectionLimit = 8; rq.ServicePoint.UseNagleAlgorithm = false;
        var body = Encoding.UTF8.GetBytes("language=" + lang + "&disabledCategories=TYPOGRAPHY,STYLE,REDUNDANCY,COLLOQUIALISMS&text=" + Uri.EscapeDataString(text));
        using (var s = rq.GetRequestStream()) s.Write(body, 0, body.Length);
        string js; using (var r = rq.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) js = sr.ReadToEnd();
        var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(js);
        var res = new List<Match>();
        foreach (Dictionary<string, object> m in (IEnumerable)root["matches"])
        {
            var rule = (Dictionary<string, object>)m["rule"];
            var x = new Match { Off = (int)m["offset"], Len = (int)m["length"], Rule = (string)rule["id"], Type = (string)rule["issueType"], Cat = (string)((Dictionary<string, object>)rule["category"])["id"] };
            foreach (Dictionary<string, object> r in (IEnumerable)m["replacements"]) { x.Rep.Add((string)r["value"]); if (x.Rep.Count >= 12) break; }
            res.Add(x);
        }
        return res;
    }

    // null = Wort ist in dieser Sprache in Ordnung
    Match WordErr(string lang, string w, int timeout)
    {
        string k = lang + w; Match m;
        lock (cache) if (cache.TryGetValue(k, out m)) return m;
        m = Check(lang, w, timeout).FirstOrDefault(x => x.Off == 0 && x.Len == w.Length && (x.Cat == "TYPOS" || x.Type == "misspelling"));
        if (m != null && lang == "en-US" && WordErr("en-GB", w, timeout) == null) m = null;       // britisch ist auch richtig
        lock (cache) { if (cache.Count > 5000) cache.Clear(); cache[k] = m; }
        return m;
    }

    public string Lang(string text)
    {
        int d = 0, e = 0;
        foreach (Match2 t in Tokens(text)) { if (DE.Contains(t.S)) d++; if (EN.Contains(t.S)) e++; if (Regex.IsMatch(t.S, "[äöüßÄÖÜ]")) d++; }
        if (d > e) LastLang = "de-DE"; else if (e > d) LastLang = "en-US";
        return LastLang;
    }
    class Match2 { public string S; }
    static IEnumerable<Match2> Tokens(string t) { foreach (System.Text.RegularExpressions.Match m in Regex.Matches(t, @"[\p{L}']+")) yield return new Match2 { S = m.Value }; }

    // Aufwand, um vom Getippten zum Vorschlag zu kommen; typische Tippfehler sind billig
    static double Cost(string a, string b)
    {
        if (a == b) return 0;
        if (string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase)) return 0.2;
        a = a.ToLower(); b = b.ToLower();
        if (b.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss") == a) return 0.3;
        if (b.Replace("'", "") == a) return 0.3;
        int n = a.Length, m = b.Length; var d = new double[n + 1, m + 1];
        for (int i = 1; i <= n; i++) d[i, 0] = i; for (int j = 1; j <= m; j++) d[0, j] = j * 1.3;
        for (int i = 1; i <= n; i++) for (int j = 1; j <= m; j++)
            {
                double sub = a[i - 1] == b[j - 1] ? 0 : (Near(a[i - 1], b[j - 1]) ? 0.95 : 1.1);
                double del = i > 1 && a[i - 1] == a[i - 2] ? 0.7 : 1.0;
                double ins = j > 1 && b[j - 1] == b[j - 2] ? 0.7 : 0.8;
                double v = Math.Min(d[i - 1, j - 1] + sub, Math.Min(d[i - 1, j] + del, d[i, j - 1] + ins));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 0.6);
                d[i, j] = v;
            }
        return d[n, m];
    }
    static bool Near(char x, char y)
    {
        string[] r = { "qwertzuiopü", "asdfghjklöä", "yxcvbnm" };
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { int p = r[i].IndexOf(x), q = r[j].IndexOf(y); if (p >= 0 && q >= 0 && Math.Abs(i - j) <= 1 && Math.Abs(p - q) <= 1) return true; }
        return false;
    }
    static bool Skip(string w)
    {
        if (w.Length < 2 && w != "i") return true;
        if (!Regex.IsMatch(w, @"^\p{L}[\p{L}'-]*$")) return true;                 // Zahlen, Links, Pfade
        return w.Length > 1 && w.Substring(1).Any(char.IsUpper);                 // HPI, iPhone, GmbH
    }

    // Verrutschtes Leerzeichen: "hoff eich" -> "hoffe ich"
    public string FixPair(string a, string b, int timeout)
    {
        if (a.Length < 2 || b.Length < 2 || Known(a) || Known(b) || !Regex.IsMatch(a + b, @"^\p{L}+$")) return null;
        foreach (var x in new[] { new[] { a + b[0], b.Substring(1) }, new[] { a.Substring(0, a.Length - 1), a[a.Length - 1] + b } })
        {
            if (x[0].Length < 2 || x[1].Length < 2 || !x[1].Skip(1).All(char.IsLower) || !x[0].Skip(1).All(char.IsLower)) continue;
            foreach (var set in new[] { DE, EN })
            {
                string lang = set == DE ? "de-DE" : "en-US"; if (!set.Contains(x[0]) && !set.Contains(x[1])) continue;
                if ((WordErr("de-DE", a, timeout) == null || WordErr("en-US", a, timeout) == null) && (WordErr("de-DE", b, timeout) == null || WordErr("en-US", b, timeout) == null)) return null;
                if (WordErr(lang, x[0], timeout) == null && WordErr(lang, x[1], timeout) == null) return x[0] + " " + x[1];
            }
        }
        return null;
    }

    // Beste Korrektur fuer ein einzelnes Wort oder null
    public string FixWord(string w, string context, bool sentence, int timeout)
    {
        if (Skip(w) || Known(w) || Umgang.Contains(w)) return null;
        string main = Lang(context), other = main == "de-DE" ? "en-US" : "de-DE";
        if (w == "i") return main == "en-US" ? "I" : null;
        var a = WordErr(main, w, timeout); if (a == null) return null;
        var b = WordErr(other, w, timeout);
        string best = null; double bc = 99, second = 99; var haeufig = new Dictionary<string, double>(); bool cap = char.IsUpper(w[0]);
        foreach (var src in new[] { a, b })
        {
            if (src == null) continue;
            for (int i = 0; i < src.Rep.Count; i++)
            {
                var r = src.Rep[i]; if (r == "" || r.EndsWith("-") || (r.Contains("-") && !w.Contains("-"))) continue;
                double c = Cost(w, r) + i * 0.07 + (src == b ? 0.45 : 0) + (r.Contains(" ") ? 0.5 : 0);
                if (src == a && c <= 1.15 && w.Length > 1 && (main == "de-DE" ? DE : EN).Contains(r)) haeufig[r] = c;
                if (cap && char.IsLower(r[0])) c += 0.2;
                if (r == best) continue;
                if (c < bc) { second = bc; bc = c; best = r; } else if (c < second) second = c;
            }
        }
        if (best == null) return null;
        if (!cap && w.Length >= 3 && w.Length <= 4 && b != null && haeufig.Count == 1 && !string.Equals(best, w, StringComparison.CurrentCultureIgnoreCase) && haeufig.First().Value - bc < 0.35) return haeufig.First().Key;
        bool caseOnly = string.Equals(best, w, StringComparison.CurrentCultureIgnoreCase);
        if (b == null && !(sentence && caseOnly)) return null;                   // in der anderen Sprache richtig
        double max = w.Length <= 3 ? 0.75 : w.Length <= 6 ? 1.25 : 1.35;
        if (w.Length <= 4 && second - bc < 0.3) return null;                     // kurz und mehrdeutig: lieber stehen lassen
        if (cap && w.Length <= 7) max = 0.75;                                    // kurze grossgeschriebene Woerter sind oft Namen
        else if (cap) max = 1.3;
        if (bc > max) return null;
        if (cap && char.IsLower(best[0])) best = char.ToUpper(best[0]) + best.Substring(1);
        return best;
    }

    static readonly HashSet<string> Cats = Set("TYPOS GRAMMAR PUNCTUATION CASING CONFUSED_WORDS COMPOUNDING MISC HILFESTELLUNG_KOMMASETZUNG");
    const string Pron = "ich|du|er|sie|es|wir|ihr|man";
    static readonly Regex Dass = new Regex(@"\b(glaube|glaubst|glaubt|glauben|denke|denkst|denkt|denken|dachte|hoffe|hofft|hoffen|meine|meint|meinte|finde|weiß|weißt|wissen|wusste|sage|sagt|sagte|gesagt|gemeint|gehört|gemerkt|gedacht|geschrieben|schade|sicher|froh)((?: (?:mal|ja|auch|doch|eigentlich|halt|einfach|nur|schon))*),? das (?=(" + Pron + @")\b)", RegexOptions.IgnoreCase);
    static readonly Regex Dass3 = new Regex(@"\b((?:glaube|denke|hoffe|meine|finde|weiß|dachte|wusste) ich|(?:glaubst|denkst|meinst|findest|weißt) du),? das (?=(" + Pron + @")\b)", RegexOptions.IgnoreCase);
    static readonly Regex Ganze = new Regex(@"\b([Dd])as ganze(?=[.,!?]|$| (?:auch|hier|jetzt|so|wird|ist|war|hat|kann|soll|sollte|funktioniert|klappt|geht|gleich|mal|noch|dann|schon|nicht|gut (?:funktioniert|klappt|läuft|geht|ist|war|aussieht)|[a-zäöüß]{3,}en)\b)");
    static readonly Regex Im = new Regex(@"\bihm (?=(?:chat|internet|auto|moment|büro|zug|text|fenster|browser|bett|urlaub|garten|sommer|winter|herbst|frühling|kino|supermarkt|kalender|ordner|dokument)\b)", RegexOptions.IgnoreCase);
    static readonly Regex Versch = new Regex(@"\b([Vv])erschieden (?=\p{Lu}\p{L}+(?:en|n|er|e|s)\b)");
    static readonly Regex Dass2 = new Regex(@"\b(glaube|glaubst|glaubt|denke|denkst|denkt|dachte|hoffe|hoff|hofft|weiß|weißt|wusste|gesagt|gemeint|gehört|gemerkt|gedacht)((?: (?:mal|ja|auch|doch|eigentlich|halt|einfach|nur|schon))*),? das (?=(das|die|der|mein|meine|dein|deine|dieser|diese|dieses|wenn)\b)", RegexOptions.IgnoreCase);
    // "ich meine eigentlich das das ..." -> dass das; auch dreifaches das
    static readonly Regex Dass5 = new Regex(@"\b(ich (?:will|möchte|wollte)),? das (?=(?:du|wir|ihr|er|es) )", RegexOptions.IgnoreCase);
    static readonly Regex Dass4 = new Regex(@"\b(ich (?:meine|meinte|finde|sage|will|wollte|möchte)|(?:meine|meinte|finde|sage) ich)((?: (?:mal|ja|auch|doch|eigentlich|halt|einfach|nur|schon))*),? das (?=das\b)", RegexOptions.IgnoreCase);
    static readonly Regex Aber = new Regex(@"^((?:[^\s,;:]+ ){2,}(?!(?:ist|war|bin|sind|hat|habe|haben|hast|wird|werde|werden|kann|muss|soll|will|darf|mag|wenn|falls|weil|da|dann|nun|jetzt|oder|und|als|dass|ob|wie|was|wo|sondern) )[^\s,;:.!?]+) aber (?=(?:ich|du|er|wir|ihr|man|es|sie) \p{Ll}+|(?:der|die|das|mein|meine|dein|deine) \p{L}+ (?:ist|sind|war|waren|hat|haben|wird|werden|kann|geht|fehlt|muss)\b)", RegexOptions.IgnoreCase);
    static readonly Regex Paar = new Regex(@"\b((?:nach|mit|von|bei|seit|aus|vor|zu) ein paar \p{L}+(?:er|e|el))(?= |[.,!?]|$)", RegexOptions.IgnoreCase);
    static readonly Regex Haelfte = new Regex(@"\b(es )werden ((?:\p{Ll}+ )?die Hälfte)\b");
    static readonly Regex Neben = new Regex(@"^(\s*(?:Wenn|Falls|Sobald|Obwohl|Nachdem|Bevor|Weil|Solange)\s+(?:\S+\s+){2,}?\S*[^\s,])\s+((?:wird|werde|werden|ist|bin|sind|hat|habe|haben|kann|können|muss|müssen|soll|sollte|will|gehe|geht|komme|kommt|mache|macht|würde|gibt|könnte|darf)\s+(?:" + Pron + @"|das|der|die|den|dem|ein|eine|mein|meine|sein|seine)\b)", RegexOptions.IgnoreCase);

    // Korrigiert einen Satz. applied: angewendete Regeln (fuer Rueckgaengig)
    public string FixSentence(string s, bool atStart, int budget, List<string> applied)
    {
        if (Left(s)) return s;
        var sw = Stopwatch.StartNew(); string lang = Lang(s);
        if (Regex.IsMatch(s, @"(^|\s)[@#/:]\p{L}|https?:|www\.")) return s;       // Erwaehnungen, Befehle, Links
        for (int pass = 0; pass < 3; pass++)
        {
            string before = s;
            if (!IsOff("EIGENE_LEERZEICHEN")) s = Note(Regex.Replace(s, @"(?<=[\p{L}\d]) +([.,!?])(?=\s|$)", "$1"), s, "EIGENE_LEERZEICHEN", applied);
            if (lang == "de-DE")
            {
                if (!IsOff("EIGENE_GANZE")) s = Note(Ganze.Replace(s, "$1as Ganze"), s, "EIGENE_GANZE", applied);
                if (!IsOff("EIGENE_IM")) s = Note(Im.Replace(s, "im "), s, "EIGENE_IM", applied);
                if (!IsOff("EIGENE_VERSCHIEDENE")) s = Note(Versch.Replace(s, "$1erschiedene "), s, "EIGENE_VERSCHIEDENE", applied);
                if (!IsOff("EIGENE_PAAR")) s = Note(Paar.Replace(s, "$1n"), s, "EIGENE_PAAR", applied);
                if (!IsOff("EIGENE_HAELFTE")) s = Note(Haelfte.Replace(s, "$1wird $2"), s, "EIGENE_HAELFTE", applied);
                if (!IsOff("EIGENE_NAMEN")) s = Note(Regex.Replace(s, @"(?<![\p{L}\p{N}._/\\-])claude(?![\p{L}\p{N}_/\\-]|\.\p{L})", "Claude"), s, "EIGENE_NAMEN", applied);
                if (!IsOff("EIGENE_ABER")) s = Note(Aber.Replace(s, "$1, aber "), s, "EIGENE_ABER", applied);
                if (!IsOff("EIGENE_DASS")) s = Note(Dass5.Replace(Dass4.Replace(Dass3.Replace(Dass2.Replace(Dass.Replace(s, "$1$2, dass "), "$1$2, dass "), "$1, dass "), "$1$2, dass "), "$1, dass "), s, "EIGENE_DASS", applied);
                if (!IsOff("EIGENE_KOMMA") && !s.Contains(",")) s = Note(Neben.Replace(s, "$1, $2"), s, "EIGENE_KOMMA", applied);
            }
            int left = budget - (int)sw.ElapsedMilliseconds; if (left < 30) return s;
            var ms = Check(lang, s, left); int end = s.Length + 1;
            foreach (var m in ms.OrderByDescending(x => x.Off).ThenByDescending(x => x.Len))
            {
                if (m.Off + m.Len > end || !Cats.Contains(m.Cat) || m.Rep.Count == 0 || m.Rep[0] == "" || m.Type == "style") continue;
                string old = s.Substring(m.Off, m.Len), neu;
                if (IsOff(m.Rule) || IsOff(m.Rule + "|" + old)) continue;
                if (m.Rule == "UPPERCASE_SENTENCE_START") { if (!atStart) continue; neu = m.Rep[0]; }
                else if (m.Rule.Contains("SPELLER") || m.Rule.StartsWith("MORFOLOGIK"))
                {
                    left = budget - (int)sw.ElapsedMilliseconds; if (left < 30) return s;
                    neu = FixWord(old, s, true, left); if (neu == null) continue;
                }
                else
                {
                    if (m.Rep.Count > 3 || Known(old)) continue;                 // zu unsicher fuer automatisch
                    neu = m.Rep[0];
                }
                if (neu == old) continue;
                s = s.Substring(0, m.Off) + neu + s.Substring(m.Off + m.Len); end = m.Off; applied.Add(m.Rule + "|" + old);
            }
            if (s == before) break;
        }
        if (atStart && s.EndsWith(".") && !s.EndsWith("..")) s = Question(s, applied);
        lock (done) { if (done.Count > 2000) done.Clear(); done.Add(atStart + s); }
        return s;
    }
    // Durchgeschriebener Text (ab 8 Woertern, ohne Satzende dazwischen): Modell trennt ihn in Saetze.
    // Eigene Zeichen bleiben, Woerter werden nie veraendert. Erkennt es nur einen Satz, bleibt alles wie es ist.
    static readonly Regex Verb = new Regex("^(ist|sind|war|waren|wird|werden|wurde|wurden|hat|haben|kann|können|muss|müssen|soll|sollen|geht|gehen|fehlt|fehlen)$");
    static readonly Regex Ausruf = new Regex("^(ja|nein|ok|okay|danke|hallo|hey|hi|sorry|super|nee|doch|perfekt)$", RegexOptions.IgnoreCase);
    static readonly Regex KommaVor = new Regex("^(ich|du|er|es|wir|dann|aber|sondern|denn|weil|dass|ob|obwohl|bevor|nachdem|damit)$");
    string Punctuate(string t, List<string> applied)
    {
        if (IsOff("EIGENE_SATZZEICHEN") || Regex.IsMatch(t, @"  |[.!?;:]($|\s)|(^|\s)[@#/]\p{L}|https?:|www\.")) return t;
        var w = t.Split(' '); if (w.Length < 8 || w.Length > 120 || w.Any(x => x == "")) return t;
        string ans; var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8932/"); rq.Method = "POST"; rq.Proxy = null; rq.Timeout = 500; rq.ReadWriteTimeout = 500; rq.ServicePoint.Expect100Continue = false; rq.ServicePoint.UseNagleAlgorithm = false;
        var body = Encoding.UTF8.GetBytes(string.Join(" ", w.Select(x => { var y = x.TrimEnd(','); return y == "" ? "," : y; })));
        using (var q = rq.GetRequestStream()) q.Write(body, 0, body.Length);
        using (var a = rq.GetResponse()) using (var sr = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) ans = sr.ReadToEnd();
        var l = ans.Split('\n'); if (l.Length != w.Length) return t;
        var saetze = new List<string>(); var cur = new List<string>(); bool de = Lang(t) == "de-DE"; var komma = new List<string>(); bool kommaNeu = false;
        for (int i = 0; i < w.Length; i++)
        {
            var p = l[i].Split('\t'); string z = p[0]; bool own = w[i].EndsWith(","), last = i == w.Length - 1, end = last || ((z == "." || z == "?") && !own);
            string nx = last ? "" : w[i + 1], nn = i + 2 < w.Length ? w[i + 2] : "";
            // "... zuverlässig Zeichen werden ...": Hauptwort mit Verb dahinter beginnt einen neuen Satz; zwischen beiden steht nie ein Zeichen
            if (de && !own && !last && z == "," && cur.Count >= 2 && char.IsUpper(nx[0]) && Verb.IsMatch(nn) && !Regex.IsMatch(cur[0], "^(wenn|falls|weil|da|als|ob|obwohl|sobald|nachdem|bevor|während|seit)$", RegexOptions.IgnoreCase)) { z = "."; end = true; }
            else if (de && !own && !last && cur.Count == 0 && !Ausruf.IsMatch(w[i])) { z = ""; end = false; }           // kein Satz aus einem einzigen Wort
            bool sicher = de && !own && z == "," && (KommaVor.IsMatch(nx) && !Regex.IsMatch(w[i], "^(aber|und|oder|denn|sondern|dass|das|weil|wenn|ob|als|wie|was|wo|dann|da|so)$", RegexOptions.IgnoreCase) || (i == 0 && Ausruf.IsMatch(w[i]))); if (sicher) kommaNeu = true; komma.Add(sicher ? w[i] + "," : w[i]);
            if (!end) { cur.Add(own || z != "," ? w[i] : w[i] + ","); continue; }
            cur.Add(w[i]); string x = string.Join(" ", cur); cur.Clear();
            bool frage = z == "?" && (QDe.IsMatch(x) || QEn.IsMatch(x) || x.Count(c => c == ' ') < 3 || Regex.IsMatch(x, @"\b(hast|kannst|willst|bist|gehst|kommst|machst|möchtest|weißt) du\b|\b(do|are|can|will|would|could) you\b", RegexOptions.IgnoreCase));
            saetze.Add(x + (frage ? "?" : "."));
        }
        if (saetze.Count < 2 && kommaNeu) { applied.Add("EIGENE_SATZZEICHEN"); return string.Join(" ", komma); }
        if (saetze.Count < 2 || saetze.Average(x => x.Split(' ').Length) < 3) return t;  // ein Satz oder Aufzaehlung
        for (int i = 1; i < saetze.Count; i++) saetze[i] = char.ToUpper(saetze[i][0]) + saetze[i].Substring(1);
        applied.Add("EIGENE_SATZZEICHEN"); return string.Join(" ", saetze);
    }

    // Ganzer Absatz, Satz fuer Satz; schon gepruefte Saetze werden uebersprungen
    readonly HashSet<string> done = new HashSet<string>();
    public string FixParagraph(string t, bool atStart, int budget, List<string> applied)
    {
        if (Left(t)) return t; if (!IsOff("EIGENE_WAR") && Lang(t) == "de-DE") t = Note(Regex.Replace(t, @"(?<=\p{L} )(?:wr|wa)(?= (?:ein|eine|einen|nur|nicht|das|der|die|so|sehr|gut)\b)", "war"), t, "EIGENE_WAR", applied);
        if (!IsOff("EIGENE_LEERZEICHEN")) t = Note(Regex.Replace(t, @"(?<=[\p{L}\p{N},.!?]) {2,}(?=\p{L})", " "), t, "EIGENE_LEERZEICHEN", applied);
        var sw = Stopwatch.StartNew(); var parts = App.Split(t); var o = new StringBuilder();
        if (parts.Count > 0) try
            {   // nur der letzte Teil kann ohne Satzende sein
                string z = parts[parts.Count - 1], c = z.TrimEnd(' '), n = parts.Count > 1 || atStart ? Punctuate(c, applied) : c;   // Bruchstueck: keine Satzzeichen raten
                if (n != c) { parts.RemoveAt(parts.Count - 1); parts.AddRange(App.Split(n + z.Substring(c.Length))); }
            }
            catch { }
        for (int i = 0; i < parts.Count; i++)
        {
            string x = parts[i], core = x.TrimEnd(' '), tail = x.Substring(core.Length); bool last = i == parts.Count - 1; int left = budget - (int)sw.ElapsedMilliseconds;
            string k = (i > 0 || atStart) + core; bool known; lock (done) known = done.Contains(k);
            if (!known && left > 60 && Regex.Matches(core, @"\p{L}+").Count >= 2) try { core = FixSentence(core, i > 0 || atStart, left, applied); } catch { }
            if (last && (i > 0 || atStart)) core = Question(core, applied);
            o.Append(core).Append(tail);
        }
        return o.ToString();
    }
    const string WV = "geht|gehts|geht's|gehen|ist|sind|war|waren|hat|hast|habt|haben|bist|seid|kann|kannst|könnt|können|könnte|könnten|soll|sollen|sollst|sollte|muss|müssen|musst|machst|macht|machen|wird|werden|willst|wollt|wollen|heißt|gibt|gibt's|gibts|kommt|kommst|meinst|denkst|findest|sagst|würdest|würde|hältst|läuft|kostet|wäre|funktioniert|möchtest|brauchst|weißt|hattest|warst|steht|liegt";
    static readonly Regex QDe = new Regex(@"^\s*(?:(?:und|aber|also|hey|hi|hallo|na|ok|okay|sag mal|sorry)(?: \p{Lu}\p{L}+)?,? )?(?:(?:wie|was|wo|wer|wann|warum|wieso|weshalb|woher|wohin|wem|wen)(?: (?:viel|viele|lange|oft|weit|spät|gut|genau|denn))? (?:" + WV + @")\b|(?:welche|welcher|welches|welchen|welchem) \p{L}+ (?:" + WV + @")\b|(?:kannst|könntest|hast|bist|willst|würdest|möchtest|gehst|kommst|weißt|magst|machst|brauchst|sollst|musst|meinst|denkst|findest|darfst|hattest|warst|siehst|schreibst|glaubst) du\b|(?:habt|seid|könnt|wollt|geht|kommt) ihr\b|(?:können|sollen|wollen|haben|müssen|dürfen|könnten) wir\b|(?:kann|soll|darf|könnte) (?:ich|man|es|das|jemand)\b|(?:ist|gibt|geht|wird|hat) (?:das|es|jemand)\b)", RegexOptions.IgnoreCase);
    static readonly Regex QEn = new Regex(@"^\s*(?:(?:and|but|so|hey|hi|hello|ok|okay|sorry)(?: \p{Lu}\p{L}+)?,? )?(?:(?:what|how|why|when|where|who|which)(?: (?:much|many|long|often))? (?:is|are|was|were|do|does|did|can|could|should|would|will|have|has)\b|(?:what|how|where|who)'s\b|(?:do|does|did|are|is|can|could|would|will|should|have|has) (?:you|i|we|they|he|she|it|this|that|there|anyone)\b)", RegexOptions.IgnoreCase);
    // Klare Frage ohne Satzzeichen oder mit Punkt bekommt ein Fragezeichen
    public string Question(string s, List<string> applied)
    {
        if (IsOff("EIGENE_FRAGE") || s.Length > 250 || !Regex.IsMatch(s, @"[\p{L}\d]\.?$") || Regex.IsMatch(s, @", (dann|so|then) |\n")) return s;
        int wz = Regex.Matches(s, @"\p{L}+").Count; if (wz < 3 || wz > 16 || !(QDe.IsMatch(s) || QEn.IsMatch(s))) return s;
        applied.Add("EIGENE_FRAGE"); return s.TrimEnd('.') + "?";
    }
    static string Note(string neu, string old, string rule, List<string> l) { if (neu != old) l.Add(rule); return neu; }
}

// ---------------------------------------------------------------- Tastatur und Infofeld
class App : Form
{
    class Undo { public int Pos; public string Old, New, Word; public List<string> Rules; }
    readonly string dir; readonly Engine eng; readonly bool test;
    NotifyIcon tray; ToolStripMenuItem miOn, miApp; System.Windows.Forms.Timer timer;
    Native.HookProc kbProc, msProc; IntPtr kbHook; volatile int clicks;
    HashSet<string> exclude;
    // Zustand des aktuellen Absatzes
    readonly StringBuilder buf = new StringBuilder(); int gen, seenClicks; IntPtr seenFocus; bool atStart; volatile int fieldGen = -1; volatile bool fieldOk;
    readonly List<Undo> undo = new List<Undo>(); char dead;
    string enterOld, enterNew; bool sending; readonly Stopwatch lastKey = Stopwatch.StartNew(); bool enabled = true, holding, wantUndo; bool shift, ctrl, alt, ralt, win; bool enterShift; Stopwatch hold = new Stopwatch();
    readonly List<Native.INPUT> queued = new List<Native.INPUT>();
    string lastExe = ""; uint lastPid; bool lastExcluded; int ticks;

    public App(string d, bool t)
    {
        dir = d; test = t; diag = File.Exists(Path.Combine(d, "Diagnose an.txt")); eng = new Engine(d); LoadExclude();
        ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; WindowState = FormWindowState.Minimized;
        var h = Handle;
        var menu = new ContextMenuStrip();
        miOn = new ToolStripMenuItem("Autokorrektur aktiv (Strg+Alt+K)", null, delegate { Toggle(); }) { Checked = true };
        miApp = new ToolStripMenuItem("", null, delegate { ToggleApp(); });
        menu.Items.Add(miOn); menu.Items.Add(miApp); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Letzte Korrektur zurücknehmen: Strg+Alt+Z").Enabled = false;
        menu.Items.Add("Meine Wörter bearbeiten", null, delegate { Open("Meine Wörter.txt"); });
        menu.Items.Add("Ausgenommene Programme bearbeiten", null, delegate { Open("Ausnahmen.txt"); });
        menu.Items.Add("Abgeschaltete Regeln bearbeiten", null, delegate { Open("Abgeschaltete Regeln.txt"); });
        menu.Items.Add("Listen neu laden", null, delegate { eng.Reload(); LoadExclude(); lastPid = 0; });
        menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("Beenden", null, delegate { Quit(); });
        menu.Opening += delegate { miApp.Visible = lastExe != ""; miApp.Text = "In „" + lastExe + "“ " + (exclude.Contains(lastExe) ? "wieder einschalten" : "ausschalten"); };
        tray = new NotifyIcon { Icon = MakeIcon(Color.Gray), Text = "Autokorrektur startet …", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += delegate { Toggle(); };
        eng.StartServer();
        Task.Run(() => { eng.WarmUp(); BeginInvoke((Action)ShowState); });
        kbProc = KbHook; Hook();
        var mt = new Thread(MouseLoop) { IsBackground = true }; mt.Start();
        timer = new System.Windows.Forms.Timer { Interval = 40 }; timer.Tick += Tick; timer.Start();
    }
    protected override void SetVisibleCore(bool v) { base.SetVisibleCore(false); }
    public bool IsReady { get { return eng.Ready; } }
    void Hook()
    {
        var old = kbHook; kbHook = Native.SetWindowsHookEx(13, kbProc, Native.GetModuleHandle(null), 0);
        if (old != IntPtr.Zero) Native.UnhookWindowsHookEx(old);
    }
    void MouseLoop()
    {
        msProc = (n, w, l) => { int m = (int)w; if (n >= 0 && (m == 0x201 || m == 0x204 || m == 0x207)) clicks++; return Native.CallNextHookEx(IntPtr.Zero, n, w, l); };
        Native.SetWindowsHookEx(14, msProc, Native.GetModuleHandle(null), 0); Application.Run();
    }
    // Infofeld: gleiche Taste wie das App-Symbol, ohne Linie, weil sie so klein nicht lesbar ist
    static Icon MakeIcon(Color c)
    {
        using (var b = new Bitmap(32, 32)) using (var g = Graphics.FromImage(b)) using (var p = new System.Drawing.Drawing2D.GraphicsPath()) using (var t = new System.Drawing.Drawing2D.GraphicsPath()) using (var br = new SolidBrush(c)) using (var ff = new FontFamily("Segoe UI"))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            p.AddArc(0, 0, 13, 13, 180, 90); p.AddArc(18, 0, 13, 13, 270, 90); p.AddArc(18, 18, 13, 13, 0, 90); p.AddArc(0, 18, 13, 13, 90, 90); p.CloseFigure(); g.FillPath(br, p);
            t.AddString("Ab", ff, (int)FontStyle.Bold, 32, new PointF(0, 0), StringFormat.GenericTypographic); var q = t.GetBounds(); float k = Math.Min(26f / q.Width, 21f / q.Height);
            using (var m = new System.Drawing.Drawing2D.Matrix()) { m.Translate(15.5f, 15.5f); m.Scale(k, k); m.Translate(-q.X - q.Width / 2, -q.Y - q.Height / 2); t.Transform(m); } g.FillPath(Brushes.White, t);
            return Icon.FromHandle(b.GetHicon());
        }
    }
    void ShowState()
    {
        miOn.Checked = enabled; bool on = enabled && eng.Ready;
        tray.Icon = MakeIcon(on ? Color.FromArgb(4, 112, 80) : Color.Gray); tray.Text = !eng.Ready ? "Autokorrektur startet …" : enabled ? "Autokorrektur aktiv" : "Autokorrektur pausiert";
    }
    void Toggle() { enabled = !enabled; Reset(false); ShowState(); }
    void Quit() { tray.Visible = false; eng.Stop(); Native.UnhookWindowsHookEx(kbHook); Application.Exit(); }
    void Open(string f) { var p = Path.Combine(dir, f); if (!File.Exists(p)) File.WriteAllText(p, "", Encoding.UTF8); Process.Start("notepad.exe", "\"" + p + "\""); }
    void LoadExclude() { exclude = new HashSet<string>(Engine.Read(Path.Combine(dir, "Ausnahmen.txt")), StringComparer.OrdinalIgnoreCase); }
    void ToggleApp()
    {
        var f = Path.Combine(dir, "Ausnahmen.txt"); string e = lastExe;
        if (exclude.Contains(e)) File.WriteAllLines(f, File.ReadAllLines(f, Encoding.UTF8).Where(x => !x.Trim().Equals(e, StringComparison.OrdinalIgnoreCase)), Encoding.UTF8);
        else File.AppendAllText(f, e + Environment.NewLine, Encoding.UTF8);
        LoadExclude(); lastPid = 0;
    }

    // In Tipppausen schon einmal pruefen: bei Enter liegt das Ergebnis dann meist bereit, und der Pruefdienst bleibt wach
    class Vorab { public string Text, Res; public bool St; public List<string> Ru = new List<string>(); public Task T; }
    volatile Vorab vorab;
    void Vorpruefen()
    {
        if (enabled && eng.Ready && !voll && gemerkt != null && gemerktFokus == seenFocus && geholt != gen && !holding && !sending && fieldGen == gen && fieldOk && buf.Length > 0 && lastKey.ElapsedMilliseconds >= 250)
        {
            int gg = gen; geholt = gg; string b = buf.ToString(), alt0 = gemerkt;
            Task.Run(() =>
            {
                if (!Safe(gg)) return; bool mitte; string z = Zeile(out mitte); bool ok = Passt(z, b, alt0); Diag("Text davor aufnehmen=" + ok + " mitte=" + mitte + " gelesen=" + (z == null ? -1 : z.Length));
                BeginInvoke((Action)delegate { if (gg != gen) return; if (holding || sending || buf.ToString() != b) { geholt = -1; return; } if (ok) Aufnehmen(z); });
            });
            return;
        }
        if (!enabled || !eng.Ready || holding || sending || fieldGen != gen || !fieldOk || buf.Length < 8 || lastKey.ElapsedMilliseconds < 250) return;
        var alt = vorab; if (alt != null && !alt.T.IsCompleted) return;
        string t = buf.ToString(); if (alt != null && alt.Text == t && alt.St == atStart) return;
        if (Regex.Matches(t, @"\p{L}+").Count < 2) return;
        int g = gen; var v = new Vorab { Text = t, St = atStart };
        v.T = new Task(() => { try { if (!Safe(g)) return; var uhr = Stopwatch.StartNew(); string x = eng.FixParagraph(t, v.St, 6000, v.Ru); if (uhr.ElapsedMilliseconds < 5500) v.Res = x; Diag("vorab geprueft laenge=" + t.Length + " " + uhr.ElapsedMilliseconds + "ms"); } catch { } });
        vorab = v; v.T.Start();
    }
    void Tick(object s, EventArgs e)
    {
        if (holding && hold.ElapsedMilliseconds > 3300) Release();               // Enter nie haengen lassen
        Vorpruefen();
        if (wantUndo && !sending && lastKey.ElapsedMilliseconds > 30 && !ctrl && !alt && !ralt) { wantUndo = false; if (undo.Count > 0) DoUndo(); else if (enterOld != null) UndoEnter(); }
        if (++ticks % 250 == 0)
        {
            if (!holding && !sending) Hook();                                                // falls Windows den Hook entfernt hat
            if (eng.NodeDead) eng.StartNode();
            if (eng.ServerDead) { eng.Ready = false; ShowState(); eng.StartServer(); Task.Run(() => { eng.WarmUp(); BeginInvoke((Action)ShowState); }); }
        }
    }

    void Reset(bool start) { buf.Clear(); undo.Clear(); gen++; dead = '\0'; atStart = start; voll = false; if (start) gemerkt = null; }
    // Nach Klick oder Pfeiltaste ist der Puffer leer. Damit bei Enter nicht nur der Rest geprueft wird, kommt der selbst getippte
    // Text davor aus dem Feld zurueck: nur wenn der Cursor am Ende steht und er zum gemerkten passt (nichts Eingefuegtes oder Diktiertes).
    bool voll; string gemerkt; IntPtr gemerktFokus; int geholt = -1;
    void Merken() { if (voll && buf.Length > 0) { gemerkt = buf.ToString(); gemerktFokus = seenFocus; } }
    static volatile string lesung = "";
    // Chats: Enter schickt ab, egal wo der Cursor steht. Nur dort darf er vor der Korrektur ans Ende springen
    static readonly HashSet<string> chats = new HashSet<string>("claude WhatsApp WhatsApp.Root Discord slack Telegram Signal ms-teams Teams ChatGPT".Split(' '), StringComparer.OrdinalIgnoreCase);
    static string Zeile(out bool mitte) { string g; int d; return Zeile(out mitte, out g, out d); }
    // Steht der Cursor mitten in der Zeile: mitte, dazu die ganze Zeile und die Zahl der Zeichen dahinter
    static string Zeile(out bool mitte, out string ganze, out int danach)
    {
        mitte = false; ganze = null; danach = 0;
        try
        {
            var el = AutomationElement.FocusedElement; object vp, tp; if (el == null || el.Current.ControlType != ControlType.Edit || !el.TryGetCurrentPattern(ValuePattern.Pattern, out vp) || !el.TryGetCurrentPattern(TextPattern.Pattern, out tp)) return null;
            string v = (((ValuePattern)vp).Current.Value ?? "").Replace('\u00A0', ' '); if (v.EndsWith("\n")) return null; v = v.Substring(v.LastIndexOfAny(new[] { '\r', '\n' }) + 1);
            if (v == "" || v.Length > 3000 || v.Any(c => char.IsSurrogate(c) || c == '\uFFFC' || c == '\u200B' || c == '\u200D' || c == '\uFEFF')) return null;
            var sel = ((TextPattern)tp).GetSelection(); if (sel.Length != 1 || sel[0].GetText(1) != "") return null;
            var r = sel[0].Clone(); r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -v.Length - 2);
            string x = r.GetText(v.Length + 20).Replace('\u00A0', ' '); lesung = "gelesen " + x.Length + " von " + v.Length + ", Umbruch am Ende=" + x.EndsWith("\n") + ", an Stelle " + x.IndexOf(v, StringComparison.Ordinal);
            if (x.TrimEnd('\r', '\n').EndsWith(v, StringComparison.Ordinal)) return v; mitte = true; int p = v.Length - 1; while (p > 0 && !x.EndsWith(v.Substring(0, p), StringComparison.Ordinal)) p--;
            var n = sel[0].Clone(); n.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, v.Length - p); if (n.GetText(v.Length).Replace('\u00A0', ' ') == v.Substring(p)) { ganze = v; danach = v.Length - p; }
            lesung += " danach=" + danach; return null;   // nach einem Klick zaehlt der Browser einen Umbruch mit
        }
        catch { return null; }
    }
    static bool Passt(string zeile, string getippt, string alt)
    {
        if (zeile == null || alt == null || !zeile.EndsWith(getippt, StringComparison.Ordinal)) return false; string v = zeile.Substring(0, zeile.Length - getippt.Length); if (v == "") return false;
        int m = Math.Min(v.Length, alt.Length), a = 0, b = 0; while (a < m && v[a] == alt[a]) a++; while (b < m - a && v[v.Length - 1 - b] == alt[alt.Length - 1 - b]) b++;
        return a + b >= 0.7 * Math.Max(v.Length, alt.Length);
    }
    void Aufnehmen(string zeile) { buf.Clear(); buf.Append(zeile); undo.Clear(); atStart = true; voll = true; gemerkt = null; }

    bool Excluded(IntPtr fg)
    {
        uint pid; Native.GetWindowThreadProcessId(fg, out pid);
        if (pid != lastPid)
        {
            lastPid = pid; string path = ""; var h = Native.OpenProcess(0x1000, false, pid);
            if (h != IntPtr.Zero) { var sb = new StringBuilder(1024); int n = 1024; if (Native.QueryFullProcessImageName(h, 0, sb, ref n)) path = sb.ToString(); Native.CloseHandle(h); }
            string exe = Path.GetFileNameWithoutExtension(path); bool self = pid == (uint)Process.GetCurrentProcess().Id;
            lastExcluded = path == "" || exclude.Contains(exe) || Regex.IsMatch(path, @"\\(steamapps|Battle\.net|Ubisoft|Epic Games|Riot Games|\.minecraft|ModrinthApp)\\", RegexOptions.IgnoreCase);
            if (self) lastExcluded = !test; else lastExe = exe;
        }
        if (lastExcluded) return true;
        int st; return Native.SHQueryUserNotificationState(out st) == 0 && st == 3;  // Vollbildspiel
    }

    // Diagnose: nur wenn "Diagnose an.txt" im Programmordner liegt. Schreibt Zeiten und Gruende, nie getippten Text.
    readonly object diagLock = new object(); bool diag;
    void Diag(string was) { if (!diag) return; try { lock (diagLock) File.AppendAllText(Path.Combine(dir, "Diagnose.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + lastExe + " " + was + Environment.NewLine, Encoding.UTF8); } catch { } }
    // Geheime Felder: echte Passwortfelder und Eingabefelder, die nur so heissen (z. B. bei "Passwort anzeigen")
    static readonly Regex Geheim = new Regex(@"passw|passphrase|passcode|kennwort|kennwörter|geheimzahl|zugangscode|sicherheitscode|einmalcode|api[-_ ]?key|secret|(?<![a-z])(pwd|pin|tan|otp|cvc|cvv)(?![a-z])", RegexOptions.IgnoreCase);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    internal static bool Secret(AutomationElement el)
    {
        if (el == null) return false; var c = el.Current; if (c.IsPassword) return true;
        if (c.ControlType != ControlType.Edit) return false;                     // Dokumente duerfen "Passwort" im Titel haben
        foreach (var x in new[] { c.Name, c.AutomationId, c.HelpText }) if (!string.IsNullOrEmpty(x) && x.Length <= 80 && Geheim.IsMatch(x)) return true;
        return false;
    }
    static bool SecretWindow(IntPtr h)
    {   // klassische Windows-Felder, auch wenn die Abfrage oben nicht antwortet
        var sb = new StringBuilder(100); GetClassName(h, sb, 100); return sb.ToString().IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0 && (GetWindowLong(h, -16) & 0x20) != 0;
    }
    // Direkt vor jeder Pruefung noch einmal fragen, damit kein Passwort beim Pruefdienst landet
    bool Safe(int g)
    {
        if (g != gen || SecretWindow(seenFocus)) { Diag("abgelehnt gen=" + (g == gen)); if (g == gen) Lock(g); return false; }
        bool geheim = false; var t = Task.Run(() => { try { geheim = Secret(AutomationElement.FocusedElement); } catch { } });
        if (!t.Wait(500)) { Diag("Sicherheitsabfrage dauert zu lange"); return false; } if (geheim) Lock(g); return !geheim && g == gen && !(fieldGen == g && !fieldOk);
    }
    void Lock(int g) { BeginInvoke((Action)delegate { if (g != gen) return; fieldOk = false; fieldGen = g; undo.Clear(); if (buf.Length > 0) { buf.Clear(); buf.Append(' '); } }); }

    // Passwortfeld? Adressleiste? Steht vor dem Cursor schon ein Satzanfang?
    void ProbeField(int g, string typed, int versuch = 0)
    {
        Task.Run(() =>
        {
            Thread.Sleep(versuch > 0 ? 250 * versuch : 40); bool ok = !SecretWindow(FocusNow()); string davor = null; int wert = -1; string art = "keins"; var uhr = Stopwatch.StartNew();
            try
            {
                var el = AutomationElement.FocusedElement;
                if (el != null)
                {
                    var c = el.Current; string cn = c.ClassName ?? "", id = c.AutomationId ?? ""; art = c.ControlType.ProgrammaticName + "/" + c.FrameworkId;
                    if (Secret(el) || cn.Contains("Omnibox") || id == "urlbar-input") ok = false;
                    object tp;
                    if (ok && el.TryGetCurrentPattern(TextPattern.Pattern, out tp))
                    {
                        var sel = ((TextPattern)tp).GetSelection();
                        if (sel.Length > 0)
                        {
                            var r = sel[0].Clone(); r.MoveEndpointByRange(TextPatternRangeEndpoint.End, sel[0], TextPatternRangeEndpoint.Start);
                            r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -300);
                            // Browser lesen sonst ueber den Feldanfang hinaus in die Seite davor
                            var feld = ((TextPattern)tp).DocumentRange; if (r.CompareEndpoints(TextPatternRangeEndpoint.Start, feld, TextPatternRangeEndpoint.Start) < 0) r.MoveEndpointByRange(TextPatternRangeEndpoint.Start, feld, TextPatternRangeEndpoint.Start);
                            davor = r.GetText(400).Replace("\uFFFC", "").Replace("\u200B", "").Replace("\uFEFF", "");
                            object vp; if (c.ControlType == ControlType.Edit && el.TryGetCurrentPattern(ValuePattern.Pattern, out vp)) { wert = (((ValuePattern)vp).Current.Value ?? "").Length; if (wert > 0 && wert < davor.Length) davor = davor.Substring(davor.Length - wert); }
                            art += " vor=" + davor.Length + " wert=" + wert;
                        }
                    }
                }
            }
            catch (Exception e) { art += " Fehler " + e.GetType().Name; }
            Diag("Feldabfrage " + versuch + ": " + art + " ok=" + ok + " text=" + (davor != null) + " " + uhr.ElapsedMilliseconds + "ms");
            BeginInvoke((Action)delegate { if (g != gen) return; if (fieldGen == g && !fieldOk) return; if (!ok) { Lock(g); return; } if (davor != null || versuch >= 2) { fieldOk = true; fieldGen = g; } if (davor == null) { if (versuch < 4 && ok) ProbeField(g, typed, versuch + 1); return; }   // Browser schaltet die Textabfrage erst nach der ersten Anfrage ein
                // inzwischen Getipptes abziehen, uebrig bleibt der Text vor dem Satz
                string t = davor, b = buf.ToString(); for (int k = Math.Min(b.Length, t.Length); k > 0; k--) if (t.EndsWith(b.Substring(0, k))) { t = t.Substring(0, t.Length - k); break; }
                if ((t == "" || t.EndsWith("\n") || t.EndsWith("\r")) && (gemerkt == null || wert >= 0 && wert <= davor.Length + 1)) { voll = true; gemerkt = null; }
                t = t.TrimEnd(' ', '\u00A0'); atStart = atStart || t == "" || ".!?\n\r".IndexOf(t[t.Length - 1]) >= 0; });
        });
    }

    IntPtr KbHook(int n, IntPtr w, IntPtr l)
    {
        if (n >= 0)
        {
            var k = (Native.KB)Marshal.PtrToStructure(l, typeof(Native.KB)); int m = (int)w;
            bool down = m == 0x100 || m == 0x104;
            try { if (k.extra != Native.OWN) { if (OnKey(k, down)) return new IntPtr(1); lastKey.Restart(); } } catch { Reset(false); }
        }
        return Native.CallNextHookEx(kbHook, n, w, l);
    }

    bool OnKey(Native.KB k, bool down)
    {
        bool injected = (k.flags & 0x10) != 0 && !(test && k.extra == Native.TEST), replay = k.extra == Native.REPLAY;
        if ((holding || sending) && !replay)
        {   // Enter wartet auf die Pruefung: alles Weitere kurz zurueckhalten, Reihenfolge bleibt
            uint f = ((k.flags & 1) != 0 ? 1u : 0) | (down ? 0u : 2u);
            if (k.vk == 0xE7) f = 4u | (down ? 0u : 2u);
            queued.Add(Native.Key((ushort)(k.vk == 0xE7 ? 0 : k.vk), (ushort)k.scan, f, injected ? IntPtr.Zero : Native.REPLAY)); return true;
        }
        uint vk = k.vk;
        switch (vk)
        {
            case 0xA0: case 0xA1: case 0x10: shift = down; return false;
            case 0xA2: case 0xA3: case 0x11: ctrl = down; return false;
            case 0xA4: case 0x12: alt = down; return false;
            case 0xA5: ralt = down; return false;
            case 0x5B: case 0x5C: win = down; return false;
            case 0x14: case 0x90: case 0x91: return false;
        }
        if (!down) return false;
        // Diktierprogramme schlucken das Loslassen von Strg oder Win: haengende Merker loesen
        if (win && Native.GetAsyncKeyState(0x5B) >= 0 && Native.GetAsyncKeyState(0x5C) >= 0) win = false;
        if (ctrl && Native.GetAsyncKeyState(0x11) >= 0) ctrl = false; if (alt && Native.GetAsyncKeyState(0xA4) >= 0) alt = false; if (ralt && Native.GetAsyncKeyState(0xA5) >= 0) ralt = false;
        if (injected && !replay) { Diag("fremde Taste"); Reset(false); gemerkt = null; return false; }                 // Diktat, Einfuegehilfen
        if (ctrl && (alt || ralt) && !win && vk == 'K') { BeginInvoke((Action)Toggle); return true; }
        if (ctrl && (alt || ralt) && !win && vk == 'Z') { if (undo.Count > 0 || enterOld != null) wantUndo = true; return true; }
        enterOld = null;
        if (!enabled || !eng.Ready) return false;

        var fg = Native.GetForegroundWindow(); uint pid, tid = Native.GetWindowThreadProcessId(fg, out pid);
        var gi = new Native.GUITHREADINFO(); gi.cb = Marshal.SizeOf(gi); Native.GetGUIThreadInfo(tid, ref gi);
        var focus = gi.focus != IntPtr.Zero ? gi.focus : fg;
        if (focus != seenFocus || clicks != seenClicks) { Diag("Feldwechsel fokus=" + (focus != seenFocus) + " klick=" + (clicks != seenClicks) + " eigenesFenster=" + (gi.focus != IntPtr.Zero)); Merken(); seenFocus = focus; seenClicks = clicks; Reset(false); }
        if (Excluded(fg)) { Diag("ausgenommen"); buf.Clear(); return false; }

        bool altgr = ralt || (ctrl && alt);
        if (win || ((ctrl || alt) && !altgr)) { Merken(); Reset(false); if (vk == 'V') gemerkt = null; return false; }
        if (vk == 0x08) { if (dead != '\0') dead = '\0'; else if (buf.Length > 0) { buf.Length--; if (buf.Length == 0) { var m = voll ? null : gemerkt; Reset(atStart); gemerkt = m; } } else Reset(false); return false; }
        if (vk == 0x0D)
        {
            Diag("Enter feld=" + (fieldGen == gen) + " ok=" + fieldOk + " leer=" + (buf.Length == 0));
            bool ganz = voll, davor = !voll && gemerkt != null && gemerktFokus == seenFocus; string alt0 = gemerkt;
            if (fieldGen == gen && !fieldOk || !davor && (buf.Length == 0 || fieldGen != gen)) { Reset(true); return false; }
            int p = 0; string sen = buf.ToString();
            if (!davor && Regex.Matches(sen, @"\p{L}+").Count < 2) { Reset(true); return false; }
            holding = true; enterShift = shift; hold.Restart(); int g = gen; bool st = atStart;
            Task.Run(() =>
            {
                string r = sen; var ru = new List<string>(); Thread.Sleep(davor ? 60 : 15); bool fertig = false, geholtJetzt = false; int rechts = 0;
                try
                {
                    if (Safe(g))
                    {
                        if (!ganz)
                        {   // Cursor mitten im Text: nur das Bruchstueck ist bekannt, also nichts daran aendern
                            bool mitte; string ganze; int danach; string z = Zeile(out mitte, out ganze, out danach); if (davor && Passt(z, sen, alt0)) { sen = r = z; st = true; geholtJetzt = true; }
                            else if (davor && ganze != null && !enterShift && (test || chats.Contains(lastExe)))
                            {
                                int p1 = ganze.Length - danach - sen.Length;
                                if (p1 >= 0 && ganze.Substring(p1, sen.Length) == sen && Passt(ganze.Remove(p1, sen.Length), "", alt0)) { sen = r = ganze; st = true; geholtJetzt = true; mitte = false; rechts = danach; }
                            }
                            Diag("Enter: Text davor geholt=" + geholtJetzt + " mitte=" + mitte + " " + lesung); if (mitte || sen == "") throw new OperationCanceledException();
                        }
                        var v = vorab; if (v != null && v.Text == sen && v.St == st && v.T.Wait(2400) && v.Res != null) { r = v.Res; ru = v.Ru; fertig = true; }
                        int rest = 2700 - (int)hold.ElapsedMilliseconds; if (!fertig && rest > 100) r = eng.FixParagraph(sen, st, rest, ru);
                    }
                }
                catch { } Diag("Absatz geprueft vorab=" + fertig + " laenge=" + sen.Length + " geaendert=" + (r != sen) + " " + hold.ElapsedMilliseconds + "ms");
                BeginInvoke((Action)delegate { if (!holding || g != gen) return; if (geholtJetzt) Aufnehmen(sen); bool neuer = r != sen && ClickFree();
                    if (neuer && rechts > 0) { var l = new List<Native.INPUT>(); for (int i = 0; i < rechts; i++) { l.Add(Native.Key(0x27, 0x4D, 1, Native.OWN)); l.Add(Native.Key(0x27, 0x4D, 3, Native.OWN)); } SendGuarded(l); } if (neuer) Replace(p, sen, r, null, ru); Release(); if (neuer) { enterOld = sen; enterNew = r; } });
            });
            return true;
        }
        if (vk == 0x1B || vk == 0x09 || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E) { Merken(); Reset(false); if (vk == 0x2D) gemerkt = null; return false; }
        if (vk >= 0x70 && vk <= 0x87) return false;

        string ch = Translate(vk, k.scan, tid, altgr); if (ch == null) return false;
        if (fieldGen == gen && !fieldOk && buf.Length > 0) { buf.Clear(); buf.Append(' '); return false; }   // geheimes Feld: nichts merken
        if (buf.Length == 0) { fieldGen = -1; ProbeField(gen, ch); }
        buf.Append(ch); if (buf.Length > 4000) Reset(false);
        if (ch == " ") { Diag("Leertaste start=" + atStart); OnSpace(); }
        return false;
    }

    string Translate(uint vk, uint scan, uint tid, bool altgr)
    {
        var st = new byte[256]; if (shift) st[0x10] = 0x80; if (altgr) { st[0x11] = 0x80; st[0x12] = 0x80; } if ((Native.GetKeyState(0x14) & 1) != 0) st[0x14] = 1; st[0x90] = 1;
        var sb = new StringBuilder(8); int r = Native.ToUnicodeEx(vk, scan, st, sb, 8, 4, Native.GetKeyboardLayout(tid));
        if (r < 0) { dead = sb.Length > 0 ? sb[0] : '\0'; return null; }
        if (r == 0) return null;
        string s = sb.ToString(0, Math.Min(r, sb.Length)); if (s.Length == 0 || char.IsControl(s[0])) return null;
        if (dead != '\0')
        {
            char dd = dead; dead = '\0'; if (s == " ") return dd.ToString();
            string comb = dd == '´' ? "\u0301" : dd == '`' ? "\u0300" : dd == '^' ? "\u0302" : dd == '¨' ? "\u0308" : null;
            if (comb != null) { var c = (s + comb).Normalize(NormalizationForm.FormC); if (c.Length == 1) return c; }
            return dd + s;
        }
        return s;
    }

    static readonly Regex Abbr = new Regex(@"(^|\s)(\d+|\p{L}|z\.\s?B|d\.\s?h|u\.\s?a|o\.\s?ä|z\.\s?T|bzw|usw|etc|ca|evtl|ggf|vgl|Nr|Str|Dr|Prof|Hr|Fr|Mr|Mrs|Ms|e\.g|i\.e|inkl|zzgl|max|min|Abs|Tel)\.$", RegexOptions.IgnoreCase);
    static bool SentenceEnd(string t) { return Regex.IsMatch(t, @"[.!?][""“”')]*$") && !Regex.IsMatch(t, @"\.\.$") && !Abbr.IsMatch(t); }
    // Anfang des letzten Satzes; skipLast: Satzzeichen ganz am Ende gehoert noch dazu
    static int SentenceStart(string t, bool skipLast)
    {
        int end = t.TrimEnd().Length;
        for (int i = end - 1; i > 0; i--) if (t[i] == ' ' && SentenceEnd(t.Substring(0, i))) { while (i < t.Length && t[i] == ' ') i++; return i; }
        return 0;
    }
    static IntPtr FocusNow()
    {
        var fg = Native.GetForegroundWindow(); uint pid, tid = Native.GetWindowThreadProcessId(fg, out pid);
        var gi = new Native.GUITHREADINFO(); gi.cb = Marshal.SizeOf(gi); Native.GetGUIThreadInfo(tid, ref gi);
        return gi.focus != IntPtr.Zero ? gi.focus : fg;
    }
    public static List<string> Split(string t)
    {
        var l = new List<string>(); int a = 0;
        for (int i = 1; i < t.Length; i++) if (t[i] == ' ' && t[i - 1] != ' ' && SentenceEnd(t.Substring(a, i - a))) { while (i < t.Length && t[i] == ' ') i++; l.Add(t.Substring(a, i - a)); a = i; }
        if (a < t.Length) l.Add(t.Substring(a)); return l;
    }
    bool ClickFree() { return clicks == seenClicks && FocusNow() == seenFocus && !ctrl && !alt && !ralt && !win; }

    void OnSpace()
    {
        string all = buf.ToString(); string t = all.Substring(0, all.Length - 1); if (t == "" || t.EndsWith(" ")) return;
        int g = gen;
        if (SentenceEnd(t)) { RunSentence(g, t, 0); return; }
        int ws = t.LastIndexOf(' ') + 1; string tok = t.Substring(ws);
        var m = Regex.Match(tok, @"^([(„""“'‚]*)(.*?)([,;:)""“”'‘]*)$"); string word = m.Groups[2].Value; int pos = ws + m.Groups[1].Length;
        int cs = SentenceStart(t, false); string ctx = t.Substring(cs);
        if (word == "" || (ws == 0 && !atStart && fieldGen == g && char.IsLower(word[0]) && word.Length < 4)) return; // evtl. Rest eines Wortes
        Task.Run(() =>
        {
            string r = null; if (!Safe(g)) return;
            var pm = Regex.Match(t.Substring(cs), @"(?:^|\s)(\p{L}+) (\p{L}+)$");
            if (pm.Success) try
                {
                    string pr = eng.FixPair(pm.Groups[1].Value, pm.Groups[2].Value, 1500), po = pm.Groups[1].Value + " " + pm.Groups[2].Value;
                    if (pr != null) { BeginInvoke((Action)delegate { TryApply(g, cs + pm.Groups[1].Index, po, pr, null, new List<string>(), 0); }); return; }
                }
                catch { }
            try { r = eng.FixWord(word, ctx, false, 1500); } catch { }
            if (r == null || r == word) return;
            BeginInvoke((Action)delegate { TryApply(g, pos, word, r, word, null, 0); });
        });
    }
    void RunSentence(int g, string t, int attempt)
    {
        int p = SentenceStart(t, true); string sen = t.Substring(p); if (Regex.Matches(sen, @"\p{L}+").Count < 2) return;
        Task.Run(() =>
        {
            for (int i = 0; i < 20 && fieldGen != g && gen == g; i++) Thread.Sleep(25); if (!Safe(g)) return;
            bool st = p > 0 || atStart; var ru = new List<string>(); string r = sen; var uhr = Stopwatch.StartNew(); try { r = eng.FixSentence(sen, st, 2500, ru); } catch { } Diag("Satz geprueft laenge=" + sen.Length + " geaendert=" + (r != sen) + " " + uhr.ElapsedMilliseconds + "ms");
            if (r == sen) return;
            BeginInvoke((Action)delegate
            {
                if (g != gen || holding) return;
                if (buf.Length < t.Length || buf.ToString(p, Math.Min(sen.Length, buf.Length - p)) != sen)
                {   // inzwischen wurde ein Wort ersetzt: einmal mit neuem Stand pruefen
                    string b = buf.ToString(); int q = b.Length; while (q > 0 && !(b[q - 1] == ' ' && SentenceEnd(b.Substring(0, q - 1)))) q--;
                    if (attempt < 2 && q > 1) RunSentence(g, b.Substring(0, q - 1), attempt + 1); return;
                }
                TryApply(g, p, sen, r, null, ru, 0);
            });
        });
    }
    void TryApply(int g, int pos, string old, string neu, string word, List<string> rules, int tries)
    {
        if (g != gen || holding || !enabled) return;
        if (fieldGen != g || sending || lastKey.ElapsedMilliseconds < 14 || ctrl || alt || ralt || win)
        {   // Feld noch nicht geprueft oder Taste gehalten: kurz warten
            if (tries > 200) { Diag("aufgegeben feld=" + (fieldGen == g) + " senden=" + sending + " tasten=" + (ctrl || alt || ralt || win)); return; } var tm = new System.Windows.Forms.Timer { Interval = 15 };
            tm.Tick += delegate { tm.Dispose(); TryApply(g, pos, old, neu, word, rules, tries + 1); }; tm.Start(); return;
        }
        Diag("Korrektur bereit ok=" + fieldOk + " frei=" + ClickFree() + " passt=" + (pos + old.Length <= buf.Length && buf.ToString(pos, old.Length) == old));
        if (!fieldOk || !ClickFree() || pos + old.Length > buf.Length || buf.ToString(pos, old.Length) != old) return;
        Replace(pos, old, neu, word, rules);
    }
    // Loescht bis zur ersten Aenderung zurueck und tippt den Rest neu
    void Replace(int pos, string old, string neu, string word, List<string> rules)
    {
        string cur = buf.ToString(), res = cur.Substring(0, pos) + neu + cur.Substring(pos + old.Length);
        int c = 0; while (c < cur.Length && c < res.Length && cur[c] == res[c]) c++;
        if (c > 0 && char.IsHighSurrogate(cur[c - 1])) c--;
        int back = 0; for (int i = c; i < cur.Length; i++) if (!char.IsLowSurrogate(cur[i])) back++;
        var l = new List<Native.INPUT>();
        if (shift) l.Add(Native.Key(0xA0, 0x2A, 2, Native.OWN));
        for (int i = 0; i < back; i++) { l.Add(Native.Key(8, 0x0E, 0, Native.OWN)); l.Add(Native.Key(8, 0x0E, 2, Native.OWN)); }
        foreach (char ch in res.Substring(c)) { l.Add(Native.Key(0, ch, 4, Native.OWN)); l.Add(Native.Key(0, ch, 6, Native.OWN)); }
        if (shift) l.Add(Native.Key(0xA0, 0x2A, 0, Native.OWN));
        buf.Clear(); buf.Append(res); SendGuarded(l); Diag("gesendet, geloescht " + back + " getippt " + (res.Length - c)); Kontrolle();
        if (word != null || rules != null) { undo.Add(new Undo { Pos = pos, Old = old, New = neu, Word = word, Rules = rules }); if (undo.Count > 20) undo.RemoveAt(0); }
    }
    // Nur mit Diagnose: steht nach der Korrektur wirklich alles da? Schreibt nur Laengen, nie Text
    void Kontrolle()
    {
        if (!diag) return; int g = gen; var tm = new System.Windows.Forms.Timer { Interval = 700 };
        tm.Tick += delegate
        {
            tm.Dispose(); if (g != gen) { Diag("Kontrolle entfaellt, Feld neu"); return; } string soll = buf.ToString();
            Task.Run(() =>
            {
                try
                {
                    var tp = (TextPattern)AutomationElement.FocusedElement.GetCurrentPattern(TextPattern.Pattern); var sel = tp.GetSelection()[0]; var r = sel.Clone();
                    r.MoveEndpointByRange(TextPatternRangeEndpoint.End, sel, TextPatternRangeEndpoint.Start); r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -300);
                    Func<string, string> glatt = x => Regex.Replace(x, @"[\s\u00A0\u200B\uFEFF\uFFFC]+", ""); string a = glatt(r.GetText(400)), b = glatt(soll); int k = Math.Min(a.Length, b.Length), i = 0;
                    while (i < k && a[a.Length - 1 - i] == b[b.Length - 1 - i]) i++;
                    Diag("Kontrolle gleich=" + i + " von " + k + " feld=" + a.Length + " soll=" + b.Length);
                }
                catch (Exception e) { Diag("Kontrolle Fehler " + e.GetType().Name); }
            });
        }; tm.Start();
    }
    void DoUndo()
    {
        if (undo.Count == 0 || clicks != seenClicks || FocusNow() != seenFocus) return; var u = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1);
        if (u.Pos + u.New.Length > buf.Length || buf.ToString(u.Pos, u.New.Length) != u.New) return;
        Replace(u.Pos, u.New, u.Old, null, null);
        vorab = null; if (u.Word != null) eng.LearnWord(u.Word); else if (u.Rules != null) { eng.Leave(u.Old); foreach (var r in u.Rules) if (!r.StartsWith("EIGENE_")) eng.DisableRule(r); }
    }
    // Absatzkorrektur nach Enter zuruecknehmen: nur wenn der Text nachweislich noch vor dem Cursor steht (nicht im abgeschickten Chat)
    void UndoEnter()
    {
        string old = enterOld, neu = enterNew; enterOld = null; if (clicks != seenClicks || FocusNow() != seenFocus) return; var foc = seenFocus; int g = gen;
        Task.Run(() =>
        {
            bool da = false;
            try
            {
                var el = AutomationElement.FocusedElement; var tp = (TextPattern)el.GetCurrentPattern(TextPattern.Pattern); var r = tp.GetSelection()[0].Clone();
                r.MoveEndpointByRange(TextPatternRangeEndpoint.End, tp.GetSelection()[0], TextPatternRangeEndpoint.Start); r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -40);
                Func<string, string> glatt = x => Regex.Replace(x, @"[\s\u00A0\u200B\uFEFF\uFFFC]+", ""); string a = glatt(r.GetText(80)), b = glatt(neu); b = b.Substring(Math.Max(0, b.Length - 15)); da = b.Length > 3 && a.EndsWith(b);
            }
            catch { }
            if (da) BeginInvoke((Action)delegate
            {
                if (g != gen || buf.Length > 0 || sending || FocusNow() != foc || clicks != seenClicks) return;
                eng.Leave(old); vorab = null; var l = new List<Native.INPUT> { Native.Key(8, 0x0E, 0, Native.OWN), Native.Key(8, 0x0E, 2, Native.OWN) }; SendGuarded(l);
                fieldGen = gen; fieldOk = true; buf.Append(neu); Replace(0, neu, old, null, null);
            });
        });
    }
    void Release()
    {
        holding = false; var l = new List<Native.INPUT>(); bool sh = enterShift;
        if (FocusNow() != seenFocus) { queued.Clear(); Reset(false); return; }   // Fenster gewechselt: Enter nie woanders ausloesen
        if (sh && !shift) l.Add(Native.Key(0xA0, 0x2A, 0, Native.OWN));
        l.Add(Native.Key(0x0D, 0x1C, 0, Native.OWN)); l.Add(Native.Key(0x0D, 0x1C, 2, Native.OWN));
        if (sh && !shift) l.Add(Native.Key(0xA0, 0x2A, 2, Native.OWN));
        Reset(true); SendGuarded(l);
    }
    // Gesendet wird auf einem anderen Thread, damit der Tastatur-Hook sofort antwortet (sonst haengt Windows ihn ab).
    // Echte Tasten werden solange zurueckgehalten und danach in Reihenfolge nachgereicht.
    readonly Queue<List<Native.INPUT>> outq = new Queue<List<Native.INPUT>>();
    void SendGuarded(List<Native.INPUT> l) { outq.Enqueue(l); if (!sending) { sending = true; Pump(); } }
    void Pump()
    {
        List<Native.INPUT> l;
        if (outq.Count > 0) l = outq.Dequeue();
        else if (!holding && queued.Count > 0)
        {   // hoechstens bis zum naechsten Enter, das evtl. wieder auf die Pruefung wartet
            int n = queued.FindIndex(x => x.u.ki.vk == 0x0D && (x.u.ki.flags & 2) == 0) + 1; if (n == 0) n = queued.Count;
            l = queued.GetRange(0, n); queued.RemoveRange(0, n);
        }
        else { sending = false; lastKey.Restart(); return; }
        Task.Run(() => { try { var uhr = Stopwatch.StartNew(); int rest = Native.Send(l); Diag("Tasten " + l.Count + " in " + uhr.ElapsedMilliseconds + "ms, nicht angenommen " + rest); } finally { BeginInvoke((Action)Pump); } });
    }

    // ------------------------------------------------------------ Start und Tests
    [STAThread]
    static void Main(string[] a)
    {
        string d = AppDomain.CurrentDomain.BaseDirectory; bool typing = a.Contains("--tipptest");
        if (a.Contains("--satztest")) { SentenceTest(d, a[1], a[2]); return; }
        bool first; using (var mx = new Mutex(true, "Local\\Autokorrektur", out first))
        {
            if (!first) return;
            Application.EnableVisualStyles(); var app = new App(d, typing);
            if (typing) { if (a.Length > 3) BrowserTest(app, a[1], a[2], a[3]); else TypeTest(app, a[1], a[2]); }
            Application.Run(); app.tray.Visible = false; app.eng.Stop();
        }
    }
    static void SentenceTest(string d, string fin, string fout)
    {   // braucht laufenden Pruefdienst; Eingabe: getippt => erwartet
        var e = new Engine(d); e.WarmUp(); var o = new StringBuilder(); int ok = 0, n = 0;
        foreach (var line in File.ReadAllLines(fin, Encoding.UTF8).Where(x => x.Contains("=>")))
        {
            var p = line.Split(new[] { "=>" }, StringSplitOptions.None); string s = p[0].Trim(), want = p[1].Trim(); var sw = Stopwatch.StartNew();
            var parts = s.Split(' ');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var m = Regex.Match(parts[i], @"^(.*?)([,;:]*)$"); var r = e.FixWord(m.Groups[1].Value, string.Join(" ", parts.Take(i + 1)), false, 5000);
                string pr = i > 0 ? e.FixPair(parts[i - 1], parts[i], 5000) : null; if (pr != null) { parts[i - 1] = pr.Split(' ')[0]; parts[i] = pr.Split(' ')[1]; continue; }
                if (r != null) parts[i] = r + m.Groups[2].Value;
            }
            long tw = sw.ElapsedMilliseconds; sw.Restart(); var ru = new List<string>(); string got = e.FixParagraph(string.Join(" ", parts), true, 5000, ru);
            n++; if (got == want) ok++; o.AppendLine((got == want ? "OK   " : "FALSCH ") + "[" + tw + "/" + sw.ElapsedMilliseconds + "ms] " + s + "\r\n       -> " + got + (got == want ? "" : "\r\n    soll: " + want + "   {" + string.Join(", ", ru) + "}"));
        }
        o.AppendLine(ok + " von " + n); File.WriteAllText(fout, o.ToString(), Encoding.UTF8);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    static string Title(IntPtr h) { var sb = new StringBuilder(4000); GetWindowText(h, sb, 4000); return sb.ToString(); }
    [StructLayout(LayoutKind.Sequential)] struct Eck { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct Punkt { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Eck r);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Punkt p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, IntPtr e);
    static void Klick(IntPtr h)
    {   // echter Klick ins leere Ende des Testfelds, Mauszeiger danach zurueck
        Eck r; Punkt p; GetWindowRect(h, out r); GetCursorPos(out p); SetCursorPos(r.L + (r.R - r.L) * 8 / 10, r.T + (r.B - r.T) * 55 / 100); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); Thread.Sleep(60); SetCursorPos(p.X, p.Y);
    }
    static void BrowserTest(App app, string fin, string fout, string page)
    {   // tippt in ein eigenes Edge-Fenster; die Testseite meldet ihren Inhalt im Fenstertitel. Bricht bei Fokusverlust sofort ab.
        new Thread(() =>
        {
            var o = new StringBuilder(); var rnd = new Random(11); while (!app.IsReady) Thread.Sleep(100);
            var q = page.Split('|'); Process.Start(q[0], "--app=\"" + q[1] + "\" --user-data-dir=\"" + q[2] + "\" --guest --no-first-run --window-size=800,460");
            IntPtr h = IntPtr.Zero; for (int i = 0; i < 100 && h == IntPtr.Zero; i++) { Thread.Sleep(100); foreach (var p in Process.GetProcessesByName("msedge")) { try { if (p.MainWindowTitle.StartsWith("AKT|")) h = p.MainWindowHandle; } catch { } } }
            if (h != IntPtr.Zero) { uint p0, me = GetCurrentThreadId(), ft = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out p0); AttachThreadInput(me, ft, true); SetForegroundWindow(h); AttachThreadInput(me, ft, false); }
            Thread.Sleep(5000); int ck = app.clicks; bool stop = h == IntPtr.Zero; Func<bool> ok = () => Native.GetForegroundWindow() == h && app.clicks == ck;
            if (stop) o.AppendLine("Testfenster nicht gefunden");
            foreach (var line in stop ? new string[0] : File.ReadAllLines(fin, Encoding.UTF8))
            {
                var p = line.Split(new[] { "=>" }, StringSplitOptions.None); string txt = p[0].Trim(' '), want = p[1].Trim(); bool un = txt.EndsWith("<undo>"); txt = txt.Replace("<undo>", ""); bool chat = txt.StartsWith("CHAT:"); if (chat) txt = txt.Substring(5);
                if (!ok()) { stop = true; break; } Vk((ushort)(chat ? 0x77 : 0x78), false); Thread.Sleep(200); app.Invoke((Action)delegate { app.Reset(false); });
                foreach (char c in txt) { if (!ok()) { stop = true; break; } if (c == '¶') Vk(0x0D, false); else if (c == '§') { Thread.Sleep(400); if (!ok()) { stop = true; break; } Klick(h); Thread.Sleep(400); ck = app.clicks; } else if (c == '←') { for (int i = 0; i < 4; i++) { Vk(0x25, false); Thread.Sleep(40); } Vk(0x23, false); Thread.Sleep(150); } else if (c == '↑') { Vk(0x24, false); Thread.Sleep(150); } else Press(c); Thread.Sleep(rnd.Next(12, 70)); }
                if (stop) break; Thread.Sleep(1500); if (!ok()) { stop = true; break; } Vk(0x0D, false);
                string got = null, prev; Thread.Sleep(1200); if (un && ok()) { Combo(); Thread.Sleep(1200); } do { prev = got; Thread.Sleep(300); got = Title(h); } while (got != prev);
                got = Regex.Replace(got.Substring(Math.Min(4, got.Length)), "¶+", "¶").Trim(); got = Regex.Replace(got, @" - \[[^\]]*\]$", "").Trim(); if (got.EndsWith("¶")) got = got.TrimEnd('¶');
                o.AppendLine((got == want ? "OK   " : "FALSCH ") + txt + "\r\n    -> " + got + (got == want ? "" : "\r\n  soll: " + want));
            }
            if (stop) o.AppendLine("ABGEBROCHEN: Fokus gewechselt oder geklickt");
            else if (ok()) Native.Send(new List<Native.INPUT> { Native.Key(0xA4, 0x38, 0, Native.OWN), Native.Key(0x73, 0x3E, 0, Native.OWN), Native.Key(0x73, 0x3E, 2, Native.OWN), Native.Key(0xA4, 0x38, 2, Native.OWN) });
            File.WriteAllText(fout, o.ToString(), Encoding.UTF8); app.BeginInvoke((Action)app.Quit);
        }) { IsBackground = true }.Start();
    }
    static void TypeTest(App app, string fin, string fout)
    {   // tippt echte Tastendruecke in ein eigenes Testfenster
        Form f = null; TextBox pw = null, tb = null; var up = new ManualResetEvent(false);
        var ui = new Thread(() => {
        f = new Form { Text = "Autokorrektur-Test (schliesst sich selbst)", Width = 760, Height = 300, TopMost = true, StartPosition = FormStartPosition.CenterScreen };
        pw = new TextBox { Dock = DockStyle.Bottom, UseSystemPasswordChar = true };
        tb = new TextBox { Multiline = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 13) }; f.Controls.Add(tb); f.Controls.Add(pw); f.Shown += delegate { up.Set(); }; Application.Run(f); }); ui.SetApartmentState(ApartmentState.STA); ui.IsBackground = true; ui.Start(); up.WaitOne();
        var rnd = new Random(7); var lines = File.ReadAllLines(fin, Encoding.UTF8); var o = new StringBuilder();
        new Thread(() =>
        {
            while (!app.IsReady) Thread.Sleep(100);
            for (int cd = 5; cd > 0; cd--) { f.Invoke((Action)delegate { f.Text = "Autokorrektur-Test startet in " + cd + " s - bitte nicht tippen oder klicken"; }); Thread.Sleep(1000); }
            foreach (var line in lines)
            {
                var p = line.Split(new[] { "=>" }, StringSplitOptions.None); string txt = p[0].Trim(' '), want = p[1].Trim(); bool secret = txt.StartsWith("PW:"), un = txt.EndsWith("<undo>"); if (secret) txt = txt.Substring(3); txt = txt.Replace("<undo>", "").Replace("_", " ");
                bool focus = false; f.Invoke((Action)delegate { if (Native.GetForegroundWindow() != f.Handle) { uint p0, me = GetCurrentThreadId(), ft = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out p0); AttachThreadInput(me, ft, true); SetForegroundWindow(f.Handle); AttachThreadInput(me, ft, false); } });
                Thread.Sleep(150); f.Invoke((Action)delegate { f.Activate(); if (secret) { pw.Clear(); pw.Focus(); } else { tb.Clear(); tb.Focus(); } focus = Native.GetForegroundWindow() == f.Handle; }); app.Invoke((Action)delegate { app.Reset(false); }); Thread.Sleep(100);
                if (!focus) { o.AppendLine("UEBERSPRUNGEN (kein Fokus) " + txt); continue; }
                string lost = ""; int ck = app.clicks; IntPtr want0 = IntPtr.Zero; int kd = 0, tc = 0; KeyPressEventHandler h1 = delegate { kd++; }; EventHandler h2 = delegate { tc++; };
                f.Invoke((Action)delegate { want0 = secret ? pw.Handle : tb.Handle; tb.KeyPress += h1; tb.TextChanged += h2; });
                foreach (char c in txt) { if (FocusNow() != want0 || app.clicks != ck) { lost = "abbruch"; break; } Press(c); Thread.Sleep(rnd.Next(12, 70)); }
                Thread.Sleep(900);
                if (lost == "" && (FocusNow() != want0 || app.clicks != ck)) lost = "abbruch";
                if (lost != "") { o.AppendLine("ABGEBROCHEN: Fokus oder Mausklick bei: " + txt); break; }
                if (un) { Combo(); Thread.Sleep(500); }
                if (!un && !txt.EndsWith(" ") && FocusNow() == want0) { Vk(0x0D, false); Thread.Sleep(900); }
                string got = null, prev; do { prev = got; Thread.Sleep(250); f.Invoke((Action)delegate { got = secret ? pw.Text : tb.Text; }); } while (got != prev); got = got.Replace("\r\n", "¶").Trim();
                o.AppendLine((got == want ? "OK   " : "FALSCH ") + txt + " -> " + got + (got == want ? "" : "   soll: " + want) + "   [Zeichen " + kd + ", Aenderungen " + tc + ", Laenge " + txt.Length + "]" + (app.clicks != ck ? "   [Mausklick]" : "") + (app.queued.Count > 0 ? "   [Tasten haengen: " + app.queued.Count + "]" : ""));
            }
            File.WriteAllText(fout, o.ToString(), Encoding.UTF8); app.BeginInvoke((Action)app.Quit);
        }) { IsBackground = true }.Start();
    }
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern short VkKeyScanEx(char c, IntPtr hkl);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
    static void Vk(ushort vk, bool sh)
    {
        var l = new List<Native.INPUT>(); ushort sc = (ushort)MapVirtualKey(vk, 0); if (sh) l.Add(Native.Key(0xA0, 0x2A, 0, Native.TEST));
        l.Add(Native.Key(vk, sc, 0, Native.TEST)); l.Add(Native.Key(vk, sc, 2, Native.TEST)); if (sh) l.Add(Native.Key(0xA0, 0x2A, 2, Native.TEST)); Native.Send(l);
    }
    static void Press(char c) { uint pid; short v = VkKeyScanEx(c, Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid))); Vk((ushort)(v & 0xFF), (v & 0x100) != 0); }
    static void Combo()
    {
        var l = new List<Native.INPUT> { Native.Key(0xA2, 0x1D, 0, Native.TEST), Native.Key(0xA4, 0x38, 0, Native.TEST), Native.Key((ushort)'Z', 0x15, 0, Native.TEST), Native.Key((ushort)'Z', 0x15, 2, Native.TEST), Native.Key(0xA4, 0x38, 2, Native.TEST), Native.Key(0xA2, 0x1D, 2, Native.TEST) }; Native.Send(l);
    }
}
