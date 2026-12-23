// ClaudeApp.cs - Mothball messages the Claude desktop app (the owner: "figure out a way to get bestie to be able to message
// claude desktop directly"). C# 5 only.
//   - Sent: the message runs through the Claude Code CLI on their subscription (claude -p --session-id <new id>, normal
//     permission mode: it can read and answer, and anything that needs a yes waits for them in the app), then
//     claude://resume?session=<id> imports that finished conversation into the app's Code tab and opens it, so they can
//     keep going there. Mothball says the answer.
//   - Typed: when the CLI can't run it (signed out, not installed, failed), claude://code/new?q=<message>&folder=<dir>
//     opens a new Code session in the app with the message typed in, and they press enter.
// Both deep links come from the app's own URL handler (claude.exe registers claude://).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Bestie
{
    internal sealed partial class AssistantTools
    {
        const int ClaudeAppMaxChars = 8000;
        const int ClaudeAppTimeoutMinutes = 20;
        static int claudeAppRunning;

        static Dictionary<string, object> ClaudeAppDef()
        {
            return Tool("message_claude_app", "send a message to the claude desktop app on this pc (its code tab): a new conversation that shows up in the app's "
                + "sidebar, answered on their claude subscription. use it when they say 'tell / ask / message claude desktop', 'send this to the claude app', "
                + "'put this in claude'. it runs in the background: you'll say claude's answer when it comes, and the conversation opens in the app so they "
                + "can keep going there. (for a coding job claude should just go do, delegate_to_claude still fits.)", R("message"),
                P("message", "string", "the message for claude, in full, in their words (fix obvious speech-to-text slips)"),
                P("project", "string", "an existing project's folder name if it's about one of theirs (claude opens there); empty otherwise"));
        }

        AssistantToolResult MessageClaudeApp(Dictionary<string, object> a)
        {
            string message = (Json.Str(a, "message") ?? "").Trim();
            if (message.Length < 2) return new AssistantToolResult("what should i tell claude?");
            if (message.Length > ClaudeAppMaxChars) message = message.Substring(0, ClaudeAppMaxChars);
            string project = (Json.Str(a, "project") ?? "").Trim();
            string dir = project.Length > 0 ? ExistingProject(project) : null;
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (dir == null) dir = downloads;
            string prompt = message + "\n\n(Sent to you from Bestie, the user's desktop assistant, on their behalf.)";
            string name = "bestie: " + OpenAIClient.Trunc(JobTitle(message), 40);
            if (DryRun) { lock (DryRunLog) DryRunLog.Add("claude-app " + dir + " :: " + prompt); return new AssistantToolResult("sent."); }
            if (Interlocked.CompareExchange(ref claudeAppRunning, 1, 0) != 0)
                return new AssistantToolResult("a message to the claude app is still waiting on its answer. tell them to give it a moment.");

            string exe = FindClaude();
            new Thread(delegate()
            {
                try
                {
                    ClaudeAppOutcome o = SendToClaudeApp(exe, prompt, dir, name);
                    if (o.Sent)
                    {
                        Journal.Add("i sent a message to the claude app: " + OpenAIClient.Trunc(message, 120));
                        string reply = System.Text.RegularExpressions.Regex.Replace(o.Reply ?? "", @"\s+", " ").Trim();
                        module.Announce(reply.Length > 0 ? "claude says: " + OpenAIClient.Trunc(reply, 280) : "claude answered. it's open in the claude app.");
                    }
                    else
                    {
                        Journal.Add("i typed a message into the claude app for them: " + OpenAIClient.Trunc(message, 120));
                        module.Announce(o.SignedOut
                            ? "it's typed into the claude app, just hit enter. (claude's command-line sign-in expired; run claude auth login once and i can send them myself.)"
                            : "it's typed into the claude app, just hit enter.");
                    }
                }
                catch (Exception ex) { DebugLog.Write("claude app: " + ex.Message); module.Announce("couldn't get that to the claude app: " + ex.Message); }
                finally { Interlocked.Exchange(ref claudeAppRunning, 0); }
            }) { IsBackground = true, Name = "bestie-claude-app" }.Start();

            string where = string.Equals(dir, downloads, StringComparison.OrdinalIgnoreCase) ? "" : " (in " + Path.GetFileName(dir.TrimEnd('\\')) + ")";
            return new AssistantToolResult("sending it to the claude app" + where + ". it runs in the background: you'll announce claude's answer and the conversation "
                + "opens in the app (or, if claude can't send it right now, it's typed into the app for them to hit enter). tell them that in one short sentence.",
                "to the claude app: " + OpenAIClient.Trunc(message, 60), null);
        }

        sealed class ClaudeAppOutcome { public bool Sent, SignedOut; public string Reply, SessionId; }

        /// <summary>Blocking: runs the message through the CLI and opens the conversation in the app, or types it into a new
        /// session in the app when that can't work.</summary>
        static ClaudeAppOutcome SendToClaudeApp(string exe, string prompt, string dir, string name)
        {
            var o = new ClaudeAppOutcome();
            string problem = exe == null ? "claude code isn't installed (no claude.exe)" : null;
            if (exe != null)
            {
                string id = Guid.NewGuid().ToString();
                Dictionary<string, object> res = RunClaudeHeadless(exe, prompt, dir, id, name, out problem);
                string result = res != null ? Json.Str(res, "result") ?? "" : "";
                if (res != null && !Json.Bool(res, "is_error", false))
                {
                    o.Sent = true; o.SessionId = id; o.Reply = result;
                    OpenClaudeLink("claude://resume?session=" + id);
                    DebugLog.Write("claude app: sent, session " + id + " in " + dir + ", " + result.Length + " chars back");
                    return o;
                }
                if (res != null) problem = result.Length > 0 ? result : "claude said it failed";
                o.SignedOut = problem != null && System.Text.RegularExpressions.Regex.IsMatch(problem, @"authenticat|oauth|log ?in|sign ?in|credential", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            DebugLog.Write("claude app: couldn't send (" + OpenAIClient.Trunc(problem ?? "?", 160) + "), typing it into a new session instead");
            OpenClaudeLink("claude://code/new?q=" + Uri.EscapeDataString(prompt) + "&folder=" + Uri.EscapeDataString(dir));
            return o;
        }

        /// <summary>claude -p with the prompt on stdin. The parsed result JSON, or null with why.</summary>
        static Dictionary<string, object> RunClaudeHeadless(string exe, string prompt, string dir, string id, string name, out string problem)
        {
            problem = null;
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = "-p --session-id " + id + " --output-format json --permission-mode default -n " + Quote(name),
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            // their subscription, not an api key; and none of a parent claude session's settings (when bestie was started from one)
            foreach (string k in new ArrayList(psi.EnvironmentVariables.Keys))
            {
                string u = k.ToUpperInvariant();
                if (u == "CLAUDECODE" || u.StartsWith("CLAUDE_CODE_") || u == "ANTHROPIC_API_KEY" || u == "NODEFAULTCURRENTDIRECTORYINEXEPATH")
                    psi.EnvironmentVariables.Remove(k);
            }
            var outSb = new StringBuilder();
            var errSb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (outSb) outSb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                byte[] bytes = new UTF8Encoding(false).GetBytes(prompt);
                p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                p.StandardInput.Close();
                if (!p.WaitForExit(ClaudeAppTimeoutMinutes * 60 * 1000))
                {
                    try { p.Kill(); } catch { }
                    problem = "claude took longer than " + ClaudeAppTimeoutMinutes + " minutes";
                    return null;
                }
                p.WaitForExit();   // let the output readers finish
            }
            string json;
            lock (outSb) json = outSb.ToString().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("{"));
            if (json != null) { try { return Json.Obj(json); } catch { } }
            string err;
            lock (errSb) err = errSb.ToString().Trim();
            problem = err.Length > 0 ? OpenAIClient.Trunc(err, 300) : "claude gave no answer";
            return null;
        }

        static void OpenClaudeLink(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}
