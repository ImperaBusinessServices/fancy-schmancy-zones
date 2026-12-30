/* Counts visits and downloads on the Fancy Schmancy Zones page. No cookies, no outside library.
 * It sends: that the page was opened, how long it was on screen, where the visitor came from
 * (search, social, a link), and clicks on Download, GitHub and Impera. It never breaks the page.
 * The server accepts only the exact labels below; change them in fsz-collector.py too. */
(function () {
  "use strict";
  var ENDPOINT = "https://web-analytics.imperabusinessservices.com/scollect-fsz";
  if (location.hostname !== "imperabusinessservices.github.io") return;   // previews and copies are not counted

  function rid() {
    var s = "";
    while (s.length < 16) s += Math.random().toString(36).slice(2);
    return s.slice(0, 16);
  }
  // Kept in the browser so a returning visitor counts once. Private windows get a one-visit id.
  function keep(store, key) {
    try {
      var v = window[store].getItem(key);
      if (!/^[a-z0-9]{8,40}$/.test(v || "")) { v = rid(); window[store].setItem(key, v); }
      return v;
    } catch (e) { return rid(); }
  }
  var vid = keep("localStorage", "fsz-visitor"), sid = keep("sessionStorage", "fsz-visit");

  function channel() {
    try {
      var q = new URLSearchParams(location.search), has = function (k) { return (q.get(k) || "").trim().toLowerCase(); };
      if (has("gclid") || has("gbraid") || has("wbraid")) return "google-cpc";
      var med = has("utm_medium"), src = has("utm_source");
      if (/cp[cv]|ppc|paid/.test(med)) return /goog|adwords/.test(src) ? "google-cpc" : /face|fb|meta|insta/.test(src) ? "meta-cpc" : "paid";
      if (med === "email") return "email";
      if (med.indexOf("social") > -1 || has("fbclid")) return "social";
      if (med) return "referral";
      if (!document.referrer) return "direct";
      var h = new URL(document.referrer).hostname.toLowerCase();
      if (h === location.hostname) return "direct";
      if (/(^|\.)(google|bing|duckduckgo|yahoo|ecosia|baidu|yandex)\.|search\.brave/.test(h)) return "organic";
      if (/(^|\.)(facebook|instagram|twitter|linkedin|reddit|pinterest|tiktok|youtube)\.|(^|\.)(t\.co|x\.com|fb\.com|lnkd\.in|youtu\.be)$/.test(h)) return "social";
      return "referral";
    } catch (e) { return "direct"; }
  }

  function send(typ, label, dwell) {
    try {
      var body = JSON.stringify({ site: "fsz", typ: typ, label: label || "", dwell: dwell || 0, vid: vid, sid: sid,
        ets: Date.now(), path: location.pathname, ref: (document.referrer || "").slice(0, 300) });
      if (navigator.sendBeacon) navigator.sendBeacon(ENDPOINT, body);
      else fetch(ENDPOINT, { method: "POST", body: body, keepalive: true, mode: "no-cors" }).catch(function () {});
    } catch (e) { /* counting must never get in the way */ }
  }

  send("pageview", "chan:" + channel());

  var seen = 0, since = document.visibilityState === "visible" ? Date.now() : 0;
  function pause() { if (since) { seen += Date.now() - since; since = 0; } }
  document.addEventListener("visibilitychange", function () {
    if (document.visibilityState === "hidden") pause(); else since = Date.now();
  });
  window.addEventListener("pagehide", function () { pause(); if (seen > 0) send("dwell", "", seen); seen = 0; });
  window.addEventListener("pageshow", function (e) { if (e.persisted) since = Date.now(); });

  var last = {};
  function once(typ, label) {                       // a double-click is one click
    if (Date.now() - (last[label] || 0) < 3000) return;
    last[label] = Date.now(); send(typ, label);
  }
  function onClick(e) {
    if (e.type === "auxclick" && e.button !== 1) return;
    var a = e.target && e.target.closest ? e.target.closest("a[href]") : null;
    if (!a) return;
    if (/\/FancySchmancyZones-Setup\.exe$/i.test(a.pathname)) {
      once("book", "Download started | " + (a.closest("nav") ? "from the top menu" : a.closest(".hero") ? "from the big button at the top"
        : a.closest(".steps") ? "from the setup steps" : "from the button at the bottom"));
    } else if (a.hostname === "github.com") once("dirs", "Opened the GitHub page");
    else if (/(^|\.)imperabusinessservices\.com$/.test(a.hostname)) once("dirs", "Clicked through to the Impera site");
  }
  document.addEventListener("click", onClick);
  document.addEventListener("auxclick", onClick);
})();
