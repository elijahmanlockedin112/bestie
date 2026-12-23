// The page YouTube turns into. Shows where you were headed and, the moment Bestie gives a pass,
// takes you there.
const at = location.href.indexOf("?from=");
const from = at >= 0 ? location.href.slice(at + 6) : "";
const tried = document.getElementById("tried");
const pass = document.getElementById("pass");

let target = "https://www.youtube.com/";
if (/^https?:\/\//i.test(from)) {
  target = from;
  tried.textContent = "You tried: " + from.slice(0, 200);
  tried.hidden = false;
}

function check() {
  chrome.runtime.sendMessage({ type: "youtube-pass" }, (r) => {
    if (chrome.runtime.lastError || !r) return;
    if (r.until > Date.now()) {
      const end = new Date(r.until).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
      pass.textContent = r.weekend ? "It's the weekend. YouTube's open. Taking you there…" : "Bestie said yes. Open until " + end + ". Taking you there…";
      pass.hidden = false;
      setTimeout(() => location.replace(target), 900);
    }
  });
}

check();
setInterval(check, 2000);
