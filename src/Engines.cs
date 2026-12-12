// 231 통역 - 번역 엔진 (Google 번역 / Gemini / Claude / ChatGPT)
// Made by Lee Sang Il
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Interp231
{
    class TrResult
    {
        public string Text, Engine, Warn;
        public long Ms;
    }

    static class Engines
    {
        public static readonly string[] AiNames = { "gemini", "claude", "openai" };
        public static readonly Dictionary<string, string> DefaultModel = new Dictionary<string, string>
        {
            { "gemini", "gemini-3.5-flash-lite" },
            { "claude", "claude-haiku-5-5" },
            { "openai", "gpt-5.4-nano" }
        };
        public static readonly Dictionary<string, string> Label = new Dictionary<string, string>
        {
            { "google", "Google 번역" }, { "gemini", "Gemini" }, { "claude", "Claude" }, { "openai", "ChatGPT" }
        };

        static readonly HttpClient http;
        static readonly object cfgLock = new object();
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        public static string Engine = "google";
        static readonly Dictionary<string, string> keys = new Dictionary<string, string>();
        static readonly Dictionary<string, string> models = new Dictionary<string, string>();
        static readonly HashSet<string> noThinkParam = new HashSet<string>();

        static string CfgPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "231Interpreter", "engines.cfg"); } }

        static Engines()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            ServicePointManager.DefaultConnectionLimit = 24;
            ServicePointManager.Expect100Continue = false;
            HttpClientHandler h = new HttpClientHandler();
            try { h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch { }
            http = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) 231Interpreter/1.2");
            Load();
        }

        // 프로그램 시작 시 연결을 미리 열어 첫 번역 지연을 줄임
        public static void Warmup()
        {
            try { Google("hello", "en", "ko"); } catch { }
            try
            {
                string e = Engine;
                if (e != "google" && HasKey(e)) Ai(e, "Hello.", "en", "ko", null, Key(e), Model(e));
            }
            catch { }
        }

        // ───── 설정 저장 (API 키는 Windows 사용자 계정으로 암호화) ─────
        static void Load()
        {
            try
            {
                if (!File.Exists(CfgPath)) return;
                foreach (string line in File.ReadAllLines(CfgPath))
                {
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "engine") Engine = v;
                    else if (k.StartsWith("key_")) { string d = Unprotect(v); if (d != null) keys[k.Substring(4)] = d; }
                    else if (k.StartsWith("model_")) models[k.Substring(6)] = v;
                }
                if (!Label.ContainsKey(Engine)) Engine = "google";
            }
            catch { }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CfgPath));
                List<string> lines = new List<string> { "engine=" + Engine };
                foreach (KeyValuePair<string, string> kv in keys) lines.Add("key_" + kv.Key + "=" + Protect(kv.Value));
                foreach (KeyValuePair<string, string> kv in models) lines.Add("model_" + kv.Key + "=" + kv.Value);
                File.WriteAllLines(CfgPath, lines.ToArray());
            }
            catch { }
        }

        static string Protect(string s)
        {
            try { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); }
            catch { return "plain:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }
        }

        static string Unprotect(string s)
        {
            try
            {
                if (s.StartsWith("plain:")) return Encoding.UTF8.GetString(Convert.FromBase64String(s.Substring(6)));
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser));
            }
            catch { return null; }
        }

        public static bool HasKey(string e) { lock (cfgLock) return keys.ContainsKey(e) && keys[e].Length > 0; }
        static string Key(string e) { lock (cfgLock) { string k; return keys.TryGetValue(e, out k) ? k : null; } }
        public static string Model(string e) { lock (cfgLock) { string m; return models.TryGetValue(e, out m) && m.Length > 0 ? m : DefaultModel[e]; } }

        public static void Set(string engine, string key, string model)
        {
            lock (cfgLock)
            {
                if (engine != null && Label.ContainsKey(engine)) Engine = engine;
                if (engine != null && DefaultModel.ContainsKey(engine))
                {
                    if (key != null) { if (key.Trim().Length == 0) keys.Remove(engine); else keys[engine] = key.Trim(); }
                    if (model != null) models[engine] = model.Trim();
                }
                Save();
            }
            lock (cache) cache.Clear();
        }

        public static void Clear(string engine)
        {
            lock (cfgLock) { keys.Remove(engine); if (Engine == engine) Engine = "google"; Save(); }
        }

        public static string ConfigJson()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["engine"] = Engine;
            d["canStt"] = CanStt;
            d["aiReady"] = AiReady;
            Dictionary<string, object> es = new Dictionary<string, object>();
            foreach (string e in AiNames)
                es[e] = new Dictionary<string, object> { { "hasKey", HasKey(e) }, { "model", Model(e) }, { "defaultModel", DefaultModel[e] } };
            d["engines"] = es;
            return new JavaScriptSerializer().Serialize(d);
        }

        // ───── 번역 ─────
        // useAi=false → 항상 Google (말하는 도중 미리보기용)
        public static TrResult Translate(string text, string sl, string tl, bool useAi, string ctx)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string engine = useAi ? Engine : "google";
            TrResult r = new TrResult { Engine = engine };
            if (engine != "google")
            {
                if (!HasKey(engine)) { r.Warn = Label[engine] + " API 키가 없어 Google 번역으로 번역했습니다."; engine = "google"; }
                else
                {
                    try
                    {
                        r.Text = Ai(engine, text, sl, tl, ctx, Key(engine), Model(engine));
                        r.Ms = sw.ElapsedMilliseconds;
                        return r;
                    }
                    catch (Exception ex)
                    {
                        r.Warn = Label[engine] + " 번역 실패 → Google 번역으로 대신했습니다. (" + Short(ex.Message) + ")";
                        engine = "google";
                    }
                }
            }
            r.Engine = "google";
            r.Text = Google(text, sl, tl);
            r.Ms = sw.ElapsedMilliseconds;
            return r;
        }

        static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 120 ? s.Substring(0, 120) + "…" : s; }

        public static string Google(string text, string sl, string tl)
        {
            string key = sl + ">" + tl + ":" + text;
            lock (cache) { string c; if (cache.TryGetValue(key, out c)) return c; }
            string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=" + sl + "&tl=" + tl + "&dt=t&q=" + Uri.EscapeDataString(text);
            Exception last = null;
            for (int a = 0; a < 2; a++)
            {
                try
                {
                    string json = http.GetStringAsync(url).Result;
                    object[] root = (object[])new JavaScriptSerializer().DeserializeObject(json);
                    StringBuilder sb = new StringBuilder();
                    foreach (object seg in (object[])root[0])
                    {
                        object[] s = seg as object[];
                        if (s != null && s.Length > 0 && s[0] is string) sb.Append((string)s[0]);
                    }
                    string r = sb.ToString().Trim();
                    lock (cache) { if (cache.Count > 3000) cache.Clear(); cache[key] = r; }
                    return r;
                }
                catch (Exception ex) { last = Inner(ex); }
            }
            throw last;
        }

        static Exception Inner(Exception ex)
        {
            while ((ex is AggregateException || ex is HttpRequestException) && ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        static string LangName(string l) { return l == "ko" ? "Korean" : "English"; }

        static string SystemPrompt(string sl, string tl)
        {
            return "You are a professional simultaneous interpreter. Translate the speech-recognition transcript from " + LangName(sl) +
                   " into natural, spoken " + LangName(tl) + ". The transcript may lack punctuation or contain recognition errors; infer the intended meaning. " +
                   "Output ONLY the translation, with no quotes, notes, labels or explanations.";
        }

        static string UserPrompt(string text, string ctx)
        {
            string p = "";
            if (!string.IsNullOrWhiteSpace(ctx)) p = "Earlier sentences, for context only (do not translate them):\n" + ctx.Trim() + "\n\n";
            return p + "Translate this:\n" + text;
        }

        public static string Ai(string engine, string text, string sl, string tl, string ctx, string key, string model)
        {
            return AiChat(engine, SystemPrompt(sl, tl), UserPrompt(text, ctx), key, model);
        }

        public static string AiChat(string engine, string sys, string user, string key, string model)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            if (engine == "gemini")
            {
                string url = "https://generativelanguage.googleapis.com/v1beta/models/" + Uri.EscapeDataString(model) + ":generateContent";
                Dictionary<string, object> body = new Dictionary<string, object>
                {
                    { "systemInstruction", new Dictionary<string, object> { { "parts", new object[] { new Dictionary<string, object> { { "text", sys } } } } } },
                    { "contents", new object[] { new Dictionary<string, object> { { "role", "user" }, { "parts", new object[] { new Dictionary<string, object> { { "text", user } } } } } } }
                };
                string tag = "gemini:" + model;
                if (!noThinkParam.Contains(tag))
                    body["generationConfig"] = new Dictionary<string, object> { { "thinkingConfig", new Dictionary<string, object> { { "thinkingLevel", "minimal" } } } };
                string resp = Post(url, js.Serialize(body), new[] { "x-goog-api-key", key }, tag, delegate { body.Remove("generationConfig"); return js.Serialize(body); });
                Dictionary<string, object> root = (Dictionary<string, object>)js.DeserializeObject(resp);
                StringBuilder sb = new StringBuilder();
                foreach (object c in (object[])root["candidates"])
                {
                    Dictionary<string, object> content = (Dictionary<string, object>)((Dictionary<string, object>)c)["content"];
                    foreach (object p in (object[])content["parts"])
                    {
                        Dictionary<string, object> pd = (Dictionary<string, object>)p;
                        if (pd.ContainsKey("thought") && Equals(pd["thought"], true)) continue;
                        if (pd.ContainsKey("text")) sb.Append(pd["text"]);
                    }
                    break;
                }
                return Clean(sb.ToString());
            }
            if (engine == "claude")
            {
                Dictionary<string, object> body = new Dictionary<string, object>
                {
                    { "model", model }, { "max_tokens", 1024 }, { "system", sys },
                    { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", user } } } }
                };
                string resp = Post("https://api.anthropic.com/v1/messages", js.Serialize(body), new[] { "x-api-key", key, "anthropic-version", "2023-06-01" }, null, null);
                Dictionary<string, object> root = (Dictionary<string, object>)js.DeserializeObject(resp);
                StringBuilder sb = new StringBuilder();
                foreach (object c in (object[])root["content"])
                {
                    Dictionary<string, object> cd = (Dictionary<string, object>)c;
                    if (Equals(cd["type"], "text")) sb.Append(cd["text"]);
                }
                return Clean(sb.ToString());
            }
            if (engine == "openai")
            {
                Dictionary<string, object> body = new Dictionary<string, object>
                {
                    { "model", model },
                    { "messages", new object[] {
                        new Dictionary<string, object> { { "role", "system" }, { "content", sys } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", user } } } }
                };
                string tag = "openai:" + model;
                if (!noThinkParam.Contains(tag)) body["reasoning_effort"] = "none";
                string resp = Post("https://api.openai.com/v1/chat/completions", js.Serialize(body), new[] { "Authorization", "Bearer " + key }, tag,
                    delegate { body.Remove("reasoning_effort"); return js.Serialize(body); });
                Dictionary<string, object> root = (Dictionary<string, object>)js.DeserializeObject(resp);
                Dictionary<string, object> msg = (Dictionary<string, object>)((Dictionary<string, object>)((object[])root["choices"])[0])["message"];
                return Clean(msg["content"] as string);
            }
            throw new ArgumentException("엔진 없음");
        }

        static string Clean(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && (s[0] == '"' && s[s.Length - 1] == '"' || s[0] == '“' && s[s.Length - 1] == '”')) s = s.Substring(1, s.Length - 2).Trim();
            if (s.Length == 0) throw new Exception("빈 응답");
            return s;
        }

        // 400 오류가 '사고 설정' 때문이면 그 설정을 빼고 한 번 더 시도
        static string Post(string url, string json, string[] headers, string tag, Func<string> retryBody)
        {
            HttpResponseMessage resp = Send(url, json, headers);
            string body = resp.Content.ReadAsStringAsync().Result;
            if ((int)resp.StatusCode == 400 && retryBody != null && tag != null && !noThinkParam.Contains(tag))
            {
                noThinkParam.Add(tag);
                resp = Send(url, retryBody(), headers);
                body = resp.Content.ReadAsStringAsync().Result;
            }
            if (!resp.IsSuccessStatusCode) throw new Exception(ErrMsg((int)resp.StatusCode, body));
            return body;
        }

        static HttpResponseMessage Send(string url, string json, string[] headers)
        {
            HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            for (int i = 0; i + 1 < headers.Length; i += 2) req.Headers.TryAddWithoutValidation(headers[i], headers[i + 1]);
            try { return http.SendAsync(req).Result; }
            catch (Exception ex) { throw Inner(ex); }
        }

        static string ErrMsg(int code, string body)
        {
            string m = null;
            try
            {
                Dictionary<string, object> root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(body);
                Dictionary<string, object> e = root.ContainsKey("error") ? root["error"] as Dictionary<string, object> : null;
                if (e != null && e.ContainsKey("message")) m = e["message"] as string;
            }
            catch { }
            string hint = code == 401 || code == 403 ? "API 키를 확인해 주세요" : code == 404 ? "모델 이름을 확인해 주세요" : code == 429 ? "사용 한도 초과 또는 결제 필요" : "";
            return "HTTP " + code + (hint != "" ? " · " + hint : "") + (m != null ? " · " + m : "");
        }

        // ───── PC 소리 AI 받아쓰기 (Gemini: 받아쓰기 + 번역을 한 번에) ─────
        public static bool CanStt { get { return HasKey("gemini"); } }

        public static string[] SttGemini(string wavB64)
        {
            string key = Key("gemini");
            if (key == null) throw new Exception("Gemini API 키가 필요합니다");
            string model = Model("gemini");
            JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string prompt = "This audio is from an English video or meeting. Transcribe the English speech exactly, then translate it into natural Korean.\n" +
                            "Answer in exactly two lines:\nEN: <English transcript>\nKO: <Korean translation>\n" +
                            "If there is no clear speech (music, noise or silence), answer with exactly: NONE";
            Dictionary<string, object> body = new Dictionary<string, object>
            {
                { "contents", new object[] { new Dictionary<string, object> { { "role", "user" }, { "parts", new object[] {
                    new Dictionary<string, object> { { "inline_data", new Dictionary<string, object> { { "mime_type", "audio/wav" }, { "data", wavB64 } } } },
                    new Dictionary<string, object> { { "text", prompt } } } } } } }
            };
            string tag = "gemini:" + model;
            if (!noThinkParam.Contains(tag))
                body["generationConfig"] = new Dictionary<string, object> { { "thinkingConfig", new Dictionary<string, object> { { "thinkingLevel", "minimal" } } } };
            string url = "https://generativelanguage.googleapis.com/v1beta/models/" + Uri.EscapeDataString(model) + ":generateContent";
            string resp = Post(url, js.Serialize(body), new[] { "x-goog-api-key", key }, tag, delegate { body.Remove("generationConfig"); return js.Serialize(body); });
            Dictionary<string, object> root = (Dictionary<string, object>)js.DeserializeObject(resp);
            StringBuilder sb = new StringBuilder();
            object cands;
            if (root.TryGetValue("candidates", out cands) && cands is object[] && ((object[])cands).Length > 0)
            {
                Dictionary<string, object> c0 = (Dictionary<string, object>)((object[])cands)[0];
                object content;
                if (c0.TryGetValue("content", out content) && content is Dictionary<string, object>)
                {
                    object parts;
                    if (((Dictionary<string, object>)content).TryGetValue("parts", out parts) && parts is object[])
                        foreach (object p in (object[])parts)
                        {
                            Dictionary<string, object> pd = (Dictionary<string, object>)p;
                            if (pd.ContainsKey("thought") && Equals(pd["thought"], true)) continue;
                            if (pd.ContainsKey("text")) sb.Append(pd["text"]);
                        }
                }
            }
            string t = sb.ToString().Trim();
            if (t.Length == 0 || t.StartsWith("NONE")) return new[] { "", "" };
            string en = "", ko = "";
            foreach (string line in t.Split('\n'))
            {
                string l = line.Trim();
                if (l.StartsWith("EN:", StringComparison.OrdinalIgnoreCase)) en = l.Substring(3).Trim();
                else if (l.StartsWith("KO:", StringComparison.OrdinalIgnoreCase)) ko = l.Substring(3).Trim();
            }
            if (en == "" && ko == "") en = t;
            return new[] { en, ko };
        }

        // ───── 사전 (Google 번역 사전) ─────
        public static string DictJson(string q)
        {
            q = (q ?? "").Trim();
            bool single = q.Length > 0 && q.IndexOf(' ') < 0;
            string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=ko&dt=t" + (single ? "&dt=bd" : "") + "&q=" + Uri.EscapeDataString(q);
            string key = "dict:" + url;
            lock (cache) { string c; if (cache.TryGetValue(key, out c)) return c; }
            string json = http.GetStringAsync(url).Result;
            JavaScriptSerializer js = new JavaScriptSerializer();
            object[] root = (object[])js.DeserializeObject(json);
            StringBuilder t = new StringBuilder();
            foreach (object seg in (object[])root[0]) { object[] sg = seg as object[]; if (sg != null && sg.Length > 0 && sg[0] is string) t.Append((string)sg[0]); }
            List<object> dict = new List<object>();
            if (single && root.Length > 1 && root[1] is object[])
            {
                foreach (object e in (object[])root[1])
                {
                    object[] ea = e as object[];
                    if (ea == null || ea.Length < 2 || !(ea[1] is object[])) continue;
                    List<string> terms = new List<string>();
                    foreach (object tm in (object[])ea[1]) if (tm is string && terms.Count < 4) terms.Add((string)tm);
                    dict.Add(new Dictionary<string, object> { { "pos", ea[0] as string ?? "" }, { "terms", terms } });
                }
            }
            string r = js.Serialize(new Dictionary<string, object> { { "q", q }, { "t", t.ToString().Trim() }, { "dict", dict } });
            lock (cache) cache[key] = r;
            return r;
        }

        // ───── AI 단어·숙어 뽑기 ─────
        public static bool AiReady { get { string e = Engine; return e != "google" && HasKey(e); } }

        public static string AiVocab(string sentence)
        {
            string e = Engine;
            if (e == "google" || !HasKey(e)) throw new Exception("noai");
            string key = "vocab:" + e + ":" + sentence;
            lock (cache) { string c; if (cache.TryGetValue(key, out c)) return c; }
            string sys = "You are an English vocabulary tutor for Korean learners. From the given English sentence (a speech transcript), pick the words that a Korean 9th-grade (middle school 3rd year) student would probably NOT know, " +
                         "and any idioms or phrasal verbs. Skip basic words, names of people and places, and numbers. Give short Korean meanings as used in this sentence. " +
                         "Answer ONLY with JSON in this form: {\"words\":[{\"w\":\"word (base form)\",\"pos\":\"명/동/형/부\",\"ko\":\"뜻\"}],\"idioms\":[{\"p\":\"idiom as base form\",\"ko\":\"뜻\"}]}. Use empty arrays if none.";
            string r = AiChat(e, sys, sentence, Key(e), Model(e));
            r = r.Trim();
            if (r.StartsWith("```")) { int i = r.IndexOf('\n'); r = i > 0 ? r.Substring(i + 1) : r; int j = r.LastIndexOf("```"); if (j >= 0) r = r.Substring(0, j); }
            int a = r.IndexOf('{'), b = r.LastIndexOf('}');
            if (a < 0 || b <= a) throw new Exception("AI 응답 형식 오류");
            r = r.Substring(a, b - a + 1);
            new JavaScriptSerializer().DeserializeObject(r);   // 형식 확인
            lock (cache) cache[key] = r;
            return r;
        }
    }
}
