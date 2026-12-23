// VisualTest.cs - renders a saved visual program (.state\visuals\*.jsonl) to a PNG without a window or a model call,
// with a report of anything on the board that overlaps, so the layout can be checked for free:
//   Bestie.exe --visualpng <program.jsonl> <out.png> [explain | quiz:<n>:<ask|hover|wrong|right|end>]
// C# 5 only.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace Bestie
{
    internal static class VisualTest
    {
        public static void Render(string program, string outPng, string mode)
        {
            var scene = new VisualScene();
            var log = new StringBuilder();
            foreach (string line in File.ReadAllLines(program, Encoding.UTF8))
                if (line.Trim().Length > 0 && !scene.AddLine(line)) log.Append("skipped line: ").Append(OpenAIClient.Trunc(line, 100)).Append("\r\n");
            scene.Ended = true;
            var bounds = new Rectangle(0, 0, 1920, 1080);
            var work = new Rectangle(0, 0, 1920, 1032);
            var screenRect = new RectangleF(0, 0, bounds.Width, bounds.Height);
            using (var scratch = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb))
            using (Graphics sg = Graphics.FromImage(scratch))
            {
                // play it step by step, drawing as it goes (the layout runs inside Draw, like on screen)
                double t = 0.5;
                scene.Shown = 0;
                for (int i = 0; i < scene.Steps.Count; i++)
                {
                    scene.Current = i;
                    scene.Steps[i].Start = t;
                    scene.Schedule(t);
                    for (double f = 0; f < 3; f += 0.5) scene.Draw(sg, scene.PlaceBoard(bounds, work, 1700), screenRect, t + f);
                    t = Math.Max(t + 3, scene.Steps[i].LastItemAt + 2);
                }
                scene.Done = true;
                mode = (mode ?? "explain").ToLowerInvariant();
                if (mode.StartsWith("quiz"))
                {
                    string[] parts = mode.Split(':');
                    int n = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                    string state = parts.Length > 2 ? parts[2] : "ask";
                    if (!scene.StartQuiz()) log.Append("no usable checks\r\n");
                    else
                    {
                        for (int i = 0; i <= n && i < scene.Checks.Count; i++)
                        {
                            if (i == 0) scene.StartCheck(0, t); else { scene.Skip(t); scene.Next(t); }
                            t += 0.5;
                        }
                        scene.Draw(sg, scene.PlaceBoard(bounds, work, 1700), screenRect, t);
                        VisualCheck c = scene.Checks[Math.Min(n, scene.Checks.Count - 1)];
                        string ans = c.Kind == "tap" ? "id:" + c.Answer[0] : c.Kind == "choice" ? "opt:" + c.AnswerIndex : null;
                        string miss = null;
                        if (c.Kind == "tap") foreach (string id in c.Targets) if (!c.Answer.Contains(id)) { miss = "id:" + id; break; }
                        if (c.Kind == "choice") miss = "opt:" + ((c.AnswerIndex + 1) % c.Options.Count);
                        if (state == "hover") scene.HoverKey = ans;
                        else if (state == "wrong" && miss != null) Pick(scene, miss, t);
                        else if (state == "right" && ans != null) Pick(scene, ans, t);
                        else if (state == "end") { while (scene.Phase != "end") { scene.Skip(t); scene.Next(t); } }
                        log.Append("check ").Append(n + 1).Append(" of ").Append(scene.Checks.Count).Append(" (").Append(c.Kind).Append("), phase ").Append(scene.Phase)
                            .Append(": ").Append(scene.Feedback).Append("\r\n");
                    }
                    t += 3;
                }
                else t += 4;
                // settle the board's growth, then the final frame
                for (int i = 0; i < 3; i++) scene.Draw(sg, scene.PlaceBoard(bounds, work, 1700), screenRect, t);
                using (var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(46, 52, 62));
                        scene.Draw(g, scene.PlaceBoard(bounds, work, 1700), screenRect, t);
                    }
                    bmp.Save(outPng, ImageFormat.Png);
                }
            }
            log.Append(scene.LayoutReport());
            File.WriteAllText(outPng + ".txt", log.ToString());
            scene.Dispose();
        }

        static void Pick(VisualScene scene, string key, double t)
        {
            if (key.StartsWith("id:")) scene.PickTarget(key.Substring(3), t);
            else if (key.StartsWith("opt:")) scene.Choose(int.Parse(key.Substring(4)), t);
        }
    }
}
