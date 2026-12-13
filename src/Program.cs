// 231 통역 v1.1 - 로컬 서버 + Edge 앱 창
// 음성 인식·음성 출력은 Edge(또는 Chrome) 내장 기능을 사용 → Windows 언어팩 설치 불필요
// Made by Lee Sang Il
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Interp231
{
    static class Program
    {
        public const int Port = 52310;
        static readonly object pingLock = new object();
        static DateTime lastPing = DateTime.MinValue;
        static bool everPinged;
        static bool demo;

        static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "231Interpreter"); } }

        [STAThread]
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            foreach (string a in args) if (a == "--serve-only") demo = true;
            bool created;
            using (Mutex mx = new Mutex(true, "231Interpreter_SingleInstance", out created))
            {
                if (!created) { LaunchBrowser(); return; }   // 이미 실행 중 → 창만 다시 열기

                TcpListener listener;
                try
                {
                    listener = new TcpListener(IPAddress.Loopback, Port);
                    listener.Start();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("231 통역을 시작하지 못했습니다. (포트 " + Port + " 사용 중)\n" + ex.Message, "231 통역", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Thread t = new Thread(delegate () { AcceptLoop(listener); }) { IsBackground = true };
                t.Start();

                new Thread(delegate () { Engines.Warmup(); }) { IsBackground = true }.Start();
                if (!demo && LaunchBrowser())
                {
                    Thread.Sleep(1200);
                    LaunchSide();
                    Thread.Sleep(600);
                    LaunchVocab();
                    ArrangeSoon(15);
                }
                else if (!demo)
                {
                    MessageBox.Show("Microsoft Edge 또는 Google Chrome을 찾을 수 없습니다.\n둘 중 하나를 설치한 뒤 다시 실행해 주세요.", "231 통역", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                // 창이 닫히면(신호가 끊기면) 종료
                DateTime started = DateTime.Now;
                while (true)
                {
                    Thread.Sleep(1000);
                    if (demo) continue;
                    lock (pingLock)
                    {
                        if (everPinged && (DateTime.Now - lastPing).TotalSeconds > 8) break;
                        if (!everPinged && (DateTime.Now - started).TotalMinutes > 3) break;
                    }
                }
                try { listener.Stop(); } catch { }
            }
        }

        // ───── 브라우저 찾기/실행 ─────
        static string FindBrowser(out bool isEdge)
        {
            isEdge = true;
            List<string> edge = new List<string>(), chrome = new List<string>();
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            edge.Add(AppPath("msedge.exe"));
            edge.Add(Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"));
            edge.Add(Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
            chrome.Add(AppPath("chrome.exe"));
            chrome.Add(Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"));
            chrome.Add(Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"));
            chrome.Add(Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
            foreach (string p in edge) if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            isEdge = false;
            foreach (string p in chrome) if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            return null;
        }

        static string FindChrome()
        {
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string p in new[] { AppPath("chrome.exe"), Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"),
                                         Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"), Path.Combine(local, @"Google\Chrome\Application\chrome.exe") })
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            return null;
        }

        static string AppPath(string exe)
        {
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    {
                        string v = k == null ? null : k.GetValue(null) as string;
                        if (!string.IsNullOrEmpty(v)) return v.Trim('"');
                    }
                }
                catch { }
            }
            return null;
        }

        static int[] ReadWin(string file)
        {
            try
            {
                string[] p = File.ReadAllText(Path.Combine(DataDir, file)).Split(',');
                int w = int.Parse(p[0]), h = int.Parse(p[1]), x = int.Parse(p[2]), y = int.Parse(p[3]);
                w = Math.Max(240, Math.Min(2400, w)); h = Math.Max(160, Math.Min(1800, h));
                foreach (Screen sc in Screen.AllScreens)
                    if (sc.WorkingArea.IntersectsWith(new System.Drawing.Rectangle(x + 20, y + 20, w - 40, h - 40))) return new[] { w, h, x, y };
            }
            catch { }
            return null;
        }

        static int[] DefaultWin(bool side)
        {
            System.Drawing.Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int w = 520, h = Math.Min(820, wa.Height - 20);
            int x0 = Math.Max(wa.Left, wa.Right - w - 380 - 60);
            int y = wa.Top + Math.Max(0, (wa.Height - h) / 2);
            return new[] { w, h, side ? x0 + w : x0, y };
        }

        // ───── 창 배치: 왼쪽 메인 / 오른쪽 위 번역 메모 / 오른쪽 아래 단어 메모 (겹치지 않게) ─────
        // 반환: 물리 픽셀 기준 [메인, 메모, 단어] 각 {w,h,x,y}
        public static int[][] Tile()
        {
            System.Drawing.Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            float k = Win.Scale();
            int gap = (int)(10 * k), margin = (int)(24 * k);
            int mw = (int)(520 * k), sw = (int)(380 * k);
            int total = mw + gap + sw;
            if (total > wa.Width - margin * 2)
            {   // 화면이 좁으면 비율대로 줄임
                float f = (wa.Width - margin * 2) / (float)total;
                mw = (int)(mw * f); sw = (int)(sw * f); gap = (int)(gap * f); total = mw + gap + sw;
            }
            int h = Math.Min((int)(820 * k), wa.Height - margin * 2);
            int x0 = Math.Max(wa.Left + margin, wa.Right - margin - total);
            int y0 = wa.Top + Math.Max(margin, (wa.Height - h) / 2);
            int memoH = Math.Min((int)(360 * k), (h - gap) / 2);
            int vocabH = h - memoH - gap;
            return new[] {
                new[] { mw, h, x0, y0 },
                new[] { sw, memoH, x0 + mw + gap, y0 },
                new[] { sw, vocabH, x0 + mw + gap, y0 + memoH + gap } };
        }

        static int[] Dip(int[] r) { float k = Win.Scale(); return new[] { (int)(r[0] / k), (int)(r[1] / k), (int)(r[2] / k), (int)(r[3] / k) }; }

        public static bool LaunchBrowser() { return Launch("/", Dip(Tile()[0])); }
        public static bool LaunchSide() { bool ok = Launch("/side", Dip(Tile()[1])); ArrangeSoon(8); return ok; }
        public static bool LaunchVocab() { bool ok = Launch("/vocab", Dip(Tile()[2])); ArrangeSoon(8); return ok; }

        // Edge가 예전 창 위치를 기억해 겹쳐 열 수 있으므로, 창이 뜨면 직접 제자리로 옮김
        public static void ArrangeSoon(int seconds)
        {
            new Thread(delegate ()
            {
                bool[] done = new bool[3];
                DateTime end = DateTime.Now.AddSeconds(seconds);
                try
                {
                    while (DateTime.Now < end && !(done[0] && done[1] && done[2]))
                    {
                        Thread.Sleep(500);
                        int[][] t = Tile();
                        for (int i = 0; i < 3; i++) if (!done[i]) done[i] = Win.Place(i, t[i]);
                    }
                    Thread.Sleep(1500);   // 창이 뜬 직후 Edge가 위치를 한 번 더 바꾸는 경우 대비
                    int[][] t2 = Tile();
                    for (int i = 0; i < 3; i++) Win.Place(i, t2[i]);
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        public static void ArrangeNow()
        {
            try { int[][] t = Tile(); for (int i = 0; i < 3; i++) Win.Place(i, t[i]); } catch { }
        }

        static bool Launch(string path, int[] r)
        {
            bool isEdge;
            string exe = FindBrowser(out isEdge);
            if (exe == null) return false;
            string profile = Path.Combine(DataDir, isEdge ? "edge" : "chrome");
            SeedProfile(profile);
            string args = "--app=http://localhost:" + Port + path + " --user-data-dir=\"" + profile + "\" --window-size=" + r[0] + "," + r[1] +
                          " --window-position=" + r[2] + "," + r[3] +
                          " --no-first-run --no-default-browser-check --disable-features=msEdgeSidebarV2,msHubApps,Translate --autoplay-policy=no-user-gesture-required";
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }); return true; }
            catch { return false; }
        }

        // 처음 실행할 때 localhost 마이크 권한을 미리 허용해 둠 (안 되면 Edge가 한 번 물어봄)
        static void SeedProfile(string profile)
        {
            try
            {
                string def = Path.Combine(profile, "Default");
                string pref = Path.Combine(def, "Preferences");
                if (File.Exists(pref)) return;
                Directory.CreateDirectory(def);
                string site = "http://localhost:" + Port + ",*";
                string json = "{\"profile\":{\"content_settings\":{\"exceptions\":{\"media_stream_mic\":{\"" + site + "\":{\"setting\":1}}}},\"exit_type\":\"Normal\"}," +
                              "\"browser\":{\"has_seen_welcome_page\":true},\"translate\":{\"enabled\":false}}";
                File.WriteAllText(pref, json);
            }
            catch { }
        }

        // ───── 아주 작은 HTTP 서버 ─────
        static void AcceptLoop(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(delegate { try { Handle(c); } catch { } finally { try { c.Close(); } catch { } } });
            }
        }

        static void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 15000;
            NetworkStream ns = c.GetStream();
            StringBuilder head = new StringBuilder();
            byte[] buf = new byte[1];
            while (head.Length < 16384)
            {
                int n = ns.Read(buf, 0, 1);
                if (n <= 0) break;
                head.Append((char)buf[0]);
                if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
            }
            string req = head.ToString();
            string body = "";
            string cl = Header(req, "Content-Length");
            int len;
            if (cl != null && int.TryParse(cl, out len) && len > 0 && len < 8000000)
            {
                byte[] bb = new byte[len];
                int got = 0;
                while (got < len) { int n = ns.Read(bb, got, len - got); if (n <= 0) break; got += n; }
                body = Encoding.UTF8.GetString(bb, 0, got);
            }
            int sp1 = req.IndexOf(' '), sp2 = sp1 < 0 ? -1 : req.IndexOf(' ', sp1 + 1);
            if (sp1 < 0 || sp2 < 0) return;
            string target = req.Substring(sp1 + 1, sp2 - sp1 - 1);
            // 다른 사이트에서 이 서버를 부르지 못하도록 Host 확인
            string host = Header(req, "Host");
            if (host != null && !host.StartsWith("localhost:" + Port) && !host.StartsWith("127.0.0.1:" + Port)) { Send(ns, 403, "text/plain", Encoding.UTF8.GetBytes("forbidden")); return; }
            string path = target, query = "";
            int q = target.IndexOf('?');
            if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
            Dictionary<string, string> qs = ParseQuery(query);
            foreach (KeyValuePair<string, string> kv in ParseQuery(body)) qs[kv.Key] = kv.Value;
            string v;

            switch (path)
            {
                case "/":
                case "/index.html":
                    Send(ns, 200, "text/html; charset=utf-8", Res("index.html")); return;
                case "/icon.png":
                    Send(ns, 200, "image/png", Res("note.png")); return;
                case "/favicon.ico":
                    Send(ns, 200, "image/png", Res("note.png")); return;
                case "/api/ping":
                    lock (pingLock) { lastPing = DateTime.Now; everPinged = true; }
                    Json(ns, "{\"ok\":true}"); return;
                case "/vocab":
                    Send(ns, 200, "text/html; charset=utf-8", Res("vocab.html")); return;
                case "/data/common.txt":
                    Send(ns, 200, "text/plain; charset=utf-8", Res("common.txt")); return;
                case "/data/idioms.txt":
                    Send(ns, 200, "text/plain; charset=utf-8", Res("idioms.txt")); return;
                case "/api/dict":
                    try { Json(ns, Engines.DictJson(qs.TryGetValue("q", out v) ? v : "")); }
                    catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                    return;
                case "/api/vocab":
                    try { Json(ns, Engines.AiVocab(qs.TryGetValue("q", out v) ? v : "")); }
                    catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                    return;
                case "/api/openvocab":
                    LaunchVocab();
                    Json(ns, "{\"ok\":true}"); return;
                case "/side":
                    Send(ns, 200, "text/html; charset=utf-8", Res("side.html")); return;
                case "/api/translate":
                    {
                        string text = qs.TryGetValue("q", out v) ? v : "";
                        string sl = qs.TryGetValue("sl", out v) ? v : "en";
                        string tl = qs.TryGetValue("tl", out v) ? v : "ko";
                        bool ai = qs.TryGetValue("ai", out v) && v == "1";
                        string ctx = qs.TryGetValue("ctx", out v) ? v : null;
                        if (!IsLang(sl) || !IsLang(tl)) { Json(ns, "{\"error\":\"lang\"}"); return; }
                        try
                        {
                            TrResult r = Engines.Translate(text, sl, tl, ai, ctx);
                            Json(ns, "{\"t\":" + Js(r.Text) + ",\"ms\":" + r.Ms + ",\"engine\":" + Js(r.Engine) + (r.Warn != null ? ",\"warn\":" + Js(r.Warn) : "") + "}");
                        }
                        catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                        return;
                    }
                case "/api/config":
                    {
                        if (qs.ContainsKey("engine") || qs.ContainsKey("key") || qs.ContainsKey("model"))
                        {
                            string tgt = qs.TryGetValue("target", out v) ? v : (qs.TryGetValue("engine", out v) ? v : null);
                            string key = qs.TryGetValue("key", out v) ? v : null;
                            string model = qs.TryGetValue("model", out v) ? v : null;
                            if (tgt != null && tgt != "google" && (key != null || model != null)) Engines.Set(tgt, key, model);
                            if (qs.TryGetValue("engine", out v)) Engines.Set(v, null, null);
                        }
                        Json(ns, Engines.ConfigJson()); return;
                    }
                case "/api/clearkey":
                    if (qs.TryGetValue("engine", out v)) Engines.Clear(v);
                    Json(ns, Engines.ConfigJson()); return;
                case "/api/testkey":
                    {
                        string e = qs.TryGetValue("engine", out v) ? v : "";
                        string key = qs.TryGetValue("key", out v) && v.Trim().Length > 0 ? v.Trim() : null;
                        string model = qs.TryGetValue("model", out v) && v.Trim().Length > 0 ? v.Trim() : null;
                        if (!Engines.DefaultModel.ContainsKey(e)) { Json(ns, "{\"error\":\"engine\"}"); return; }
                        if (key == null && !Engines.HasKey(e)) { Json(ns, "{\"error\":\"API 키를 입력해 주세요\"}"); return; }
                        Stopwatch sw = Stopwatch.StartNew();
                        try
                        {
                            string t;
                            if (key != null) t = Engines.Ai(e, "Hello, nice to meet you. Let's start the meeting.", "en", "ko", null, key, model ?? Engines.Model(e));
                            else
                            {
                                if (model != null) Engines.Set(e, null, model);
                                TrResult r = Engines.Translate("Hello, nice to meet you. Let's start the meeting.", "en", "ko", true, null);
                                if (r.Warn != null) throw new Exception(r.Warn);
                                t = r.Text;
                            }
                            Json(ns, "{\"t\":" + Js(t) + ",\"ms\":" + sw.ElapsedMilliseconds + "}");
                        }
                        catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                        return;
                    }
                case "/api/stt":
                    {
                        string audio = qs.TryGetValue("audio", out v) ? v : "";
                        Stopwatch sw2 = Stopwatch.StartNew();
                        try
                        {
                            string[] r = Engines.SttGemini(audio);
                            Json(ns, "{\"en\":" + Js(r[0]) + ",\"ko\":" + Js(r[1]) + ",\"ms\":" + sw2.ElapsedMilliseconds + "}");
                        }
                        catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                        return;
                    }
                case "/api/openside":
                    LaunchSide();
                    Json(ns, "{\"ok\":true}"); return;
                case "/api/chromecaption":
                    {
                        string ch = FindChrome();
                        if (ch == null) { Json(ns, "{\"error\":\"nochrome\"}"); return; }
                        try { Process.Start(new ProcessStartInfo(ch, "chrome://settings/accessibility") { UseShellExecute = false }); Json(ns, "{\"ok\":true}"); }
                        catch (Exception ex) { Json(ns, "{\"error\":" + Js(ex.Message) + "}"); }
                        return;
                    }
                case "/api/openurl":
                    {
                        string u = qs.TryGetValue("u", out v) ? v : "";
                        if (u == "https://aistudio.google.com/apikey" || u == "https://console.anthropic.com/settings/keys" || u == "https://platform.openai.com/api-keys" || u == "https://www.google.com/chrome/")
                            try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
                        Json(ns, "{\"ok\":true}"); return;
                    }
                case "/api/device":
                    {
                        bool hp = false;
                        string name;
                        if (demo) { hp = true; name = "Galaxy Buds2 Pro"; }
                        else name = AudioOut.Detect(out hp);
                        Json(ns, "{\"headphones\":" + (hp ? "true" : "false") + ",\"name\":" + Js(name ?? "") + "}");
                        return;
                    }
                case "/api/opacity":
                    {
                        int pct;
                        if (!int.TryParse(qs.TryGetValue("v", out v) ? v : "100", out pct)) pct = 100;
                        bool ok = Win.SetOpacity(pct, qs.ContainsKey("side"));
                        Json(ns, "{\"ok\":" + (ok ? "true" : "false") + "}"); return;
                    }
                case "/api/arrange":
                    ArrangeNow();
                    Json(ns, "{\"ok\":true}"); return;
                case "/api/topmost":
                    Win.SetTopMost(qs.TryGetValue("on", out v) && v == "1");
                    Json(ns, "{\"ok\":true}"); return;
                case "/api/window":
                    {
                        try
                        {
                            int w = int.Parse(qs["w"]), h = int.Parse(qs["h"]), x = int.Parse(qs["x"]), y = int.Parse(qs["y"]);
                            Directory.CreateDirectory(DataDir);
                            File.WriteAllText(Path.Combine(DataDir, qs.ContainsKey("vocab") ? "vocab.txt" : qs.ContainsKey("side") ? "memo.txt" : "window.txt"), w + "," + h + "," + x + "," + y);
                        }
                        catch { }
                        Json(ns, "{\"ok\":true}"); return;
                    }
                case "/api/open":
                    {
                        string uri = qs.TryGetValue("uri", out v) ? v : "";
                        if (uri.StartsWith("ms-settings:"))
                            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
                        Json(ns, "{\"ok\":true}"); return;
                    }
                case "/api/bye":
                    lock (pingLock) { lastPing = DateTime.Now.AddSeconds(-5); }   // 3초 안에 신호가 다시 없으면 종료
                    Json(ns, "{\"ok\":true}"); return;
            }
            Send(ns, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
        }

        static bool IsLang(string s) { return s == "en" || s == "ko"; }

        static string Header(string req, string name)
        {
            foreach (string line in req.Split(new[] { "\r\n" }, StringSplitOptions.None))
                if (line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) return line.Substring(name.Length + 1).Trim();
            return null;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int i = part.IndexOf('=');
                string k = i < 0 ? part : part.Substring(0, i), val = i < 0 ? "" : part.Substring(i + 1);
                d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(val.Replace('+', ' '));
            }
            return d;
        }

        static readonly Dictionary<string, byte[]> resCache = new Dictionary<string, byte[]>();
        static byte[] Res(string name)
        {
            lock (resCache)
            {
                byte[] b;
                if (resCache.TryGetValue(name, out b)) return b;
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); b = m.ToArray(); }
                resCache[name] = b;
                return b;
            }
        }

        static string Js(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char ch in s ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: if (ch < 32) sb.Append("\\u" + ((int)ch).ToString("x4")); else sb.Append(ch); break;
                }
            }
            return sb.Append('"').ToString();
        }

        static void Json(NetworkStream ns, string json) { Send(ns, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json)); }

        static void Send(NetworkStream ns, int code, string type, byte[] body)
        {
            string status = code == 200 ? "OK" : code == 404 ? "Not Found" : "Forbidden";
            string h = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                       "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(h);
            ns.Write(hb, 0, hb.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }

    // ───── 창 '항상 위에' (Win32) ─────
    static class Win
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int idx, int v);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

        // 창 투명도 (percent 20~100). side=false → 메인 창, true → 번역 메모
        public static bool SetOpacity(int percent, bool side)
        {
            bool found = false;
            int p = Math.Max(20, Math.Min(100, percent));
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(h, sb, 256);
                    string t = sb.ToString();
                    bool isSide = t == "메모\u2060\u2060";
                    bool isMain = t == "메모\u2060";
                    if ((side && isSide) || (!side && isMain))
                    {
                        int ex = GetWindowLong(h, -20);
                        if (p >= 100)
                        {
                            if ((ex & 0x80000) != 0) { SetLayeredWindowAttributes(h, 0, 255, 2); SetWindowLong(h, -20, ex & ~0x80000); }
                        }
                        else
                        {
                            if ((ex & 0x80000) == 0) SetWindowLong(h, -20, ex | 0x80000);
                            SetLayeredWindowAttributes(h, 0, (byte)(p * 255 / 100), 2);
                        }
                        found = true;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        [DllImport("user32.dll")] static extern int GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);

        public static float Scale()
        {
            try { return Math.Max(1f, GetDpiForSystem() / 96f); }
            catch { try { using (System.Drawing.Graphics g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; } }
        }

        static readonly string[] Titles = { "메모\u2060", "메모\u2060\u2060", "메모\u2060\u2060\u2060" };

        // which: 0 메인, 1 번역 메모, 2 단어 메모 / r = {w,h,x,y} 물리 픽셀
        public static bool Place(int which, int[] r)
        {
            bool found = false;
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(h, sb, 256);
                    if (sb.ToString() == Titles[which])
                    {
                        if (IsZoomed(h)) ShowWindow(h, 9);   // 최대화 해제
                        SetWindowPos(h, IntPtr.Zero, r[2], r[3], r[0], r[1], 0x0004 | 0x0010);   // NOZORDER | NOACTIVATE
                        found = true;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        public static void SetTopMost(bool on)
        {
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(h, sb, 256);
                    if (sb.ToString().StartsWith("메모\u2060"))
                        SetWindowPos(h, new IntPtr(on ? -1 : -2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }
    }
}
