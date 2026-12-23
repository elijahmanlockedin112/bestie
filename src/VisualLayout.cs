// VisualLayout.cs - how a visual explainer keeps from drawing over itself (part of VisualScene). The board is treated
// like a computer-vision frame: every object owns a box (an "obj" line, or a shape standing on its own, with all its
// parts), and every word on the board is an object too. Shapes never slide under words; words go where nothing is:
//   - a new object that lands on another slides to the nearest free spot (or shrinks a little) - Settle, VisualScene.cs
//   - every label and text gets a spot from a search over candidate places (inside its shape if it fits and nothing
//     else is there, else beside it, else anywhere free on the board, with a thin pointer line back to the part),
//     scored by what it would cover: other words, other shapes' boxes, any line or arrow it would cross
//   - spots are kept from one layout to the next unless something new lands there, and glide when they change
// All in board units (1000 wide); words are measured at the size they're drawn. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace Bestie
{
    internal sealed partial class VisualScene
    {
        /// <summary>Where things may go: below the title band, above the caption.</summary>
        static readonly RectangleF Area = RectangleF.FromLTRB(26, 76, BoardW - 26, 592);

        bool layoutDirty = true;
        float layoutK = -1;

        /// <summary>Something words must keep off: a shape's box, or one segment of a line or arrow.</summary>
        sealed class Obstacle { public RectangleF R; public VisualElement E; public bool Seg; public PointF A, B; }

        readonly List<Obstacle> obstacles = new List<Obstacle>();
        readonly List<RectangleF> placedWords = new List<RectangleF>();

        static bool Visible(VisualElement e) { return e.Appear >= 0 && e.HideStart < 0 && !e.OnScreen; }

        // ------------------------------------------------------------------ boxes at rest (where things end up)

        /// <summary>A point of e where it will rest: its final move, its shrink, then the same for its whole. Spins and
        /// turns are left out (labels follow those while they draw).</summary>
        PointF RestPoint(VisualElement e, PointF p, int depth)
        {
            if (e.Scale != 1)
            {
                PointF c = BaseCenter(e);
                p = new PointF(c.X + (p.X - c.X) * e.Scale, c.Y + (p.Y - c.Y) * e.Scale);
            }
            float ox = e.MoveStart >= 0 ? e.MoveToX : e.OffX, oy = e.MoveStart >= 0 ? e.MoveToY : e.OffY;
            p = new PointF(p.X + ox, p.Y + oy);
            VisualElement parent = depth < 6 && e.Parent != null && e.Parent != e.Id ? Find(e.Parent) : null;
            return parent != null ? RestPoint(parent, p, depth + 1) : p;
        }

        RectangleF RestBounds(VisualElement e)
        {
            RectangleF b = Bounds(e);
            PointF a = RestPoint(e, new PointF(b.Left, b.Top), 0), c = RestPoint(e, new PointF(b.Right, b.Bottom), 0);
            return RectangleF.FromLTRB(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Max(a.X, c.X), Math.Max(a.Y, c.Y));
        }

        /// <summary>An object's whole footprint at rest: its own box and every part in it.</summary>
        RectangleF Extent(VisualElement e) { return Extent(e, 0); }

        RectangleF Extent(VisualElement e, int depth)
        {
            RectangleF r = e.Kind == "arrow" || e.Kind == "text" ? RectangleF.Empty : RestBounds(e);
            if (depth > 5 || string.IsNullOrEmpty(e.Id)) return r;
            foreach (VisualElement c in Elements)
            {
                if (c == e || c.Parent != e.Id || c.OnScreen || c.Kind == "arrow" || c.Kind == "text" || c.HideStart >= 0) continue;
                RectangleF cr = Extent(c, depth + 1);
                if (cr.Width <= 0 && cr.Height <= 0) continue;
                r = r.IsEmpty ? cr : RectangleF.Union(r, cr);
            }
            return r;
        }

        bool IsAncestor(VisualElement a, VisualElement of)
        {
            VisualElement p = of;
            for (int i = 0; i < 7 && p != null && p.Parent != null; i++)
            {
                p = Find(p.Parent);
                if (p == a) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ the layout pass

        void BuildObstacles(double now)
        {
            obstacles.Clear();
            foreach (VisualElement e in Elements)
            {
                if (!Visible(e) || e.Kind == "text") continue;
                if (e.Kind == "line" || e.Kind == "arrow")
                {
                    List<PointF> pts = Outline(e, now);
                    int stepBy = pts.Count > 40 ? 2 : 1;
                    for (int i = stepBy; i < pts.Count; i += stepBy)
                        obstacles.Add(new Obstacle { Seg = true, A = pts[i - stepBy], B = pts[i], E = e, R = RectangleF.FromLTRB(Math.Min(pts[i - stepBy].X, pts[i].X), Math.Min(pts[i - stepBy].Y, pts[i].Y), Math.Max(pts[i - stepBy].X, pts[i].X), Math.Max(pts[i - stepBy].Y, pts[i].Y)) });
                    continue;
                }
                RectangleF b = RestBounds(e);
                if (b.Width <= 0 || b.Height <= 0) continue;
                obstacles.Add(new Obstacle { R = b, E = e });
            }
        }

        /// <summary>Gives every visible label and text its spot, in the order they were written. Runs when something new
        /// is scheduled or hidden, or the board changes size.</summary>
        void Relayout(Graphics g, double now)
        {
            layoutDirty = false;
            layoutK = k;
            BuildObstacles(now);
            placedWords.Clear();
            leaders.Clear();
            foreach (VisualElement e in Elements)
            {
                if (!Visible(e)) continue;
                try
                {
                    if (e.Kind == "text") { if (!string.IsNullOrEmpty(e.Text)) PlaceText(g, e, now); }
                    else if (!string.IsNullOrEmpty(e.Label)) PlaceLabel(g, e, now);
                }
                catch (Exception ex) { DebugLog.Write("visual: layout skipped " + e.Id + ": " + ex.Message); }
            }
        }

        SizeF Measure(Graphics g, string text, float size, bool bold, float wrap)
        {
            Font f = FontFor(size * k, bold);
            SizeF s = wrap > 0 ? g.MeasureString(text, f, (int)Math.Max(40, wrap * k)) : g.MeasureString(text, f);
            return new SizeF(s.Width / k, s.Height / k);
        }

        /// <summary>What putting words at r would cover (0 = nothing). Inside its own shape, the shape and the wholes it
        /// sits in don't count; a part's label may always sit on the whole it belongs to.</summary>
        float Cost(RectangleF r, VisualElement self, bool inside)
        {
            float c = 0;
            if (r.Left < Area.Left || r.Right > Area.Right || r.Top < Area.Top || r.Bottom > Area.Bottom) c += 5000;
            RectangleF rr = RectangleF.Inflate(r, 3, 2);
            foreach (RectangleF w in placedWords) if (w.IntersectsWith(rr)) c += 3000;   // words never cover words if anything else is possible
            foreach (PointF[] l in leaders) if (SegHits(l[0], l[1], rr)) c += 400;       // nor a pointer line already drawn
            foreach (Obstacle o in obstacles)
            {
                if (o.E == self && inside) continue;
                if (IsAncestor(o.E, self)) continue;
                if (o.Seg)
                {
                    if (o.R.IntersectsWith(rr) && SegHits(o.A, o.B, rr)) c += 300;
                    continue;
                }
                if (!o.R.IntersectsWith(rr)) continue;
                RectangleF i = RectangleF.Intersect(o.R, rr);
                c += 250 + i.Width * i.Height * 0.05f;
            }
            return c;
        }

        struct Cand { public RectangleF R; public float Pref; public bool Inside; }

        void PlaceLabel(Graphics g, VisualElement e, double now)
        {
            SizeF sz = Measure(g, e.Label, e.Size, true, 0);
            float w = sz.Width + 12, h = sz.Height + 2;
            bool isObj = e.Kind == "obj", closed;
            RectangleF b;
            PointF refPt;
            if (e.Kind == "arrow" || e.Kind == "line")
            {
                PointF mid = PointAlong(Outline(e, now), 0.5f);
                b = new RectangleF(mid.X - 3, mid.Y - 3, 6, 6);
                refPt = mid;
                closed = false;
            }
            else
            {
                b = isObj ? Extent(e) : RestBounds(e);
                refPt = RestPoint(e, BaseCenter(e), 0);
                closed = e.Kind != "grid" && !isObj;
            }
            string want = e.LabelAt ?? "";
            float cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
            var cands = new List<Cand>();
            Action<float, float, float, bool> add = (x, y, pref, inside) => cands.Add(new Cand { R = new RectangleF(x, y, w, h), Pref = pref, Inside = inside });
            if (closed && b.Width >= w + 8 && b.Height >= h + 6) add(cx - w / 2, cy - h / 2, want == "inside" || want.Length == 0 ? -30 : -10, true);
            float[] gaps = { 5, 16, 30, 50, 76, 110, 150 };
            foreach (float gp in gaps)
            {
                float side = gp;
                add(cx - w / 2, b.Top - gp - h, side + (want == "above" ? -14 : 0), false);
                add(cx - w / 2, b.Bottom + gp, side + (want == "below" ? -14 : 0), false);
                add(b.Left - gp - w, cy - h / 2, side + (want == "left" ? -14 : 0), false);
                add(b.Right + gp, cy - h / 2, side + (want == "right" ? -14 : 0), false);
                add(b.Left, b.Top - gp - h, side + (isObj ? -22 : 4), false);           // a detection tag: above its top-left corner
                add(b.Right - w, b.Top - gp - h, side + 6, false);
                add(b.Left, b.Bottom + gp, side + (isObj ? -10 : 6), false);
                add(b.Right - w, b.Bottom + gp, side + 6, false);
                add(b.Left - gp - w, b.Top - gp - h, side + 10, false);
                add(b.Right + gp, b.Top - gp - h, side + 10, false);
                add(b.Left - gp - w, b.Bottom + gp, side + 10, false);
                add(b.Right + gp, b.Bottom + gp, side + 10, false);
                for (int s = 1; s <= 2; s++)
                {
                    float dx = w * 0.7f * s, dy = h * 1.4f * s, pen = side + 8 * s;
                    add(cx - w / 2 - dx, b.Top - gp - h, pen, false); add(cx - w / 2 + dx, b.Top - gp - h, pen, false);
                    add(cx - w / 2 - dx, b.Bottom + gp, pen, false); add(cx - w / 2 + dx, b.Bottom + gp, pen, false);
                    add(b.Left - gp - w, cy - h / 2 - dy, pen, false); add(b.Left - gp - w, cy - h / 2 + dy, pen, false);
                    add(b.Right + gp, cy - h / 2 - dy, pen, false); add(b.Right + gp, cy - h / 2 + dy, pen, false);
                }
            }
            // a pointer line from a label set apart shouldn't run through other words either
            centreOnly = e.Kind == "arrow" || e.Kind == "line" || (b.Width < 64 && b.Height < 64);
            scoreTarget = b;
            scoreSelf = e;
            Cand best = Pick(cands, e, float.MaxValue);
            float bestScore = Score(best, e);
            if (bestScore >= 200)
            {
                // nowhere free near it: the nearest free place anywhere on the board, with a pointer line
                var far = new List<Cand>();
                for (float y = Area.Top; y + h <= Area.Bottom; y += 16)
                    for (float x = Area.Left; x + w <= Area.Right; x += 20)
                    {
                        var r = new RectangleF(x, y, w, h);
                        far.Add(new Cand { R = r, Pref = 40 + Gap(r, b) });
                    }
                Cand f = Pick(far, e, bestScore);
                if (Score(f, e) < bestScore) best = f;
            }
            scoreTarget = RectangleF.Empty;
            Assign(e, best.R, now, refPt);
            e.SpotInside = best.Inside;
            float gap = Gap(best.R, b);
            e.SpotLeader = !best.Inside && gap > 12;
            e.SpotAnchor = best.Inside ? new PointF(cx, cy) : AnchorFor(b, best.R, centreOnly);
            if (e.SpotLeader) leaders.Add(new[] { LeaderStart(best.R, e.SpotAnchor), e.SpotAnchor });
            placedWords.Add(best.R);
        }

        /// <summary>Where a pointer line lands on its part: the centre of a small part (or a line's middle), else a
        /// little inside the part toward the label, so the dot lands on it and not on its edge.</summary>
        static PointF AnchorFor(RectangleF b, RectangleF label, bool centreOnly)
        {
            if (centreOnly) return new PointF(b.X + b.Width / 2, b.Y + b.Height / 2);
            RectangleF inner = RectangleF.Inflate(b, -b.Width * 0.22f, -b.Height * 0.22f);
            PointF lc = new PointF(label.X + label.Width / 2, label.Y + label.Height / 2);
            return new PointF(Math.Max(inner.Left, Math.Min(inner.Right, lc.X)), Math.Max(inner.Top, Math.Min(inner.Bottom, lc.Y)));
        }

        static PointF LeaderStart(RectangleF label, PointF anchor)
        {
            return new PointF(Math.Max(label.Left, Math.Min(label.Right, anchor.X)), Math.Max(label.Top, Math.Min(label.Bottom, anchor.Y)));
        }

        /// <summary>A text's spot: where it was written if that's free, else the nearest free place; a text too big for
        /// any free place shrinks (to 82%, then 68%) before it's allowed to cover anything.</summary>
        void PlaceText(Graphics g, VisualElement e, double now)
        {
            PointF refPt = RestPoint(e, new PointF(e.X, e.Y), 0);
            Cand best = new Cand();
            float bestCost = float.MaxValue, bestScale = 1;
            foreach (float sc in new[] { 1f, 0.82f, 0.68f })
            {
                float cost;
                Cand c = TextSpot(g, e, refPt, sc, out cost);
                if (cost < bestCost) { best = c; bestCost = cost; bestScale = sc; }
                if (cost <= 0) break;
            }
            e.TextScale = bestScale;
            Assign(e, best.R, now, refPt);
            e.SpotInside = false;
            e.SpotLeader = false;
            placedWords.Add(best.R);
        }

        Cand TextSpot(Graphics g, VisualElement e, PointF refPt, float scale, out float cost)
        {
            SizeF sz = Measure(g, e.Text, e.Size * scale, e.Size >= 24, 460);
            float w = sz.Width + 6, h = sz.Height;
            float hx = e.Align == "left" ? refPt.X : e.Align == "right" ? refPt.X - w : refPt.X - w / 2;
            var home = new RectangleF(hx, refPt.Y - h / 2, w, h);
            // a line that pokes out of the drawing area comes back in first
            home.X = Math.Max(Area.Left, Math.Min(home.X, Area.Right - w));
            home.Y = Math.Max(Area.Top, Math.Min(home.Y, Area.Bottom - h));
            var cands = new List<Cand>();
            cands.Add(new Cand { R = home, Pref = 0 });
            float[] rings = { 14, 28, 46, 70, 100, 140, 190, 250, 320 };
            foreach (float r in rings)
            {
                float[][] dirs = { new[] { 0f, r }, new[] { 0f, -r }, new[] { r, 0f }, new[] { -r, 0f }, new[] { r, r * 0.6f }, new[] { -r, r * 0.6f }, new[] { r, -r * 0.6f }, new[] { -r, -r * 0.6f } };
                foreach (float[] d in dirs)
                {
                    RectangleF c = home; c.Offset(d[0], d[1]);
                    cands.Add(new Cand { R = c, Pref = r * 0.7f });
                }
            }
            Cand best = Pick(cands, e, float.MaxValue);
            float bestScore = Score(best, e);
            if (bestScore >= 200)
            {
                var far = new List<Cand>();
                for (float y = Area.Top; y + h <= Area.Bottom; y += 16)
                    for (float x = Area.Left; x + w <= Area.Right; x += 20)
                    {
                        var r = new RectangleF(x, y, w, h);
                        far.Add(new Cand { R = r, Pref = 30 + Dist(new PointF(r.X + w / 2, r.Y + h / 2), new PointF(home.X + w / 2, home.Y + h / 2)) * 0.7f });
                    }
                Cand f = Pick(far, e, bestScore);
                if (Score(f, e) < bestScore) best = f;
            }
            cost = Cost(best.R, e, false);
            return best;
        }

        // set while a label is being placed: its part's box (for scoring the pointer line), else empty
        RectangleF scoreTarget = RectangleF.Empty;
        VisualElement scoreSelf;
        bool centreOnly;
        readonly List<PointF[]> leaders = new List<PointF[]>();

        float Score(Cand c, VisualElement e)
        {
            float s = Cost(c.R, e, c.Inside) + c.Pref;
            if (!scoreTarget.IsEmpty && !c.Inside && Gap(c.R, scoreTarget) > 12)
            {
                PointF an = AnchorFor(scoreTarget, c.R, centreOnly), from = LeaderStart(c.R, an);
                foreach (RectangleF w in placedWords) if (SegHits(from, an, RectangleF.Inflate(w, 2, 2))) s += 800;
                foreach (Obstacle o in obstacles)
                    if (!o.Seg && o.E != scoreSelf && !IsAncestor(o.E, scoreSelf) && !o.R.Contains(an) && SegHits(from, an, o.R)) s += 60;
            }
            // stay put unless something new is in the way (so words don't hop about while it draws)
            if (!e.Spot.IsEmpty && Math.Abs(e.Spot.X - c.R.X) < 4 && Math.Abs(e.Spot.Y - c.R.Y) < 4) s -= 12;
            return s;
        }

        Cand Pick(List<Cand> cands, VisualElement e, float beat)
        {
            Cand best = cands.Count > 0 ? cands[0] : new Cand();
            float bs = float.MaxValue;
            foreach (Cand c in cands)
            {
                // cheap check first: the preference alone can't win
                if (c.Pref - 12 >= bs) continue;
                float s = Score(c, e);
                if (s < bs) { bs = s; best = c; }
            }
            return best;
        }

        void Assign(VisualElement e, RectangleF r, double now, PointF refPt)
        {
            bool moved = !e.Spot.IsEmpty && (Math.Abs(e.Spot.X - r.X) > 1 || Math.Abs(e.Spot.Y - r.Y) > 1);
            if (moved && e.Appear >= 0 && now > e.Appear) { e.SpotFrom = SpotNow(e, now); e.SpotAt = now; }
            else if (e.Spot.IsEmpty) { e.SpotFrom = RectangleF.Empty; e.SpotAt = -1; }
            e.Spot = r;
            e.SpotRef = refPt;
        }

        /// <summary>The spot as drawn now: gliding for a moment when the layout moved it.</summary>
        RectangleF SpotNow(VisualElement e, double now)
        {
            if (e.SpotFrom.IsEmpty || e.SpotAt < 0 || now >= e.SpotAt + 0.35) return e.Spot;
            float t = (float)Ease((now - e.SpotAt) / 0.35);
            RectangleF a = e.SpotFrom, b = e.Spot;
            return new RectangleF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Width + (b.Width - a.Width) * t, a.Height + (b.Height - a.Height) * t);
        }

        /// <summary>How far e has moved from where its words were placed (it's mid-move, or turning about a hinge).</summary>
        PointF Displacement(VisualElement e, double now, List<PointF> outline)
        {
            PointF at;
            if (e.Kind == "arrow" || e.Kind == "line") at = PointAlong(outline ?? Outline(e, now), 0.5f);
            else if (e.Kind == "text") at = PlaceAt(e, new PointF(e.X, e.Y), now, 0);
            else at = PlaceAt(e, BaseCenter(e), now, 0);
            return new PointF(at.X - e.SpotRef.X, at.Y - e.SpotRef.Y);
        }

        /// <summary>Words from earlier steps step back a little; a check hides the names it's asking about.</summary>
        double LabelAlpha(VisualElement e, double now)
        {
            double a = 1;
            if (!InQuiz && Current >= 0 && e.Step < Current) a = 0.78;
            return a * QuizLabelAlpha(e, now);
        }

        /// <summary>For checks (VisualTest.cs): every word on the board that overlaps another word, a shape it doesn't
        /// belong to, or a line; and any two objects whose boxes overlap. Empty when the board is clean.</summary>
        public string LayoutReport()
        {
            var sb = new System.Text.StringBuilder();
            var words = new List<VisualElement>();
            foreach (VisualElement e in Elements) if (Visible(e) && !e.Spot.IsEmpty && (e.Kind == "text" || !string.IsNullOrEmpty(e.Label))) words.Add(e);
            int bad = 0;
            foreach (VisualElement e in words)
            {
                placedWords.Clear();
                leaders.Clear();
                foreach (VisualElement o in words)
                {
                    if (o == e) continue;
                    placedWords.Add(o.Spot);
                    if (o.SpotLeader) leaders.Add(new[] { LeaderStart(o.Spot, o.SpotAnchor), o.SpotAnchor });
                }
                float c = Cost(e.Spot, e, e.SpotInside);
                if (c > 0) { bad++; sb.Append("overlap: ").Append(e.Kind).Append(' ').Append(e.Id).Append(" \"").Append(e.Kind == "text" ? e.Text : e.Label).Append("\" cost ").Append(c.ToString("0")).Append("\r\n"); }
            }
            var tops = new List<VisualElement>();
            foreach (VisualElement e in Elements) if (Visible(e) && (e.Kind == "obj" || (e.Parent == null && e.Kind != "line" && e.Kind != "arrow" && e.Kind != "text" && e.Kind != "mark"))) tops.Add(e);
            for (int i = 0; i < tops.Count; i++)
                for (int j = i + 1; j < tops.Count; j++)
                    if (tops[i].Kind == "obj" || tops[j].Kind == "obj")
                    {
                        RectangleF a = Extent(tops[i]), b = Extent(tops[j]);
                        if (a.IntersectsWith(b)) { bad++; sb.Append("objects overlap: ").Append(tops[i].Id).Append(" / ").Append(tops[j].Id).Append("\r\n"); }
                    }
            sb.Insert(0, words.Count + " words placed, " + bad + " problems\r\n");
            foreach (VisualElement e in words)
                sb.Append("  ").Append(e.Id).Append(e.SpotInside ? " inside" : e.SpotLeader ? " pointer" : " beside").Append(" at ").Append(e.Spot.X.ToString("0")).Append(',').Append(e.Spot.Y.ToString("0")).Append("\r\n");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ geometry helpers

        static float Gap(RectangleF a, RectangleF b)
        {
            float dx = Math.Max(0, Math.Max(a.Left - b.Right, b.Left - a.Right));
            float dy = Math.Max(0, Math.Max(a.Top - b.Bottom, b.Top - a.Bottom));
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        static PointF PointAlong(List<PointF> pts, float frac)
        {
            if (pts == null || pts.Count == 0) return new PointF(BoardW / 2, BoardH / 2);
            if (pts.Count == 1) return pts[0];
            float total = 0;
            for (int i = 1; i < pts.Count; i++) total += Dist(pts[i - 1], pts[i]);
            float want = total * frac, got = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                float seg = Dist(pts[i - 1], pts[i]);
                if (got + seg >= want && seg > 0)
                {
                    float t = (want - got) / seg;
                    return new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * t, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * t);
                }
                got += seg;
            }
            return pts[pts.Count - 1];
        }

        /// <summary>True when the segment a-b touches the rectangle.</summary>
        static bool SegHits(PointF a, PointF b, RectangleF r)
        {
            if (r.Contains(a) || r.Contains(b)) return true;
            PointF tl = new PointF(r.Left, r.Top), tr = new PointF(r.Right, r.Top), bl = new PointF(r.Left, r.Bottom), br = new PointF(r.Right, r.Bottom);
            return Cross(a, b, tl, tr) || Cross(a, b, tr, br) || Cross(a, b, br, bl) || Cross(a, b, bl, tl);
        }

        static bool Cross(PointF p1, PointF p2, PointF p3, PointF p4)
        {
            float d1 = Side(p3, p4, p1), d2 = Side(p3, p4, p2), d3 = Side(p1, p2, p3), d4 = Side(p1, p2, p4);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        static float Side(PointF a, PointF b, PointF p) { return (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X); }

        /// <summary>Where e is right now (board units), with all its parts: what a check's box goes round.</summary>
        RectangleF BoxNow(VisualElement e, double now) { return BoxNow(e, now, 0); }

        RectangleF BoxNow(VisualElement e, double now, int depth)
        {
            RectangleF r = RectangleF.Empty;
            if (e.Kind == "text")
            {
                if (!e.Spot.IsEmpty) { r = SpotNow(e, now); PointF d = Displacement(e, now, null); r.Offset(d); }
            }
            else if (e.Kind == "obj" || e.Kind == "grid")
            {
                RectangleF b = Bounds(e);
                PointF a = PlaceAt(e, new PointF(b.Left, b.Top), now, 0), c = PlaceAt(e, new PointF(b.Right, b.Bottom), now, 0);
                r = RectangleF.FromLTRB(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Max(a.X, c.X), Math.Max(a.Y, c.Y));
            }
            else
            {
                List<PointF> o = Outline(e, now);
                if (o.Count > 0) r = RectangleF.FromLTRB(o.Min(p => p.X), o.Min(p => p.Y), o.Max(p => p.X), o.Max(p => p.Y));
            }
            if (depth < 5 && !string.IsNullOrEmpty(e.Id))
                foreach (VisualElement c in Elements)
                {
                    if (c == e || c.Parent != e.Id || !Visible(c) || c.Kind == "arrow") continue;
                    RectangleF cr = BoxNow(c, now, depth + 1);
                    if (cr.Width <= 0 && cr.Height <= 0) continue;
                    r = r.IsEmpty ? cr : RectangleF.Union(r, cr);
                }
            return r;
        }

        // ------------------------------------------------------------------ drawing the layout's marks

        /// <summary>A thin line from a label (pixels) to the dot on its part.</summary>
        void DrawLeader(Graphics g, RectangleF label, PointF anchor, Color col, double alpha)
        {
            PointF from = new PointF(Math.Max(label.Left, Math.Min(label.Right, anchor.X)), Math.Max(label.Top, Math.Min(label.Bottom, anchor.Y)));
            Color c = Mix(col, Ink, 0.4);
            using (var pen = new Pen(A(c, 0.7 * alpha), Math.Max(1.2f, 1.6f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(pen, from, anchor);
            float r = Math.Max(2.6f, 3.6f * k);
            using (var br = new SolidBrush(A(Paper, alpha))) g.FillEllipse(br, anchor.X - r - 1.2f, anchor.Y - r - 1.2f, 2 * r + 2.4f, 2 * r + 2.4f);
            using (var br = new SolidBrush(A(c, alpha))) g.FillEllipse(br, anchor.X - r, anchor.Y - r, 2 * r, 2 * r);
        }

        /// <summary>Corner marks round a box (pixels), the way a detector frames what it found.</summary>
        void Brackets(Graphics g, RectangleF r, Color col, double alpha, float width, bool full)
        {
            if (alpha <= 0.01 || r.Width < 2 || r.Height < 2) return;
            using (var pen = new Pen(A(col, alpha), width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (full)
                {
                    using (GraphicsPath p = RoundedPath(r, 8 * k)) g.DrawPath(pen, p);
                    return;
                }
                float len = Math.Min(Math.Min(r.Width, r.Height) * 0.3f, 22 * k);
                g.DrawLines(pen, new[] { new PointF(r.Left, r.Top + len), new PointF(r.Left, r.Top), new PointF(r.Left + len, r.Top) });
                g.DrawLines(pen, new[] { new PointF(r.Right - len, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Top + len) });
                g.DrawLines(pen, new[] { new PointF(r.Right, r.Bottom - len), new PointF(r.Right, r.Bottom), new PointF(r.Right - len, r.Bottom) });
                g.DrawLines(pen, new[] { new PointF(r.Left + len, r.Bottom), new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Bottom - len) });
            }
        }

        /// <summary>An object: faint corner marks round everything in it, and its name on a tag at its top-left.</summary>
        void DrawObjTag(Graphics g, VisualElement e, double now, double alpha, Color col)
        {
            if (alpha <= 0.01) return;
            Color c = e.Color == "ink" || e.Color == "black" ? Ink : Mix(col, Ink, 0.18);
            RectangleF box = BoxNow(e, now);
            if (!InQuiz && box.Width > 0)
            {
                RectangleF pb = RectangleF.Inflate(new RectangleF(Px(box.Location), new SizeF(box.Width * k, box.Height * k)), 7 * k, 7 * k);
                Brackets(g, pb, Mix(c, Paper, 0.35), 0.5 * alpha * (Current >= 0 && e.Step < Current ? 0.7 : 1), Math.Max(1.4f, 2.2f * k), false);
            }
            double la = alpha * QuizLabelAlpha(e, now);
            if (string.IsNullOrEmpty(e.Label) || e.Spot.IsEmpty || la <= 0.01) return;
            RectangleF r = SpotNow(e, now);
            PointF d = Displacement(e, now, null);
            r.Offset(d);
            RectangleF pr = new RectangleF(Px(r.Location), new SizeF(r.Width * k, r.Height * k));
            if (e.SpotLeader) DrawLeader(g, pr, Px(new PointF(e.SpotAnchor.X + d.X, e.SpotAnchor.Y + d.Y)), c, la);
            using (GraphicsPath p = RoundedPath(RectangleF.Inflate(pr, -1 * k, -1 * k), 6 * k))
            using (var br = new SolidBrush(A(c, 0.94 * la))) g.FillPath(br, p);
            using (var br = new SolidBrush(A(Light(c) ? Ink : Color.White, la)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(e.Label, FontFor(e.Size * k, true), br, new RectangleF(pr.X - 2, pr.Y, pr.Width + 4, pr.Height), sf);
        }
    }
}
