// VisualQuiz.cs - after a visual explainer, a quick check on the drawing it just made (part of VisualScene; Visuals.cs
// runs the timing and the voice). Claude writes up to 3 "check" lines after the last step:
//   tap     "tap the part that does X": the parts it could be get corner marks like detector boxes (their names are
//           hidden while it asks), a click is hit-tested against those boxes by id
//   choice  "what happens next?": answer chips on the board
//   say     a word or two, typed in the chat or said out loud; matched here first, a tiny Haiku call only if that misses
// Feedback lands on the same drawing: the right part gets a green box and the why; a first miss names what they
// clicked and gives the hint; a second miss shows it. Skip and close are always on the board: it's a recommendation,
// never a gate. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Bestie
{
    internal sealed class VisualCheck
    {
        public string Kind = "tap", Q = "", Why = "", Hint = "", AnswerText = "";
        public readonly List<string> Answer = new List<string>(), Targets = new List<string>(), Options = new List<string>(), Accept = new List<string>();
        public int AnswerIndex = -1;
        public bool FirstTry;   // got it without a miss
        public bool Done;
    }

    internal sealed partial class VisualScene
    {
        public readonly List<VisualCheck> Checks = new List<VisualCheck>();
        public int CheckNo = -1;
        public string Phase = "";            // "" (no check yet) | ask | wrong | right | reveal | end
        public string Picked, HoverKey, Feedback = "", Heard;
        public int Tries, FirstTries;
        public double PhaseAt = -1, NudgeAt = -1;
        public bool Judging, VoiceOn;
        public float BandExtra;              // the caption band grows to hold a question and its answers
        readonly List<KeyValuePair<RectangleF, string>> buttons = new List<KeyValuePair<RectangleF, string>>();
        double lastDrawAt;

        float H { get { return BoardH + BandExtra; } }

        public bool InQuiz { get { return Phase.Length > 0; } }

        VisualCheck Check { get { return CheckNo >= 0 && CheckNo < Checks.Count ? Checks[CheckNo] : null; } }

        public string CheckKind { get { VisualCheck c = Check; return c != null ? c.Kind : ""; } }

        // ------------------------------------------------------------------ reading a check line

        static VisualCheck ParseCheck(Dictionary<string, object> d)
        {
            var c = new VisualCheck();
            c.Q = (Json.Str(d, "q") ?? Json.Str(d, "question") ?? Json.Str(d, "ask") ?? "").Trim();
            if (c.Q.Length == 0) return null;
            c.Why = (Json.Str(d, "why") ?? Json.Str(d, "explain") ?? "").Trim();
            c.Hint = (Json.Str(d, "hint") ?? "").Trim();
            foreach (object o in Json.Arr(d, "options")) if (o != null) c.Options.Add(Convert.ToString(o, CultureInfo.InvariantCulture).Trim());
            foreach (object o in Json.Arr(d, "targets")) { var s = o as string; if (!string.IsNullOrEmpty(s)) c.Targets.Add(s.Trim()); }
            foreach (object o in Json.Arr(d, "accept")) { var s = o as string; if (!string.IsNullOrEmpty(s)) c.Accept.Add(s.Trim()); }
            string kind = (Json.Str(d, "kind") ?? "").ToLowerInvariant();
            if (kind == "click" || kind == "point" || kind == "find") kind = "tap";
            if (kind == "pick" || kind == "mc" || kind == "options" || kind == "multiple") kind = "choice";
            if (kind == "type" || kind == "short" || kind == "text" || kind == "word" || kind == "speak") kind = "say";
            if (kind != "tap" && kind != "choice" && kind != "say") kind = c.Options.Count > 0 ? "choice" : c.Accept.Count > 0 && c.Targets.Count == 0 ? "say" : "tap";
            c.Kind = kind;
            object av;
            if (!d.TryGetValue("answer", out av) && !d.TryGetValue("correct", out av)) av = null;
            var arr = av as object[];
            if (arr == null && av is System.Collections.ArrayList) arr = ((System.Collections.ArrayList)av).ToArray();
            if (arr != null) { foreach (object o in arr) { var s = o as string; if (!string.IsNullOrEmpty(s)) c.Answer.Add(s.Trim()); } }
            else if (av is string) { c.Answer.Add(((string)av).Trim()); c.AnswerText = ((string)av).Trim(); }
            else if (av != null)
            {
                try { c.AnswerIndex = (int)Math.Round(Convert.ToDouble(av, CultureInfo.InvariantCulture)); } catch { }
            }
            if (kind == "choice" && c.AnswerIndex < 0 && c.AnswerText.Length > 0)
                c.AnswerIndex = c.Options.FindIndex(o => string.Equals(o, c.AnswerText, StringComparison.OrdinalIgnoreCase));
            if (kind == "say")
            {
                if (c.AnswerText.Length == 0 && c.Accept.Count > 0) c.AnswerText = c.Accept[0];
                if (c.AnswerText.Length > 0 && !c.Accept.Contains(c.AnswerText)) c.Accept.Add(c.AnswerText);
            }
            return c;
        }

        /// <summary>Keeps the checks that make sense against what was actually drawn. False: nothing to ask.</summary>
        public bool StartQuiz()
        {
            var ok = new List<VisualCheck>();
            foreach (VisualCheck c in Checks)
            {
                if (c.Kind == "tap")
                {
                    c.Answer.RemoveAll(id => { VisualElement e = Find(id); return e == null || !Visible(e); });
                    if (c.Answer.Count == 0) continue;
                    var t = new List<string>();
                    foreach (string id in c.Targets) { VisualElement e = Find(id); if (e != null && Visible(e) && !t.Contains(id)) t.Add(id); }
                    foreach (string id in c.Answer) if (!t.Contains(id)) t.Add(id);
                    if (t.Count < 2)
                    {
                        // nothing to choose between: the answer's labelled siblings, then the labelled objects
                        VisualElement a = Find(c.Answer[0]);
                        foreach (VisualElement e in Elements)
                            if (t.Count < 5 && Visible(e) && e.Parent == a.Parent && !string.IsNullOrEmpty(e.Label) && !t.Contains(e.Id)) t.Add(e.Id);
                        foreach (VisualElement e in Elements)
                            if (t.Count < 4 && Visible(e) && e.Parent == null && e.Kind != "line" && !string.IsNullOrEmpty(e.Label) && !t.Contains(e.Id)) t.Add(e.Id);
                    }
                    if (t.Count < 2) continue;
                    while (t.Count > 6) { int drop = t.FindLastIndex(id => !c.Answer.Contains(id)); if (drop < 0) break; t.RemoveAt(drop); }
                    c.Targets.Clear(); c.Targets.AddRange(t);
                }
                else if (c.Kind == "choice")
                {
                    if (c.Options.Count < 2 || c.Options.Count > 5 || c.AnswerIndex < 0 || c.AnswerIndex >= c.Options.Count) continue;
                }
                else if (c.Accept.Count == 0) continue;
                ok.Add(c);
            }
            Checks.Clear();
            Checks.AddRange(ok);
            return Checks.Count > 0;
        }

        // ------------------------------------------------------------------ moving through it (each returns what to say)

        public string StartCheck(int i, double now)
        {
            CheckNo = i;
            Phase = "ask";
            Tries = 0;
            Picked = null; Heard = null; Feedback = ""; Judging = false;
            PhaseAt = now;
            BandExtra = Math.Max(BandExtra, 40);
            return Checks[i].Q;
        }

        string NameOf(string id)
        {
            VisualElement e = Find(id);
            if (e == null) return null;
            if (!string.IsNullOrEmpty(e.Label)) return e.Label;
            if (e.Kind == "text" && e.Text.Length > 0 && e.Text.Length < 30) return e.Text;
            return null;
        }

        string Right(double now)
        {
            VisualCheck c = Check;
            if (Tries == 0) { FirstTries++; c.FirstTry = true; }
            c.Done = true;
            Phase = "right";
            PhaseAt = now;
            Feedback = "Yes. " + c.Why;
            Pulse(c, now);
            return Feedback;
        }

        string Wrong(double now, string what)
        {
            VisualCheck c = Check;
            Tries++;
            if (Tries >= 2) return Reveal(now);
            Phase = "wrong";
            PhaseAt = now;
            string hint = c.Hint.Length > 0 ? c.Hint : "Have another go.";
            Feedback = (what != null ? "Not quite, that's the " + what + ". " : "Not quite. ") + hint;
            return Feedback;
        }

        string Reveal(double now)
        {
            VisualCheck c = Check;
            c.Done = true;
            Phase = "reveal";
            PhaseAt = now;
            string lead;
            if (c.Kind == "tap")
            {
                string name = NameOf(c.Answer[0]);
                lead = "It's this one" + (name != null ? ", the " + name : "") + ". ";
            }
            else if (c.Kind == "choice") lead = "It's “" + c.Options[c.AnswerIndex] + ".” ";
            else lead = "It's " + c.AnswerText + ". ";
            Feedback = lead + c.Why;
            Pulse(c, now);
            return Feedback;
        }

        void Pulse(VisualCheck c, double now)
        {
            if (c.Kind != "tap") return;
            foreach (string id in c.Answer) { VisualElement e = Find(id); if (e != null) e.PulseStart = now; }
        }

        public string PickTarget(string id, double now)
        {
            VisualCheck c = Check;
            if (c == null || c.Kind != "tap" || (Phase != "ask" && Phase != "wrong")) return null;
            Picked = id;
            if (c.Answer.Contains(id)) return Right(now);
            return Wrong(now, NameOf(id));
        }

        public string Choose(int i, double now)
        {
            VisualCheck c = Check;
            if (c == null || c.Kind != "choice" || (Phase != "ask" && Phase != "wrong") || i < 0 || i >= c.Options.Count) return null;
            Picked = "opt:" + i;
            return i == c.AnswerIndex ? Right(now) : Wrong(now, null);
        }

        public string Skip(double now)
        {
            if (Check == null || (Phase != "ask" && Phase != "wrong")) return null;
            Tries = Math.Max(Tries, 1);
            return Reveal(now);
        }

        /// <summary>The grader couldn't be reached: no try used up, they can just send it again.</summary>
        public string GraderFailed(double now)
        {
            Judging = false;
            if (Check == null || (Phase != "ask" && Phase != "wrong")) return null;
            Feedback = "I couldn't check that one just now. Send it again, or skip.";
            PhaseAt = now;
            return Feedback;
        }

        /// <summary>The words they typed or said were judged (here or by the tiny model call).</summary>
        public string SaidResult(bool right, double now)
        {
            Judging = false;
            if (Check == null || (Phase != "ask" && Phase != "wrong")) return null;
            return right ? Right(now) : Wrong(now, null);
        }

        /// <summary>Next question, or the end. Returns what to say.</summary>
        public string Next(double now)
        {
            if (CheckNo + 1 < Checks.Count) return StartCheck(CheckNo + 1, now);
            Phase = "end";
            PhaseAt = now;
            int n = Checks.Count;
            Feedback = FirstTries + " of " + n + " on the first try. " + (FirstTries == n ? "You've got it." : FirstTries == 0 ? "That's normal the first time through." : "Good start.");
            return Feedback;
        }

        // ------------------------------------------------------------------ answers in words

        static string Norm(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in (s ?? "").ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            return " " + string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) + " ";
        }

        static int Edits(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        /// <summary>True when the words name the thing (or something close enough to a spelling slip).</summary>
        static bool Says(string heard, string want)
        {
            string h = Norm(heard), w = Norm(want);
            if (w.Trim().Length == 0) return false;
            if (h.Contains(w)) return true;
            string[] hw = h.Trim().Split(' '), ww = w.Trim().Split(' ');
            foreach (string x in ww)
            {
                if (x.Length < 3) continue;
                bool found = false;
                foreach (string y in hw) if (y == x || (x.Length >= 5 && Edits(x, y) <= 1) || (y.Length > 3 && x.StartsWith(y) && y.Length >= x.Length - 2)) { found = true; break; }
                if (!found) return false;
            }
            return ww.Any(x => x.Length >= 3);
        }

        /// <summary>Something typed or said while a check is up. Returns what to do with it ("btn:skip", "id:x",
        /// "opt:1", "say:right", "say:judge"), or null when it isn't an answer (it goes to the chat as usual).</summary>
        public string TakeWords(string text)
        {
            if (!InQuiz || Phase == "end") return null;
            string t = Norm(text);
            // only short words meant for the board itself ("close the tab" still goes to the chat)
            string[] closers = { " close ", " close it ", " close this ", " close that ", " close the board ", " close the whiteboard ", " stop ", " stop it ", " never mind ", " nevermind ", " i m done ", " done " };
            if (closers.Contains(t)) return "btn:close";
            bool shortMsg = t.Trim().Split(' ').Length <= 4;   // "skip this song" is for the chat, "skip" is for the board
            string[] nexts = { " next ", " next question ", " next one ", " go on ", " ok ", " okay ", " finish " };
            if (Phase == "right" || Phase == "reveal") return nexts.Contains(t) ? "btn:next" : null;
            if (shortMsg && (t == " skip " || t == " skip it " || t.Contains(" don t know ") || t.Contains(" dont know ") || t.Contains(" no idea ") || t.Contains(" not sure ") || t == " show me ")) return "btn:skip";
            VisualCheck c = Check;
            if (c == null || Judging) return null;
            if (c.Kind == "tap")
            {
                foreach (string id in c.Targets) { string n = NameOf(id); if (n != null && Says(text, n)) return "id:" + id; }
                return null;
            }
            if (c.Kind == "choice")
            {
                // the exact option first; a looser match only when it fits exactly one option
                for (int i = 0; i < c.Options.Count; i++) if (Norm(c.Options[i]) == t) return "opt:" + i;
                int hit = -1, hits = 0;
                for (int i = 0; i < c.Options.Count; i++) if (Says(text, c.Options[i])) { hit = i; hits++; }
                if (hits == 1) return "opt:" + hit;
                string[] nth = { "first", "second", "third", "fourth", "fifth" };
                for (int i = 0; i < c.Options.Count; i++) if (t.Contains(" " + nth[i] + " ") || t.Trim() == ((char)('a' + i)).ToString() || t.Trim() == (i + 1).ToString()) return "opt:" + i;
                return null;
            }
            // it asked for a word or two: a long message is something else, for the chat
            if (t.Trim().Split(' ').Length > 6 || text.TrimStart().StartsWith("/")) return null;
            Heard = text.Trim();
            foreach (string a in c.Accept) if (Says(text, a)) return "say:right";
            Judging = true;
            return "say:judge";
        }

        /// <summary>What to tell the tiny grader (the question, the answer, what they said).</summary>
        public string JudgePrompt()
        {
            VisualCheck c = Check;
            if (c == null) return "";
            return "Question: " + c.Q + "\nCorrect answer: " + c.AnswerText + (c.Accept.Count > 1 ? " (also fine: " + string.Join(", ", c.Accept.ToArray()) + ")" : "")
                + "\nThe student said: " + (Heard ?? "");
        }

        // ------------------------------------------------------------------ clicks

        RectangleF TargetBox(string id, double now)
        {
            VisualElement e = Find(id);
            if (e == null) return RectangleF.Empty;
            RectangleF b = BoxNow(e, now);
            if (b.IsEmpty && b.Width <= 0) return RectangleF.Empty;
            return RectangleF.Inflate(b, 10, 10);
        }

        /// <summary>What's under a point on the board (board units): a button ("btn:skip", "opt:2"...) or, during a tap
        /// check, the smallest boxed part there ("id:lv"). Null: blank paper.</summary>
        public string HitTest(PointF p)
        {
            foreach (KeyValuePair<RectangleF, string> b in buttons) if (b.Key.Contains(p)) return b.Value;
            VisualCheck c = Check;
            if (c == null || c.Kind != "tap" || (Phase != "ask" && Phase != "wrong")) return null;
            string best = null; float area = float.MaxValue;
            foreach (string id in c.Targets)
            {
                RectangleF r = TargetBox(id, lastDrawAt);
                if (!r.Contains(p)) continue;
                float a = r.Width * r.Height;
                if (a < area) { area = a; best = id; }
            }
            return best != null ? "id:" + best : null;
        }

        /// <summary>While a check asks about the parts, their names are hidden (they come back with the answer).</summary>
        double QuizLabelAlpha(VisualElement e, double now)
        {
            VisualCheck c = Check;
            if (c == null || Phase == "end") return 1;
            double t = Clamp01((now - PhaseAt) / 0.3);
            if (c.Kind == "say")
            {
                // a word or a label on the board that IS the answer stays hidden until it's answered
                string words = e.Kind == "text" ? e.Text : e.Label;
                if (string.IsNullOrEmpty(words) || !c.Accept.Any(a => Says(words, a))) return 1;
                if (Phase == "ask") return 1 - t;
                if (Phase == "wrong") return 0;
                return t;
            }
            if (c.Kind != "tap" || !c.Targets.Contains(e.Id)) return 1;
            if (Phase == "ask") return 1 - t;
            if (Phase == "wrong") return e.Id == Picked ? t : 0;
            return t;
        }

        // ------------------------------------------------------------------ drawing

        static readonly Color Good = Color.FromArgb(34, 140, 78);
        static readonly Color Bad = Color.FromArgb(206, 72, 52);
        static readonly Color Focus = Color.FromArgb(44, 104, 214);

        /// <summary>The boxes round the parts a tap check could mean: faint corners, blue under the mouse, green for the
        /// answer, red for a miss.</summary>
        void DrawTargets(Graphics g, double now, double vis)
        {
            lastDrawAt = now;
            VisualCheck c = Check;
            if (c == null || c.Kind != "tap" || Phase == "end") return;
            double enter = Clamp01((now - PhaseAt) / 0.3);
            bool open = Phase == "ask" || Phase == "wrong";
            foreach (string id in c.Targets)
            {
                RectangleF b = TargetBox(id, now);
                if (b.Width <= 0) continue;
                var pr = new RectangleF(Px(b.Location), new SizeF(b.Width * k, b.Height * k));
                bool ans = c.Answer.Contains(id);
                if (open)
                {
                    bool hover = HoverKey == "id:" + id;
                    bool missed = Phase == "wrong" && Picked == id;
                    if (missed)
                    {
                        using (GraphicsPath p = RoundedPath(pr, 8 * k)) using (var br = new SolidBrush(A(Bad, 0.07 * vis))) g.FillPath(br, p);
                        Brackets(g, pr, Bad, 0.9 * vis, 2.6f * k, true);
                    }
                    else if (hover)
                    {
                        using (GraphicsPath p = RoundedPath(pr, 8 * k)) using (var br = new SolidBrush(A(Focus, 0.08 * vis))) g.FillPath(br, p);
                        Brackets(g, pr, Focus, 0.95 * vis, 3.2f * k, false);
                    }
                    else Brackets(g, pr, Mix(Ink, Paper, 0.25), 0.62 * vis * (Phase == "ask" ? enter : 1), 2.4f * k, false);
                }
                else if (ans)
                {
                    using (GraphicsPath p = RoundedPath(pr, 8 * k)) using (var br = new SolidBrush(A(Good, 0.1 * vis * enter))) g.FillPath(br, p);
                    Brackets(g, pr, Good, vis * enter, 3.2f * k, true);
                    // a tick badge on its corner
                    float r = 12 * k;
                    var cpt = new PointF(pr.Right - 2 * k, pr.Top + 2 * k);
                    using (var br = new SolidBrush(A(Good, vis * enter))) g.FillEllipse(br, cpt.X - r, cpt.Y - r, 2 * r, 2 * r);
                    using (var pen = new Pen(A(Color.White, vis * enter), 2.6f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(cpt.X - r * 0.45f, cpt.Y + r * 0.02f), new PointF(cpt.X - r * 0.1f, cpt.Y + r * 0.38f), new PointF(cpt.X + r * 0.48f, cpt.Y - r * 0.35f) });
                }
                else if (Picked == id) Brackets(g, pr, Bad, 0.35 * vis, 2f * k, true);
            }
        }

        /// <summary>A rounded button, right-aligned at `right` (board units). Returns its left edge.</summary>
        float Chip(Graphics g, string text, string key, float right, float y, float h, bool primary, double vis)
        {
            Font f = FontFor(16 * k, true);
            SizeF s = g.MeasureString(text, f);
            float w = s.Width / k + 28;
            var r = new RectangleF(right - w, y, w, h);
            DrawChip(g, r, text, key, primary ? Ink : Color.Empty, primary ? Paper : Ink, vis);
            return r.Left;
        }

        void DrawChip(Graphics g, RectangleF r, string text, string key, Color fill, Color ink, double vis)
        {
            buttons.Add(new KeyValuePair<RectangleF, string>(r, key));
            bool hover = HoverKey == key;
            var pr = new RectangleF(Px(r.Location), new SizeF(r.Width * k, r.Height * k));
            using (GraphicsPath p = RoundedPath(pr, r.Height * k / 2))
            {
                Color f = fill.IsEmpty ? Mix(Paper, Ink, hover ? 0.1 : 0.04) : hover ? Mix(fill, Focus, 0.3) : fill;
                using (var br = new SolidBrush(A(f, vis))) g.FillPath(br, p);
                if (fill.IsEmpty) using (var pen = new Pen(A(hover ? Mix(PaperEdge, Ink, 0.4) : PaperEdge, vis), 1.4f * k)) g.DrawPath(pen, p);
            }
            using (var br = new SolidBrush(A(ink, vis)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, FontFor(16 * k, true), br, pr, sf);
        }

        /// <summary>The caption band during a check: which question, the question, its answers, the feedback, and
        /// always a way out (skip, close).</summary>
        void DrawQuizBand(Graphics g, double now, double vis)
        {
            buttons.Clear();
            lastDrawAt = now;
            VisualCheck c = Check;
            float top = 598, x0 = 40, xr = BoardW - 36;
            using (var pen = new Pen(A(PaperEdge, vis), 1.2f * k)) g.DrawLine(pen, Px(new PointF(36, top)), Px(new PointF(BoardW - 36, top)));
            double fa = EaseOut((now - PhaseAt) / 0.35) * vis;

            // the way out, top right
            float chipH = 34, cy = top + 12;
            float bx = Chip(g, "close", "btn:close", xr, cy, chipH, Phase == "end", vis) - 10;
            if (Phase == "ask" || Phase == "wrong") bx = Chip(g, c != null && c.Kind == "tap" ? "skip, show me" : "skip", "btn:skip", bx, cy, chipH, false, vis) - 10;
            else if (Phase == "right" || Phase == "reveal") bx = Chip(g, CheckNo + 1 < Checks.Count ? "next question" : "finish", "btn:next", bx, cy, chipH, true, vis) - 10;
            float textW = bx - 14 - x0;

            // which one this is (or a nudge after a click on blank paper)
            string head = Phase == "end" ? "Check done" : "Quick check · " + (CheckNo + 1) + " of " + Checks.Count;
            Color headCol = Muted;
            if (NudgeAt >= 0 && now - NudgeAt < 2.4 && c != null && c.Kind == "tap") { head = "tap one of the boxed parts on the drawing"; headCol = Mix(Palette["orange"], Ink, 0.2); }
            using (var br = new SolidBrush(A(headCol, vis))) g.DrawString(head, FontFor(15 * k, true), br, Px(new PointF(x0, top + 10)));

            float y = top + 34;
            // the question (or the score at the end)
            string main = Phase == "end" ? Feedback : c != null ? c.Q : "";
            bool answered = Phase == "right" || Phase == "reveal";
            Font qf = FontFor((answered ? 18 : 21) * k, !answered);
            SizeF qs = g.MeasureString(main, qf, (int)(textW * k));
            using (var br = new SolidBrush(A(answered ? Mix(Ink, Paper, 0.35) : Ink, vis)))
                g.DrawString(main, qf, br, new RectangleF(Px(new PointF(x0, y)), new SizeF(textW * k, qs.Height + 2)));
            y += Math.Max(chipH + 2 - (y - cy), qs.Height / k + 6);

            if (Phase != "end" && c != null)
            {
                // what they said, then the feedback
                if (c.Kind == "say" && !string.IsNullOrEmpty(Heard))
                {
                    string said = "You said “" + OpenAIClient.Trunc(Heard, 80) + "”" + (Judging ? "  ·  checking…" : "");
                    using (var br = new SolidBrush(A(Muted, vis))) g.DrawString(said, FontFor(16 * k, false), br, Px(new PointF(x0, y)));
                    y += 24;
                }
                if (Feedback.Length > 0)
                {
                    Color fc = Phase == "right" ? Mix(Good, Ink, 0.2) : Phase == "wrong" ? Mix(Bad, Ink, 0.2) : Ink;
                    Font ff = FontFor(18 * k, Phase != "reveal");
                    float fw = BoardW - 36 - x0;
                    SizeF fs = g.MeasureString(Feedback, ff, (int)(fw * k));
                    using (var br = new SolidBrush(A(fc, fa))) g.DrawString(Feedback, ff, br, new RectangleF(Px(new PointF(x0, y)), new SizeF(fw * k, fs.Height + 2)));
                    y += fs.Height / k + 8;
                }
                if (c.Kind == "choice")
                {
                    // the answers, in a row (wrapping), coloured once it's answered
                    float x = x0, rowH = 34;
                    for (int i = 0; i < c.Options.Count; i++)
                    {
                        Font f = FontFor(16 * k, true);
                        float w = Math.Min(BoardW - 36 - x0, g.MeasureString(c.Options[i], f).Width / k + 30);
                        if (x + w > BoardW - 36 && x > x0) { x = x0; y += rowH + 8; }
                        var r = new RectangleF(x, y, w, rowH);
                        Color fill = Color.Empty, ink = Ink;
                        if (answered && i == c.AnswerIndex) { fill = Good; ink = Color.White; }
                        else if (Picked == "opt:" + i && i != c.AnswerIndex) { fill = Mix(Paper, Bad, 0.18); ink = Mix(Bad, Ink, 0.3); }
                        DrawChip(g, r, c.Options[i], "opt:" + i, fill, ink, vis * (answered && i != c.AnswerIndex ? 0.55 : 1));
                        if (answered) buttons.RemoveAt(buttons.Count - 1);   // answered: just shown, not clickable
                        x += w + 10;
                    }
                    y += rowH + 10;
                }
                else if (c.Kind == "say" && !answered)
                {
                    var r = new RectangleF(x0, y, 0, 34);
                    Font f = FontFor(16 * k, true);
                    r.Width = g.MeasureString("type my answer", f).Width / k + 30;
                    DrawChip(g, r, "type my answer", "btn:type", Focus, Color.White, vis);
                    string or = VoiceOn ? "or just say it out loud" : "it opens the chat; send a word or two";
                    using (var br = new SolidBrush(A(Muted, vis)))
                    using (var sf = new StringFormat { LineAlignment = StringAlignment.Center })
                        g.DrawString(or, FontFor(15 * k, false), br, new RectangleF(Px(new PointF(r.Right + 14, y)), new SizeF(420 * k, 34 * k)), sf);
                    y += 44;
                }
            }
            // the band grows to fit what it holds (the board glides taller)
            float need = Math.Max(40, y + 14 - BoardH);
            if (Math.Abs(need - BandExtra) > 2) BandExtra = need;
        }
    }
}
