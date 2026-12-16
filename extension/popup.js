// Sesame popup. Talks only to the Sesame app on this PC (native messaging); no network.
// Fills only on a click, only the top frame, only when the page is still the same origin.
"use strict";

const HOST = "dev.malthen.sesame";
const tr = (navigator.language || "").toLowerCase().startsWith("tr");
const T = (en, trText) => (tr ? trText : en);

const $ = (id) => document.getElementById(id);
let tab = null;
let origin = "";

function ask(message) {
  return new Promise((resolve) => {
    chrome.runtime.sendNativeMessage(HOST, message, (reply) => {
      if (chrome.runtime.lastError || !reply) resolve({ ok: false, error: "noApp" });
      else resolve(reply);
    });
  });
}

function status(text, problem = false) {
  $("status").textContent = text;
  $("status").classList.toggle("problem", problem);
}

function explain(r) {
  if (r.error === "noApp") return T("Sesame not found. Open it once, then try again.", "Sesame bulunamadı. Bir kez aç, sonra tekrar dene.");
  if (r.locked) return T("Sesame is locked. Unlock it, then try again.", "Sesame kilitli. Kilidi aç, tekrar dene.");
  if (r.error === "notPaired") return T("Confirm in Sesame, then try again.", "Sesame'de onayla, tekrar dene.");
  if (r.error === "declined") return T("Cancelled.", "İptal edildi.");
  if (r.error === "notForThisSite") return T("Not for this site.", "Bu siteye ait değil.");
  if (r.error === "insecure") return T("Not a secure page (no HTTPS).", "Güvenli sayfa değil (HTTPS yok).");
  return T("Didn't work. Try again.", "Olmadı. Tekrar dene.");
}

async function load() {
  $("save").textContent = T("Save", "Kaydet");
  $("generate").textContent = T("New password", "Yeni parola");
  $("retry").textContent = T("Try again", "Tekrar dene");
  $("trust").textContent = T("Offline · stays on this PC", "Çevrimdışı · bu bilgisayarda kalır");
  $("logins").replaceChildren();
  $("retry").hidden = true;

  [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  let url;
  try { url = new URL(tab.url); } catch { url = null; }
  if (!url || !/^https?:$/.test(url.protocol)) {
    status(T("Open a website first.", "Önce bir site aç."));
    $("save").disabled = $("generate").disabled = true;
    return;
  }
  origin = url.origin;
  $("host").textContent = url.hostname.replace(/^www\./, "");

  status(T("Looking…", "Bakılıyor…"));
  // A password typed on the page but not yet saved: make Save the obvious next step.
  let typed = null;
  try {
    const [res] = await chrome.scripting.executeScript({ target: { tabId: tab.id, frameIds: [0] }, func: readPage, args: [origin] });
    typed = res && res.result;
  } catch { /* pages like the Web Store can't be read; the rest still works */ }
  $("save").classList.toggle("primary", !!typed);
  if (typed) $("save").textContent = T("Save this login", "Bu girişi kaydet");
  const r = await ask({ type: "query", url: tab.url });
  if (!r.ok) {
    status(explain(r), true);
    $("retry").hidden = false;
    return;
  }
  if (r.insecure) { status(explain({ error: "insecure" }), true); $("save").disabled = $("generate").disabled = true; return; }
  if (r.logins.length === 0) {
    status(typed ? T("Not saved yet. Save it to Sesame?", "Henüz kayıtlı değil. Sesame'e kaydedilsin mi?") : T("No login saved here.", "Burada kayıtlı giriş yok."));
    if (typed) $("save").focus();
    return;
  }
  status("");
  for (const l of r.logins) {
    const li = document.createElement("li");
    const b = document.createElement("button");
    b.type = "button";
    const initial = document.createElement("span");
    initial.className = "initial";
    initial.textContent = (l.title || "•").charAt(0).toUpperCase();
    initial.style.background = tileColor(l.title || "");
    const lines = document.createElement("span");
    lines.className = "lines";
    const t = document.createElement("span"); t.className = "title"; t.textContent = l.title;
    const u = document.createElement("span"); u.className = "user"; u.textContent = l.username || "—";
    lines.append(t, u);
    b.append(initial, lines);
    if (l.critical) { const k = document.createElement("span"); k.className = "lock"; k.textContent = "Hello"; b.append(k); }
    b.addEventListener("click", () => fill(l.id));
    li.append(b);
    $("logins").append(li);
  }
  $("logins").querySelector("button")?.focus();
}

// Same steady per-site colour as the app's list.
function tileColor(name) {
  const hues = [174, 200, 222, 262, 320, 350, 18, 36, 140, 96];
  let h = 23;
  for (const c of name.toLowerCase()) h = (h * 31 + c.charCodeAt(0)) | 0;
  const hue = hues[(h >>> 0) % hues.length];
  return `linear-gradient(135deg, hsl(${hue} 50% 52%), hsl(${hue} 55% 36%))`;
}

async function fill(id) {
  status(T("Filling…", "Dolduruluyor…"));
  const r = await ask({ type: "fill", id, url: tab.url });
  if (!r.ok) { status(explain(r), true); return; }
  const [res] = await chrome.scripting.executeScript({
    target: { tabId: tab.id, frameIds: [0] },
    func: fillPage,
    args: [r.username, r.password, origin],
  });
  if (res?.result === "ok") window.close();
  else status(res?.result === "origin" ? T("The page changed. Try again.", "Sayfa değişti. Tekrar dene.")
                                       : T("No login form here.", "Burada giriş formu yok."), true);
}

async function saveLogin() {
  const [res] = await chrome.scripting.executeScript({ target: { tabId: tab.id, frameIds: [0] }, func: readPage, args: [origin] });
  const got = res?.result;
  if (!got || !got.password) { status(T("Type your login on the page first.", "Önce sayfada giriş bilgilerini yaz."), true); return; }
  status(T("Confirm in Sesame…", "Sesame'de onayla…"));
  const r = await ask({ type: "save", url: tab.url, username: got.username, password: got.password });
  if (r.ok) status(r.updated ? T("Updated.", "Güncellendi.") : T("Saved.", "Kaydedildi."));
  else status(explain(r), true);
}

async function generate() {
  const r = await ask({ type: "generate" });
  if (!r.ok) { status(explain(r), true); return; }
  const [res] = await chrome.scripting.executeScript({ target: { tabId: tab.id, frameIds: [0] }, func: fillNewPassword, args: [r.password, origin] });
  if (res?.result === "ok") status(T("Password filled. Sign up, then Save.", "Parola yazıldı. Kaydol, sonra Kaydet."));
  else status(T("No password field here.", "Burada parola alanı yok."), true);
}

// ── Runs inside the page (must be self-contained) ──────────────────────────

function fillPage(username, password, expectedOrigin) {
  if (location.origin !== expectedOrigin) return "origin";
  const visible = (el) => {
    const r = el.getBoundingClientRect(), s = getComputedStyle(el);
    return r.width > 2 && r.height > 2 && s.visibility !== "hidden" && s.display !== "none" && Number(s.opacity) > 0.1 && !el.disabled && !el.readOnly;
  };
  const set = (el, v) => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(el, v);
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
  };
  const inputs = [...document.querySelectorAll("input")].filter(visible);
  const pw = inputs.find((i) => i.type === "password");
  const texts = inputs.filter((i) => ["text", "email", "tel", ""].includes(i.type));
  let user = null;
  if (pw) user = texts.filter((i) => i.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING).pop() || null;
  else user = texts.find((i) => /username|email/.test(i.autocomplete) || i.type === "email" || /user|mail|login|kullan|eposta/i.test(i.name + i.id)) || null;
  if (user && username) set(user, username);
  if (pw) set(pw, password);
  return pw || user ? "ok" : "nofield";
}

function readPage(expectedOrigin) {
  if (location.origin !== expectedOrigin) return null;
  const inputs = [...document.querySelectorAll("input")];
  const pw = inputs.find((i) => i.type === "password" && i.value);
  if (!pw) return null;
  const user = inputs.filter((i) => ["text", "email", "tel", ""].includes(i.type) && i.value && (i.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING)).pop();
  return { username: user ? user.value : "", password: pw.value };
}

function fillNewPassword(password, expectedOrigin) {
  if (location.origin !== expectedOrigin) return "origin";
  const fields = [...document.querySelectorAll("input[type=password]")].filter((el) => {
    const r = el.getBoundingClientRect();
    return r.width > 2 && r.height > 2 && !el.disabled && !el.readOnly;
  });
  // Sign-up and change-password forms: fill the new-password fields, leave a "current password" field alone.
  const targets = fields.filter((f) => f.autocomplete !== "current-password");
  for (const el of targets) {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(el, password);
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
  }
  return targets.length ? "ok" : "nofield";
}

$("save").addEventListener("click", saveLogin);
$("generate").addEventListener("click", generate);
$("retry").addEventListener("click", load);
load();
