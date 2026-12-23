// SwitchCount.cs - a live count of how often they jump between realms: kinds of things, not tabs. Coding is one realm
// (the editor, the terminal, Claude Code, the localhost or tailscale site they're building, MDN, Stack Overflow,
// GitHub, dev dashboards), studying is one realm per subject when the title or site gives it away (science across
// Khan Academy, Quizlet, a Google Doc and Classroom is all "school:science"), and video, social, games and chat are a
// realm each. Moving around inside a realm counts zero. AI chats, search and new tabs, music, files, Bestie's own
// windows and their local/tailscale pages have no realm of their own: they're part of whatever they were doing. A
// video that teaches belongs to its subject (a python tutorial is coding). A move only counts once they've stayed in
// the new realm PeekSeconds: a glance at Discord and straight back is nothing. Which monitor it's on doesn't matter (a
// video up on the second screen that they click into and stay with is a jump to video; the old "already on another
// monitor" pass existed for editor-plus-preview hopping, which realms now cover).
//
// Fed by Behavior's 2-second look. Nothing is counted while they're away, and coming back isn't a switch. The day runs
// 4 am to 4 am, like the behavior log; today's count and the last hour of switch times live in .state\switches.json so
// a restart doesn't zero it. The same RealmTracker replays the behavior log (Replay), so my_patterns, the day line and
// the pattern miner report the same kind of number as the widget. When they jump WarnCount+ times in WarnWindowMinutes
// Bestie says so, once, then not again for 15 minutes (switchable off from the menu; never in quiet time or a break).
// It only talks: nothing is blocked or closed. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Bestie
{
    /// <summary>Where they are (the committed realm) and whether a move elsewhere has lasted long enough to count.
    /// Shared by the live count and the log replay so the two always agree.</summary>
    internal sealed class RealmTracker
    {
        public string Realm;            // the realm they're in, null before anything with a realm
        string pending;                 // a realm they've moved to that hasn't lasted PeekSeconds yet
        DateTime pendingSince;

        public void Reset() { Realm = null; pending = null; }

        /// <summary>One look (realm null = no realm of its own: keeps where they are). True when a switch counts;
        /// when = the moment they left.</summary>
        public bool Feed(DateTime at, string realm, out DateTime when)
        {
            when = at;
            if (realm == null) return false;
            if (Realm == null) { Realm = realm; pending = null; return false; }
            if (SwitchCount.SameRealm(Realm, realm)) { Realm = SwitchCount.Merge(Realm, realm); pending = null; return false; }
            if (pending == null || !SwitchCount.SameRealm(pending, realm)) { pending = realm; pendingSince = at; return false; }
            pending = SwitchCount.Merge(pending, realm);
            if ((at - pendingSince).TotalSeconds < SwitchCount.PeekSeconds) return false;
            Realm = pending; pending = null; when = pendingSince;
            return true;
        }
    }

    internal static class SwitchCount
    {
        static readonly object gate = new object();
        static string day;                                    // yyyy-MM-dd of the 4-am day the count belongs to
        static int today;
        static readonly List<DateTime> recent = new List<DateTime>();   // switch times, last hour
        static readonly RealmTracker live = new RealmTracker();
        static DateTime lastLook;
        static bool loaded;
        const int Rule = 3;   // bumped when what counts changes, so a day counted the old way starts over

        /// <summary>A move only counts once they've stayed this long in the new realm.</summary>
        internal const double PeekSeconds = 10;

        // ------------------------------------------------------------------ realms

        static readonly Regex Teaching = new Regex(@"\b(tutorial|how to|course|lesson|lecture|explained|learn|crash course|beginners?|walkthrough|full guide)\b", RegexOptions.IgnoreCase);
        // words that mean code on their own, and ones that only do in a lesson ("swift", "rust" and "react" are also a singer, a game and a video genre)
        static readonly Regex CodingWords = new Regex(@"(\b(cs50p?|python|javascript|typescript|java|html|css|sql|node\.?js|coding|programming|programmer|github|vs ?code)\b|c\+\+|c#)", RegexOptions.IgnoreCase);
        static readonly Regex CodingInLesson = new Regex(@"\b(react|api|unity|godot|rust|golang|kotlin|swift|flutter|django|flask)\b", RegexOptions.IgnoreCase);
        static readonly Regex StudyVideo = new Regex(@"\b(biology|chemistry|physics|algebra|geometry|precalc|calculus|trigonometry|apush|ap gov|ap (bio|chem|physics|calc|world|us|euro|human|lang|lit|stats|csp|csa|enviro)\w*|psat|sat prep|khan academy|organic chemistry|unit \d+|chapter \d+)\b", RegexOptions.IgnoreCase);
        static readonly string[] DevApps = { "warp", "antigravity","python", "pythonw", "node", "windsurf", "zed", "conhost", "bash", "mintty", "wsl", "ubuntu", "docker" };
        static readonly string[] DevSites = { "cs50.harvard.edu", "platform.openai.com", "console.cloud.google.com", "console.anthropic.com", "figma.com", "elevenlabs.io",
            "mozilla.org", "w3schools.com", "geeksforgeeks.org", "docs.python.org", "learn.microsoft.com", "supabase.", "firebase.", "railway.app", "pages.dev",
            "github.io", "gitlab.com", "online-python.com", "programiz.com", "leetcode.com", "openrouter.ai", "tailscale.com", "jsfiddle.net", "regex101.com", "devdocs.io" };
        static readonly string[] StudySites = { "wayground.com", "k12.", "gadoe.org", "commonlit.org", "readworks.org", "gimkit.com", "blooket.com", "albert.io",
            "apclassroom", "bluebook", "ck12.org", "mathway.com", "symbolab.com", "chegg.com", "brainly.com", "sparknotes.com", "coursehero.com", "sciencedirect" };
        // launchers and windows' own pop-ups (the command palette is "coding" to Category only because its name has "cmd" in it)
        static readonly string[] Shell = { "microsoft.cmdpal.ui", "powertoys.quickaccess", "powertoys.powerlauncher", "searchhost", "searchapp",
            "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "snippingtool", "screenclippinghost", "taskmgr", "systemsettings", "settings", "desktop" };
        static readonly string[] SearchSites = { "google.com", "bing.com", "duckduckgo.com", "search.brave.com", "search.yahoo.com", "ecosia.org" };
        static readonly string[] PlainDocs = { "docs.google.com", "drive.google.com" };
        static readonly string[] VideoSites = { "peacocktv.com", "paramountplus.com", "tubi.tv", "pluto.tv", "kick.com", "max.com", "9anime" };
        static readonly string[] SocialSites = { "bsky.app", "tumblr.com", "9gag.com", "linkedin.com" };
        static readonly string[] Subjects =
        {
            "science", @"\b(science|biology|bio|chemistry|chem|physics|anatomy|ecology|genetics|cells?|photosynthesis|atoms?|molecules?|evolution)\b",
            "math", @"\b(math|maths|algebra|geometry|precalc|pre-calc|calculus|calc|trig|trigonometry|statistics|stats|equations?|deltamath|desmos)\b|deltamath|desmos",
            "english", @"\b(english|essay|literature|grammar|vocab|vocabulary|poem|poetry|novel|commonlit|readworks)\b",
            "history", @"\b(history|apush|ap gov|government|civics|economics|geography)\b",
            "test prep", @"\b(psat|sat|bluebook)\b|collegeboard",
            "ffa", @"\bffa\b",
            "tsa", @"\btsa\b",
        };

        /// <summary>The realm this is in, or null when it has no realm of its own (AI chats, search, music, files, Bestie,
        /// their local or tailscale pages, anything unknown): those are part of whatever they were already doing.</summary>
        internal static string Realm(string app, string title, string site, string cat)
        {
            string s = (site ?? "").ToLowerInvariant(), t = (title ?? "").ToLowerInvariant(), a = (app ?? "").ToLowerInvariant();
            if (title == "(private)") return null;
            if (LocalSite(s)) return null;   // the thing they're building, whatever realm that is
            if (cat == "bestie" || cat == "ai" || cat == "music" || cat == "files" || Shell.Contains(a)) return null;
            // an editor, terminal or dev site is coding even when the title sounds like school ("FFA quiz bowl - Visual Studio Code")
            if (cat == "coding" || DevApps.Contains(a) || Has(s, DevSites) || Behavior.Category(app, "", site) == "coding") return "coding";
            if (SearchSites.Contains(s)) return null;   // a search is part of whatever they're searching for (exact host: not docs.google.com)
            if (cat == "school" || Has(s, StudySites))
            {
                if (CodingWords.IsMatch(t)) return "coding";
                string subject = Subject(t + " " + s);
                // a doc or drive file we can't place (a rubric open while they build the project, notes) goes with what they're doing
                return subject.Length == 0 && Has(s, PlainDocs) ? null : "school" + subject;
            }
            bool video = cat == "video" || Has(s, VideoSites) || (s.Length == 0 && cat == "browsing" && t.EndsWith(" - youtube"));
            if (video)
            {
                // a video that teaches belongs to what it teaches; a tutorial we can't place has no realm of its own
                bool lesson = Teaching.IsMatch(t);
                if (CodingWords.IsMatch(t) || (lesson && CodingInLesson.IsMatch(t))) return "coding";
                if (lesson || StudyVideo.IsMatch(t)) { string subject = Subject(t); return subject.Length > 0 || !lesson ? "school" + subject : null; }
                return "video";
            }
            if (cat == "social" || Has(s, SocialSites)) return "social";
            if (cat == "games") return "games";
            if (cat == "chat") return "chat";
            return null;
        }

        static bool LocalSite(string s)
        {
            if (s.Length == 0) return false;
            return s.StartsWith("localhost") || s.StartsWith("127.") || s.StartsWith("[::1]") || s.StartsWith("192.168.") || s.StartsWith("10.")
                || s.EndsWith(".ts.net") || s == "file" || s == "chrome" || s == "edge" || s == "about" || s == "extension";
        }

        static string Subject(string text)
        {
            for (int i = 0; i < Subjects.Length; i += 2)
                if (Regex.IsMatch(text, Subjects[i + 1], RegexOptions.IgnoreCase)) return ":" + Subjects[i];
            return "";
        }

        static bool Has(string s, string[] any) { return s.Length > 0 && any.Any(x => s.Contains(x)); }

        /// <summary>Same realm? Schoolwork with no subject we can tell fits any subject.</summary>
        internal static bool SameRealm(string a, string b)
        {
            if (a == b) return true;
            return a.StartsWith("school") && b.StartsWith("school") && (a == "school" || b == "school");
        }

        /// <summary>The more specific of two matching realms (school + school:science = school:science).</summary>
        internal static string Merge(string a, string b) { return a == "school" ? b : a; }

        /// <summary>A realm in words, for the prompt and the widget.</summary>
        internal static string Say(string realm)
        {
            if (realm == null) return null;
            if (realm == "school") return "studying";
            if (realm.StartsWith("school:")) return "studying " + realm.Substring(7);
            return realm;
        }

        /// <summary>Realm switches in a stretch of the behavior log (uses in time order), by the same rule as the live
        /// count. A gap of more than a minute (they were away) starts over, like coming back does live.</summary>
        internal static List<DateTime> Replay(IEnumerable<Behavior.Span> uses)
        {
            var times = new List<DateTime>();
            var tr = new RealmTracker();
            DateTime last = DateTime.MinValue, when;
            foreach (Behavior.Span s in uses)
            {
                if (last != DateTime.MinValue && (s.From - last).TotalSeconds > 60) tr.Reset();
                last = s.To;
                string r = Realm(s.App, s.Title, s.Site, s.Cat);
                if (tr.Feed(s.From, r, out when)) times.Add(when);
                if (tr.Feed(s.To.AddSeconds(-0.5), r, out when)) times.Add(when);
            }
            return times;
        }

        // ------------------------------------------------------------------ the warning

        // this many realm jumps inside the window = they're hopping between things. one callout, then a cooldown.
        // (was 6: replaying Nov 22-26 of the behavior log, 6 never fired once; 3 fires 0-2 times a day)
        internal const int WarnCount = 3;
        internal const double WarnWindowMinutes = 10, WarnCooldownMinutes = 15;
        static bool warn = true;
        static DateTime lastWarn = DateTime.MinValue;

        public static bool WarnEnabled { get { lock (gate) { Load(); return warn; } } }

        public static void SetWarn(bool on)
        {
            lock (gate) { Load(); warn = on; Save(); }
            DebugLog.Write("switches: warning " + (on ? "on" : "off"));
        }

        /// <summary>Realm switches in the last few minutes.</summary>
        public static int InLast(double minutes)
        {
            lock (gate)
            {
                Load();
                DateTime now = DateTime.Now;
                return recent.Count(t => (now - t).TotalMinutes < minutes);
            }
        }

        /// <summary>The realm they're in right now, in words (null before anything with a realm, or while away).</summary>
        public static string NowRealm { get { lock (gate) return Say(live.Realm); } }

        /// <summary>Call about once a second. The line to say when they've jumped WarnCount+ times in the last
        /// WarnWindowMinutes, or null. Nothing while it's off, during quiet time or a focus-block break, or within the
        /// cooldown; switches from before the last warning don't count toward the next one. Any thread.</summary>
        public static string WarnTick() { return WarnTick(DateTime.Now, Quiet.On || (TimeBlocks.Running && TimeBlocks.Phase == "break")); }

        internal static string WarnTick(DateTime now, bool hush)
        {
            int n;
            lock (gate)
            {
                Load();
                if (!warn || hush || (now - lastWarn).TotalMinutes < WarnCooldownMinutes) return null;
                n = recent.Count(t => t > lastWarn && (now - t).TotalMinutes < WarnWindowMinutes && t <= now);
                if (n < WarnCount) return null;
                lastWarn = now;
            }
            DebugLog.Write("switches: warned at " + n + " realm switches in " + WarnWindowMinutes + " min");
            Journal.Add("you jumped between different things " + n + " times in " + WarnWindowMinutes + " minutes. told you to pick one.");
            return Pick(now,
                n + " jumps between totally different things in " + WarnWindowMinutes + " minutes. that's not working, that's channel surfing. pick one and stay.",
                "i'm writing you up. " + n + " realm jumps in " + WarnWindowMinutes + " minutes. the tenants are getting dizzy. pick one thing.",
                "you've jumped to something else " + n + " times in " + WarnWindowMinutes + " minutes. close what you don't need and give one thing ten minutes.",
                n + " jumps. in " + WarnWindowMinutes + " minutes. i count windows for fun and even i'm dizzy. one thing. go.");
        }

        static string Pick(DateTime now, params string[] lines) { return lines[(int)(now.Ticks / TimeSpan.TicksPerSecond % lines.Length)]; }

        // ------------------------------------------------------------------ the live count

        /// <summary>Raised (on Behavior's timer thread) when the count changes.</summary>
        public static event Action Changed;

        /// <summary>Tests point this at a scratch file so they never touch the real count.</summary>
        internal static string TestPath = null;
        static string StatePath { get { return TestPath ?? Home.State("switches.json"); } }

        static string DayOf(DateTime t) { return t.AddHours(-4).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        public static int Today { get { lock (gate) { Load(); Roll(DateTime.Now); return today; } } }

        public static int LastHour
        {
            get { lock (gate) { Load(); Trim(DateTime.Now); return recent.Count; } }
        }

        /// <summary>They're away (or the computer slept): coming back isn't a switch.</summary>
        internal static void Away(DateTime now) { Saw(now, null, null, null, null, true); }

        /// <summary>What's in front of them right now (from Behavior). Bestie's own window or a null app: no realm, no change.</summary>
        internal static void Saw(DateTime now, string app, string title, string site, string cat, bool away)
        {
            bool changed = false;
            lock (gate)
            {
                Load();
                if (Roll(now)) changed = true;
                if (away || (lastLook != DateTime.MinValue && (now - lastLook).TotalSeconds > 60)) live.Reset();
                if (!away && app != null)
                {
                    lastLook = now;
                    string r = Realm(app, title, site, cat);
                    DateTime when;
                    if (live.Feed(now, r, out when))
                    {
                        today++;
                        recent.Add(when);
                        Trim(now);
                        changed = true;
                        DebugLog.Write("switches: realm switch to " + Say(live.Realm) + " (" + today + " today)");
                    }
                }
                else if (away) lastLook = DateTime.MinValue;
                if (changed) Save();
            }
            var h = Changed;
            if (changed && h != null) try { h(); } catch { }
        }

        /// <summary>For the assistant's prompt: one line, or null before the first switch today.</summary>
        public static string StatusLine()
        {
            int t = Today, h = LastHour;
            string w = WarnEnabled ? " you call it out at " + WarnCount + " realm switches in " + WarnWindowMinutes + " minutes." : " the too-many-switches warning is OFF.";
            string now = NowRealm;
            if (t == 0) return WarnEnabled ? null : w.Trim();
            return "realm switches today (since 4 am): " + t + "; in the last hour: " + h + (now != null ? "; right now they're in " + now : "")
                + " (the switches widget shows this live). a realm is a kind of thing: coding (editor, terminal, claude code, the site they're"
                + " building, docs, github), studying (per subject), video, social, games, chat. moving around inside a realm counts zero; ai chats,"
                + " search, music and their localhost/tailscale pages belong to whatever realm they're in; a peek under " + PeekSeconds + " seconds"
                + " doesn't count." + w;
        }

        static bool Roll(DateTime now)
        {
            string d = DayOf(now);
            if (d == day) return false;
            day = d; today = 0; recent.Clear();
            return true;
        }

        static void Trim(DateTime now) { recent.RemoveAll(t => (now - t).TotalMinutes >= 60 || t > now.AddMinutes(1)); }

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(StatePath)) return;
                var o = Json.Obj(File.ReadAllText(StatePath, Encoding.UTF8));
                if (o == null) return;
                warn = Json.Bool(o, "warn", true);
                if ((int)Json.Num(o, "rule", 1) != Rule) return;   // counted the old way: today starts over
                day = Json.Str(o, "day");
                today = (int)Json.Num(o, "today", 0);
                object[] r = Json.Arr(o, "recent");
                if (r != null)
                    foreach (object x in r)
                    {
                        DateTime t;
                        if (x is string && DateTime.TryParse((string)x, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) recent.Add(t);
                    }
            }
            catch (Exception ex) { DebugLog.Write("switches: load: " + ex.Message); }
        }

        static void Save()
        {
            try
            {
                var o = new Dictionary<string, object> { { "rule", Rule }, { "day", day }, { "today", today }, { "warn", warn },
                    { "recent", recent.Select(t => (object)t.ToString("o", CultureInfo.InvariantCulture)).ToArray() } };
                File.WriteAllText(StatePath, Json.Write(o), new UTF8Encoding(false));
            }
            catch (Exception ex) { DebugLog.Write("switches: save: " + ex.Message); }
        }
    }

    // ======================================================================== the widget

    public sealed class SwitchesWidget : WidgetForm
    {
        readonly Timer tick = new Timer { Interval = 1000 };
        readonly Action changed;
        int shownToday = -1, shownHour = -1, shownRecent = -1;
        static readonly Color Hot = Color.FromArgb(232, 74, 120);   // time blocks' break pink

        protected override string Title { get { return "switches"; } }
        protected override string Subtitle { get { return "since 4 am"; } }

        public SwitchesWidget(WidgetState st) : base(st)
        {
            changed = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(Refresh)); } catch { } };
            SwitchCount.Changed += changed;
            tick.Tick += (s, e) => Refresh();   // the last hour also drops old switches with no new ones
            tick.Start();
        }

        new void Refresh()
        {
            int t = SwitchCount.Today, h = SwitchCount.LastHour, r = SwitchCount.InLast(SwitchCount.WarnWindowMinutes);
            if (t == shownToday && h == shownHour && r == shownRecent) return;
            shownToday = t; shownHour = h; shownRecent = r;
            Invalidate();
        }

        protected override void PaintBody(Graphics g, Rectangle body)
        {
            int t = SwitchCount.Today, h = SwitchCount.LastHour, r = SwitchCount.InLast(SwitchCount.WarnWindowMinutes);
            bool hopping = r >= SwitchCount.WarnCount;
            var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var ink = new SolidBrush(hopping ? Hot : Ink))
            using (var faint = new SolidBrush(Faint))
            using (var hot = new SolidBrush(Hot))
            using (var acc = new SolidBrush(WidgetManager.Accent))
            {
                float y = body.Y;
                g.DrawString(t.ToString(CultureInfo.InvariantCulture), Renderer.GetFont("Segoe UI Light", 40 * k, FontStyle.Regular), ink,
                    new RectangleF(body.X, y, body.Width, 58 * k), center);
                string caption = hopping ? "HOPPING AROUND · " + r + " IN " + SwitchCount.WarnWindowMinutes + " MIN"
                    : t == 1 ? "REALM SWITCH TODAY" : "REALM SWITCHES TODAY";
                g.DrawString(caption, Renderer.GetFont("Segoe UI Semibold", 9 * k, FontStyle.Regular), hopping ? hot : faint,
                    new RectangleF(body.X, y + 56 * k, body.Width, 16 * k), center);
                float ly = y + 82 * k;
                using (var line = new Pen(Color.FromArgb(40, Faint), 1)) g.DrawLine(line, body.X + 10 * k, ly, body.Right - 10 * k, ly);
                g.DrawString(h.ToString(CultureInfo.InvariantCulture), Renderer.GetFont("Segoe UI Semibold", 15 * k, FontStyle.Regular), acc,
                    new RectangleF(body.X, ly + 6 * k, body.Width / 2f - 4 * k, 26 * k), new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center });
                g.DrawString("in the last hour", Renderer.GetFont("Segoe UI", 10.5f * k, FontStyle.Regular), faint,
                    new RectangleF(body.X + body.Width / 2f + 2 * k, ly + 6 * k, body.Width / 2f, 26 * k), new StringFormat { LineAlignment = StringAlignment.Center });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { SwitchCount.Changed -= changed; tick.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
