// Decrade's Hotbar Macro, Windows engine.
// HotbarMacro.ps1 compiles this file with Add-Type (C# 5, .NET Framework 4), starts it, and opens the window in Edge.
// It presses the hotbar on timers, walks alt accounts, reads the Roblox screen, and serves the window's page
// from a small web server that only this PC can reach (127.0.0.1 plus a random token).
// Same logic as the Mac engine (files/mac/engine.js); longer jobs are iterators driven by one 5 ms loop.
// Rebuilt from Syspalk's Boosting Assistance Macro 1.4 (GNU LGPL 2.1).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DecradeHotbar
{
    public class OcrRequest
    {
        public string Path;
        public string Result;
        public string Error;
        public volatile bool Done;
    }

    public class Until
    {
        public Func<bool> Cond;
        public double Max;
        public Until(Func<bool> cond, double max) { Cond = cond; Max = max; }
    }

    class CoTask
    {
        public string Name;
        public bool ActiveClock;
        public Stack<IEnumerator> Stack = new Stack<IEnumerator>();
        public double Wake;
        public Func<bool> UntilCond;
        public double UntilMax;
        public bool Dead;
        public double End;
    }

    class Frame { public byte[] D; public int W; public int H; public int Stride; }
    class Hit { public int N; public double X; public double Y; public int W; public int H; }
    class Place { public bool Up; public bool Down; public bool Left; public bool Right; }
    class Cmd { public string Name; public int Idx; }
    class RbWin { public bool Found; public IntPtr Hwnd; public int X; public int Y; public int W; public int H; }

    public class Engine
    {
        public const string Version = "1.0.1";
        static readonly Dictionary<string, string> Links = new Dictionary<string, string> { { "discord", "https://discord.gg/SHFfw6W3hw" } };
        static readonly string[] Tags = { "alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliett", "kilo", "lima", "mike",
            "november", "oscar", "papa", "quebec", "romeo", "sierra", "tango", "uniform", "victor", "whiskey", "xray", "yankee", "zulu" };

        // ------------------------------------------------------------------ Win32
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion U; }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        static readonly Dictionary<string, int> VK = BuildVK();
        static readonly Dictionary<string, bool> Ext = BuildExt();
        static Dictionary<string, int> BuildVK()
        {
            var d = new Dictionary<string, int>();
            for (char c = 'a'; c <= 'z'; c++) d[c.ToString()] = 0x41 + (c - 'a');
            for (int i = 0; i <= 9; i++) { d[i.ToString()] = 0x30 + i; d["num" + i] = 0x60 + i; }
            for (int i = 1; i <= 15; i++) d["F" + i] = 0x6F + i;
            d["space"] = 0x20; d["tab"] = 0x09; d["enter"] = 0x0D; d["backspace"] = 0x08; d["capslock"] = 0x14;
            d["shift"] = 0x10; d["ctrl"] = 0x11; d["alt"] = 0x12; d["esc"] = 0x1B;
            d["`"] = 0xC0; d["-"] = 0xBD; d["="] = 0xBB; d["["] = 0xDB; d["]"] = 0xDD; d["\\"] = 0xDC; d[";"] = 0xBA; d["'"] = 0xDE;
            d[","] = 0xBC; d["."] = 0xBE; d["/"] = 0xBF;
            d["up"] = 0x26; d["down"] = 0x28; d["left"] = 0x25; d["right"] = 0x27; d["home"] = 0x24; d["end"] = 0x23;
            d["pgup"] = 0x21; d["pgdn"] = 0x22; d["delete"] = 0x2E; d["insert"] = 0x2D;
            d["num+"] = 0x6B; d["num-"] = 0x6D; d["num*"] = 0x6A; d["num/"] = 0x6F; d["num."] = 0x6E; d["numenter"] = 0x0D;
            d["mouse3"] = 0x04; d["mouse4"] = 0x05; d["mouse5"] = 0x06;
            return d;
        }
        static Dictionary<string, bool> BuildExt()
        {
            var d = new Dictionary<string, bool>();
            foreach (string k in new[] { "up", "down", "left", "right", "home", "end", "pgup", "pgdn", "delete", "insert", "num/", "numenter" }) d[k] = true;
            return d;
        }
        static bool IsMouse(string n) { return n == "mouse3" || n == "mouse4" || n == "mouse5"; }

        // ------------------------------------------------------------------ fields
        readonly object L = new object();
        readonly object ocrLock = new object();
        readonly JavaScriptSerializer Json;
        readonly Stopwatch watch = Stopwatch.StartNew();
        readonly string filesDir, uiDir, dataDir, settingsPath, statePath, logPath, tmpDir;
        Dictionary<string, object> S, DEF;
        readonly byte[] indexHtml, iconPng, defaultsJson;
        public readonly string Token;
        public int Port;
        TcpListener listener;
        Thread engineThread, httpThread;
        public volatile bool QuitRequested;
        public bool OcrAvailable = true;
        public bool Test;
        public List<string> Sink = new List<string>();
        readonly Queue<OcrRequest> ocrQueue = new Queue<OcrRequest>();
        double quitAt = -1, lastApi = -1;
        bool heartbeat;

        bool running, paused, listening, sending, chatTyping, capturing, front, selfFront, boostPending, mouseWant, mouseDown;
        double active, lastTick, startedAt, chatSince, selfUntil, lastFront, lastWin, lastPush, lastLogSave, lastRead, lastMicro, remoteHold, lastErr;
        int presses, sent, received, tag, cloudCount = 1, logVer, logSaved = -1;
        int lastTag = -100;                     // -100 = not read yet, -1 = read, no command seen
        double[] slotNext = new double[0];
        List<string> slotQueue = new List<string>(); string lastSlotKey = ""; double lastSlotAt = 0;
        string test = "";
        RbWin rb = new RbWin();
        readonly Dictionary<string, bool> want = new Dictionary<string, bool>();
        readonly Dictionary<string, bool> down = new Dictionary<string, bool>();
        readonly Dictionary<string, bool> prev = new Dictionary<string, bool>();
        readonly Dictionary<string, double> posted = new Dictionary<string, double>();
        readonly Dictionary<string, bool> warned = new Dictionary<string, bool>();
        readonly List<KeyValuePair<string, double>> ups = new List<KeyValuePair<string, double>>();
        List<CoTask> tasks = new List<CoTask>();
        readonly List<string> log = new List<string>();
        readonly Dictionary<uint, string> procNames = new Dictionary<uint, string>();
        double procNamesAt;
        Frame lastFrame;
        List<string> chatLines;

        public Engine(string filesDirectory, string dataDirectory)
        {
            filesDir = filesDirectory; uiDir = Path.Combine(filesDir, "ui"); dataDir = dataDirectory;
            settingsPath = Path.Combine(dataDir, "settings.json"); statePath = Path.Combine(dataDir, "state.json"); logPath = Path.Combine(dataDir, "log.txt");
            tmpDir = Path.Combine(Path.GetTempPath(), "DecradeHotbarMacro");
            Directory.CreateDirectory(dataDir); Directory.CreateDirectory(tmpDir);
            Json = new JavaScriptSerializer(); Json.MaxJsonLength = int.MaxValue; Json.RecursionLimit = 64;
            defaultsJson = File.ReadAllBytes(Path.Combine(filesDir, "defaults.json"));
            DEF = (Dictionary<string, object>)Json.DeserializeObject(Encoding.UTF8.GetString(defaultsJson));
            object saved = null;
            try { if (File.Exists(settingsPath)) saved = Json.DeserializeObject(File.ReadAllText(settingsPath, Encoding.UTF8)); } catch { saved = null; }
            // slot 1 belongs to the sprinkler since version 2: older saves with 7 slots start from the new slots
            var savedDict = saved as Dictionary<string, object>;
            if (savedDict != null && savedDict.ContainsKey("slots"))
            {
                object[] ss = savedDict["slots"] as object[];
                if (ss == null && savedDict["slots"] is ArrayList) ss = ((ArrayList)savedDict["slots"]).ToArray();
                object[] ds = DEF["slots"] as object[];
                if (ss == null || ds == null || ss.Length != ds.Length) savedDict.Remove("slots");
            }
            S = (Dictionary<string, object>)Merge(DEF, saved);
            try
            {
                if (File.Exists(statePath))
                {
                    var st = Json.DeserializeObject(File.ReadAllText(statePath, Encoding.UTF8)) as Dictionary<string, object>;
                    object t; if (st != null && st.TryGetValue("tag", out t)) tag = ((int)Convert.ToDouble(t, CultureInfo.InvariantCulture) % 26 + 26) % 26;
                }
            }
            catch { }
            LoadPremium();
            indexHtml = File.ReadAllBytes(Path.Combine(uiDir, "index.html"));
            iconPng = File.Exists(Path.Combine(uiDir, "icon.png")) ? File.ReadAllBytes(Path.Combine(uiDir, "icon.png")) : new byte[0];
            var rnd = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(rnd);
            Token = BitConverter.ToString(rnd).Replace("-", "").ToLowerInvariant();
        }

        // ------------------------------------------------------------------ settings helpers
        static bool IsNum(object o) { return o is int || o is long || o is double || o is decimal || o is float; }
        static object Merge(object def, object val)
        {
            var dd = def as Dictionary<string, object>;
            if (dd != null)
            {
                var vd = val as Dictionary<string, object>;
                var o = new Dictionary<string, object>();
                foreach (var kv in dd) { object v = null; if (vd != null) vd.TryGetValue(kv.Key, out v); o[kv.Key] = Merge(kv.Value, v); }
                return o;
            }
            object[] da = def as object[];
            if (da == null && def is ArrayList) da = ((ArrayList)def).ToArray();
            if (da != null)
            {
                object[] va = val as object[];
                if (va == null && val is ArrayList) va = ((ArrayList)val).ToArray();
                var o = new object[da.Length];
                for (int i = 0; i < da.Length; i++) o[i] = Merge(da[i], va != null && i < va.Length ? va[i] : null);
                return o;
            }
            if (val == null) return def;
            if (def is bool) return val is bool ? val : def;
            if (IsNum(def))
            {
                try { double d = Convert.ToDouble(val, CultureInfo.InvariantCulture); if (!double.IsNaN(d) && !double.IsInfinity(d)) return d; } catch { }
                return Convert.ToDouble(def, CultureInfo.InvariantCulture);
            }
            if (def is string) return Convert.ToString(val, CultureInfo.InvariantCulture);
            return val;
        }
        object Get(string path)
        {
            object o = S;
            foreach (string k in path.Split('.'))
            {
                if (o == null) return null;
                var d = o as Dictionary<string, object>;
                if (d != null) { object v; o = d.TryGetValue(k, out v) ? v : null; continue; }
                var a = o as object[];
                if (a != null) { int i; o = (int.TryParse(k, out i) && i >= 0 && i < a.Length) ? a[i] : null; continue; }
                return null;
            }
            return o;
        }
        string Str(string p) { object v = Get(p); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
        double Num(string p) { object v = Get(p); if (v == null) return 0; try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; } }
        bool Bool(string p) { object v = Get(p); return v is bool && (bool)v; }
        void Set(string path, object value)
        {
            string[] ks = path.Split('.'); object o = S;
            for (int i = 0; i < ks.Length - 1; i++)
            {
                var d = o as Dictionary<string, object>;
                if (d != null) { object v; o = d.TryGetValue(ks[i], out v) ? v : null; continue; }
                var a = o as object[]; int n;
                o = (a != null && int.TryParse(ks[i], out n) && n >= 0 && n < a.Length) ? a[n] : null;
                if (o == null) return;
            }
            var last = o as Dictionary<string, object>;
            if (last != null) last[ks[ks.Length - 1]] = value;
        }
        int SlotCount { get { var a = Get("slots") as object[]; return a == null ? 0 : a.Length; } }
        string Mode { get { return Str("mode") == "alt" ? "alt" : "main"; } }
        void SaveSettings() { try { File.WriteAllText(settingsPath, Json.Serialize(S), new UTF8Encoding(false)); } catch { } }
        void SaveState() { if (Test) return; try { File.WriteAllText(statePath, "{\"tag\":" + tag + "}"); } catch { } }

        double Now() { return Test ? fake : watch.Elapsed.TotalMilliseconds; }
        void Log(string msg)
        {
            lock (log)
            {
                log.Add("[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + msg);
                if (log.Count > 300) log.RemoveRange(0, log.Count - 300);
                logVer++;
            }
            if (Test) Console.WriteLine(msg);
        }
        void WarnOnce(string k, string msg) { if (!warned.ContainsKey(k)) { warned[k] = true; Log(msg); } }
        static string CleanWord(string w) { var s = Regex.Replace((w ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); return s.Length > 16 ? s.Substring(0, 16) : s; }
        static string Squash(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); }

        // ------------------------------------------------------------------ premium
        // The alt account is premium. A key looks like DHM1.<buyer name>.<signature>. Only the owner's
        // "Make Premium Key" tool can sign one; here it is checked against the owner's public key (P-256).
        const string PremiumPub = "BGPCRLBYydxPjCTpMJfOR6pjEnUNiVB8KB46o4oBW/CywXiiI+KigmfhZwdEpWugsiv4Ru78GbjkdoEpb3Mh+NQ=";
        bool premOn;
        string premName = "", premMsg = "", premPrice = "$1.99", premUrl = "https://discord.gg/SHFfw6W3hw";
        static byte[] FromB64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            while (s.Length % 4 != 0) s += "=";
            return Convert.FromBase64String(s);
        }
        public static string CheckKey(string key)
        {
            if (key == null) return null;
            key = Regex.Replace(key, "\\s+", "");
            Match m = Regex.Match(key, "^DHM1\\.([A-Za-z0-9_-]{1,64})\\.([A-Za-z0-9_-]{86})$");
            if (!m.Success) return null;
            try
            {
                string name = new UTF8Encoding(false, true).GetString(FromB64Url(m.Groups[1].Value));
                byte[] sig = FromB64Url(m.Groups[2].Value);
                if (name.Length == 0 || name.Length > 32 || sig.Length != 64) return null;
                byte[] pub = Convert.FromBase64String(PremiumPub);
                byte[] blob = new byte[72];
                BitConverter.GetBytes(0x31534345).CopyTo(blob, 0);      // "ECS1": a P-256 public key
                BitConverter.GetBytes(32).CopyTo(blob, 4);
                Buffer.BlockCopy(pub, 1, blob, 8, 64);
                using (CngKey k = CngKey.Import(blob, CngKeyBlobFormat.EccPublicBlob))
                using (ECDsaCng ec = new ECDsaCng(k))
                {
                    ec.HashAlgorithm = CngAlgorithm.Sha256;
                    return ec.VerifyData(Encoding.UTF8.GetBytes("DHM1|" + name), sig) ? name : null;
                }
            }
            catch { return null; }
        }
        void LoadPremium()
        {
            try
            {
                string sp = Path.Combine(filesDir, "store.json");
                var store = File.Exists(sp) ? Json.DeserializeObject(File.ReadAllText(sp, Encoding.UTF8)) as Dictionary<string, object> : null;
                object v;
                if (store != null && store.TryGetValue("price", out v) && v is string && ((string)v).Length <= 12) premPrice = (string)v;
                if (store != null && store.TryGetValue("buyUrl", out v) && v is string && Regex.IsMatch((string)v, "^https://[^\\s\"'<>\\\\]+$")) premUrl = (string)v;
            }
            catch { }
            string lp = Path.Combine(dataDir, "license.txt");
            string name = null;
            try { if (File.Exists(lp)) name = CheckKey(File.ReadAllText(lp)); } catch { }
            premOn = name != null; premName = name ?? "";
            EnforcePremium();
        }
        void UnlockPremium(string key)
        {
            string name = CheckKey(key);
            if (name == null) { premMsg = "That key doesn't work. Copy the whole key, it starts with DHM1."; return; }
            premOn = true; premName = name; premMsg = "";
            if (!Test) { try { File.WriteAllText(Path.Combine(dataDir, "license.txt"), Regex.Replace(key, "\\s+", "") + "\r\n"); } catch { } }
            Log("Premium unlocked for " + name + ". Thanks for supporting the macro");
        }
        void EnforcePremium() { if (!premOn && S != null && Mode == "alt") Set("mode", "main"); }

        // ------------------------------------------------------------------ keyboard + mouse
        bool IsDown(string name)
        {
            int vk; if (string.IsNullOrEmpty(name) || !VK.TryGetValue(name, out vk)) return false;
            if (Test) return TestHeld.ContainsKey(name);
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }
        public Dictionary<string, bool> TestHeld = new Dictionary<string, bool>();

        void SendKey(int vk, bool isDown, bool extended)
        {
            var inp = new INPUT[1];
            inp[0].type = 1;
            ushort scan = (ushort)MapVirtualKey((uint)vk, 0);
            uint flags = isDown ? 0u : 2u;
            if (extended) flags |= 1u;
            if (scan != 0) flags |= 8u;                     // KEYEVENTF_SCANCODE: games read scan codes
            inp[0].U.ki.wVk = (ushort)vk; inp[0].U.ki.wScan = scan; inp[0].U.ki.dwFlags = flags;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }
        void KeyEv(string name, bool isDown)
        {
            int vk; if (string.IsNullOrEmpty(name) || IsMouse(name) || !VK.TryGetValue(name, out vk)) return;
            posted[name] = Now();
            if (Test) { Sink.Add((isDown ? "+" : "-") + name); return; }
            SendKey(vk, isDown, Ext.ContainsKey(name));
        }
        bool Tap(string name)
        {
            if (string.IsNullOrEmpty(name) || IsMouse(name) || !VK.ContainsKey(name)) return false;
            if (down.ContainsKey(name)) { KeyEv(name, false); down.Remove(name); }
            KeyEv(name, true);
            ups.Add(new KeyValuePair<string, double>(name, Now() + Math.Max(10, Math.Min(200, Num("game.keyHold") > 0 ? Num("game.keyHold") : 30))));
            return true;
        }
        void FlushUps(double now)
        {
            for (int i = ups.Count - 1; i >= 0; i--)
                if (now >= ups[i].Value) { if (!down.ContainsKey(ups[i].Key)) KeyEv(ups[i].Key, false); ups.RemoveAt(i); }
        }
        void MouseEv(bool isDown)
        {
            if (Test) { Sink.Add(isDown ? "+click" : "-click"); return; }
            var inp = new INPUT[1];
            inp[0].type = 0;
            inp[0].U.mi.dwFlags = isDown ? 0x0002u : 0x0004u;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }
        bool CursorInRoblox()
        {
            if (Test) return true;
            if (!rb.Found) return false;
            POINT p; if (!GetCursorPos(out p)) return false;
            return p.X >= rb.X && p.X < rb.X + rb.W && p.Y >= rb.Y && p.Y < rb.Y + rb.H;
        }
        void SyncHeld(bool live)
        {
            foreach (string k in new List<string>(down.Keys)) if (!live || !want.ContainsKey(k)) { KeyEv(k, false); down.Remove(k); }
            if (live) foreach (string k in new List<string>(want.Keys)) if (!down.ContainsKey(k)) { KeyEv(k, true); down[k] = true; }
            bool m = live && mouseWant && (mouseDown || CursorInRoblox());
            if (m != mouseDown) { MouseEv(m); mouseDown = m; }
        }
        void ReleaseAll()
        {
            want.Clear(); mouseWant = false;
            SyncHeld(false);
            foreach (var u in ups) KeyEv(u.Key, false);
            ups.Clear(); slotQueue.Clear();
        }
        void TypeChar(char ch)
        {
            string lower = ch.ToString().ToLowerInvariant();
            string name = ch == ' ' ? "space" : lower;
            if (!VK.ContainsKey(name)) return;
            bool up = ch.ToString() != lower;
            if (up) KeyEv("shift", true);
            KeyEv(name, true);
            if (!Test) Thread.Sleep(10);
            KeyEv(name, false);
            if (up) KeyEv("shift", false);
        }

        // ------------------------------------------------------------------ Roblox window + front app
        string ProcName(uint pid)
        {
            if (Now() - procNamesAt > 10000) { procNames.Clear(); procNamesAt = Now(); }
            string n;
            if (procNames.TryGetValue(pid, out n)) return n;
            try { using (var p = Process.GetProcessById((int)pid)) n = p.ProcessName; } catch { n = ""; }
            procNames[pid] = n;
            return n;
        }
        static string Title(IntPtr h) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); return sb.ToString(); }
        static bool IsRobloxName(string n) { return n == "RobloxPlayerBeta" || n == "RobloxPlayer" || n == "Roblox"; }
        void PollFront()
        {
            if (Test) return;
            IntPtr fg = GetForegroundWindow();
            front = false; selfFront = false;
            if (fg == IntPtr.Zero) return;
            uint pid; GetWindowThreadProcessId(fg, out pid);
            string title = Title(fg);
            if (IsRobloxName(ProcName(pid)) || (title == "Roblox" && ProcName(pid) != "RobloxStudioBeta")) { front = true; rb.Hwnd = fg; }
            else if (title.StartsWith("Decrade's Hotbar Macro")) selfFront = true;
        }
        void PollWindow()
        {
            if (Test) return;
            IntPtr h = rb.Hwnd;
            if (h == IntPtr.Zero || !IsWindow(h))
            {
                h = IntPtr.Zero;
                foreach (string n in new[] { "RobloxPlayerBeta", "RobloxPlayer", "Windows10Universal" })
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    foreach (var p in ps)
                    {
                        try { if (h == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero && (n != "Windows10Universal" || p.MainWindowTitle == "Roblox")) h = p.MainWindowHandle; } catch { }
                        p.Dispose();
                    }
                    if (h != IntPtr.Zero) break;
                }
            }
            var w = new RbWin(); w.Hwnd = h;
            if (h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h))
            {
                RECT cr; POINT p = new POINT();
                if (GetClientRect(h, out cr) && ClientToScreen(h, ref p) && cr.Right >= 300 && cr.Bottom >= 200)
                { w.Found = true; w.X = p.X; w.Y = p.Y; w.W = cr.Right; w.H = cr.Bottom; }
            }
            rb = w;
        }
        bool FocusRoblox()
        {
            if (Test) return true;
            PollWindow();
            IntPtr h = rb.Hwnd;
            if (h == IntPtr.Zero) return false;
            if (IsIconic(h)) ShowWindow(h, 9);
            SendKey(0x12, true, false); SendKey(0x12, false, false);   // a tap of Alt lets a background app bring a window forward
            SetForegroundWindow(h);
            return true;
        }

        // ------------------------------------------------------------------ tasks
        CoTask AddTask(string name, IEnumerable body, bool activeClock)
        {
            var t = new CoTask(); t.Name = name; t.ActiveClock = activeClock; t.Stack.Push(body.GetEnumerator());
            tasks.Add(t); return t;
        }
        CoTask FindTask(string name) { foreach (var t in tasks) if (!t.Dead && t.Name == name) return t; return null; }
        void KillTask(string name)
        {
            foreach (var t in tasks)
                if (!t.Dead && (name == null || t.Name == name))
                {
                    t.Dead = true;
                    foreach (IEnumerator e in t.Stack) { var d = e as IDisposable; if (d != null) { try { d.Dispose(); } catch { } } }
                }
        }
        void RunTasks(double now, bool live)
        {
            foreach (var t in tasks.ToArray())
            {
                if (t.Dead || (t.ActiveClock && !live)) continue;
                double clock = t.ActiveClock ? active : now;
                if (t.UntilCond != null) { if (!t.UntilCond() && now < t.UntilMax) continue; t.UntilCond = null; }
                else if (clock < t.Wake) continue;
                int guard = 0;
                while (!t.Dead && guard++ < 10000)
                {
                    if (t.Stack.Count == 0) { t.Dead = true; break; }
                    IEnumerator top = t.Stack.Peek();
                    bool more;
                    try { more = top.MoveNext(); }
                    catch (Exception ex) { t.Dead = true; Log("Problem in " + t.Name + ": " + ex.Message); if (t.Name == "walker") want.Clear(); break; }
                    if (t.Dead) break;
                    if (!more) { t.Stack.Pop(); continue; }
                    object v = top.Current;
                    if (v is IEnumerable && !(v is string)) { t.Stack.Push(((IEnumerable)v).GetEnumerator()); continue; }
                    if (IsNum(v)) { t.Wake = (t.ActiveClock ? active : Now()) + Convert.ToDouble(v, CultureInfo.InvariantCulture); break; }
                    var u = v as Until;
                    if (u != null) { t.UntilCond = u.Cond; t.UntilMax = Now() + u.Max; break; }
                    t.Wake = clock; break;
                }
            }
            tasks.RemoveAll(x => x.Dead);
        }

        // ------------------------------------------------------------------ run / pause / stop
        void StartRun(string why)
        {
            if (running) { if (paused) TogglePause(); return; }
            if (Mode == "alt" && !premOn) { Log("The alt account is a premium feature. Unlock it on the Alt account page"); return; }
            KillTask("remote"); listening = false;
            running = true; paused = false; active = 0; startedAt = Now();
            int n = SlotCount; slotNext = new double[n];
            for (int i = 0; i < n; i++) slotNext[i] = Math.Max(0, Num("slots." + i + ".after")) * 1000;
            presses = 0; chatTyping = false; cloudCount = 1; boostPending = false;
            int on = 0; for (int i = 0; i < n; i++) if (Bool("slots." + i + ".on") && Str("slots." + i + ".key") != "") on++;
            string pat = Str("alt.pattern");
            Log("Started" + (why != null ? " (" + why + ")" : "") + ", " + (Mode == "alt" ? "alt account, " + (pat == "none" ? "standing still" : pat + " size " + Num("alt.size")) + ", " : "")
                + on + " hotbar slot" + (on == 1 ? "" : "s") + " on");
            if (Mode == "alt") AddTask("walker", AltLoop(), true);
            if (!front && Bool("game.robloxOnly")) Log("Waiting for Roblox to be in front");
        }
        void TogglePause()
        {
            if (!running) return;
            paused = !paused;
            Log(paused ? "Paused" : "Resumed");
        }
        void StopRun(string why)
        {
            if (!running && !listening) return;
            bool was = running;
            KillTask(null); ReleaseAll();
            running = false; paused = false; listening = false; sending = false; chatTyping = false;
            if (was) Log("Stopped" + (why != null ? " (" + why + ")" : "") + " after " + presses + " presses");
            else Log("Stopped waiting for the main");
            remoteHold = Now() + 1500;
        }
        bool LiveNow() { return running && !paused && !sending && !chatTyping && (front || !Bool("game.robloxOnly")); }

        void RunSlots()
        {
            int n = Math.Min(SlotCount, slotNext.Length);
            for (int i = 0; i < n; i++)
            {
                string pre = "slots." + i + ".";
                double every = Num(pre + "every");
                string key = Str(pre + "key");
                if (!Bool(pre + "on") || key == "" || every < 50) continue;
                if (active >= slotNext[i])
                {
                    PressSlot(key);
                    int times = (int)Math.Max(1, Math.Min(20, Math.Round(Num(pre + "times"))));
                    if (times > 1) { KillTask("burst" + i); AddTask("burst" + i, BurstTask(key, times - 1, Math.Max(50, Math.Min(UseGap, (int)Math.Floor(every / times)))), true); }
                    slotNext[i] += every;
                    if (slotNext[i] <= active) slotNext[i] = active + every;
                }
            }
        }
        // Bee Swarm ignores an item that is still on cooldown. Stingers have a 1 second cooldown and Star Saw needs all 3
        // to count, so extra presses are 1.5 s apart, or spread over the slot's own time when that is shorter.
        const int UseGap = 1500;
        const int KeyGap = 80;   // two different slots never press in the same moment
        IEnumerable BurstTask(string key, int n, int gap) { for (int k = 0; k < n; k++) { yield return gap; PressSlot(key); } }
        void PressSlot(string key) { if (!slotQueue.Contains(key)) slotQueue.Add(key); }
        void FlushSlots(double now)
        {
            while (slotQueue.Count > 0)
            {
                string key = slotQueue[0];
                if (key != lastSlotKey && now - lastSlotAt < KeyGap) return;
                slotQueue.RemoveAt(0);
                if (Tap(key)) { presses++; lastSlotKey = key; lastSlotAt = now; }
            }
        }
        void ReconcileSlots()
        {
            if (!running) return;
            int n = SlotCount;
            if (slotNext.Length != n) { var a = new double[n]; for (int i = 0; i < n; i++) a[i] = i < slotNext.Length ? slotNext[i] : active; slotNext = a; }
            for (int i = 0; i < n; i++)
            {
                double every = Num("slots." + i + ".every");
                if (Bool("slots." + i + ".on") && slotNext[i] > active + every) slotNext[i] = active + every;
            }
        }

        // ------------------------------------------------------------------ hotkeys, command keys, chat typing
        void PollKeys(double now)
        {
            var keys = new Dictionary<string, bool>();
            foreach (string k in new[] { Str("hotkeys.start"), Str("hotkeys.pause"), Str("hotkeys.stop"), "enter", "esc", Str("game.chatKey"),
                Str("commands.boost"), Str("commands.start"), Str("commands.stop") }) if (k != "") keys[k] = true;
            var edges = new Dictionary<string, bool>();
            foreach (string k in keys.Keys)
            {
                bool d = IsDown(k);
                bool was; prev.TryGetValue(k, out was);
                double p; posted.TryGetValue(k, out p);
                if (d && !was && !(posted.ContainsKey(k) && now - p < 200)) edges[k] = true;
                prev[k] = d;
            }
            if (capturing || now < selfUntil) return;
            string hs = Str("hotkeys.start"), hp = Str("hotkeys.pause"), hx = Str("hotkeys.stop");
            bool rbOrSelf = front || selfFront;
            if (hx != "" && edges.ContainsKey(hx) && rbOrSelf && (running || listening)) { StopRun("hotkey"); return; }
            if (hp != "" && edges.ContainsKey(hp) && rbOrSelf && running) { TogglePause(); return; }
            if (hs != "" && edges.ContainsKey(hs) && front) { StartRun("hotkey"); return; }
            if (Mode != "main" || !running) return;
            string ck = Str("game.chatKey");
            if (Bool("game.chatPause") && front && !sending)
            {
                if (!chatTyping && ck != "" && edges.ContainsKey(ck)) { chatTyping = true; chatSince = now; ReleaseAll(); }
                else if (chatTyping && (edges.ContainsKey("enter") || edges.ContainsKey("esc") || now - chatSince > 60000)) chatTyping = false;
            }
            if (!chatTyping) chatSince = now;
            if (Bool("commands.on") && front && !sending && !chatTyping && !paused)
            {
                foreach (string cmd in new[] { "boost", "start", "stop" })
                {
                    string key = Str("commands." + cmd);
                    if (key != "" && edges.ContainsKey(key)) { SendCommand(cmd); break; }
                }
            }
        }

        // ------------------------------------------------------------------ chat
        IEnumerable ChatTask(string text)
        {
            sending = true; selfUntil = Now() + 60000;
            ReleaseAll();
            yield return 80;
            KeyEv("/", true); yield return 25; KeyEv("/", false);
            yield return 180;
            foreach (char ch in text) { TypeChar(ch); yield return 18; }
            yield return 80;
            KeyEv("enter", true); yield return 25; KeyEv("enter", false);
            yield return 150;
            sending = false; selfUntil = Now() + 300;
        }
        void SendCommand(string cmd)
        {
            if (sending || FindTask("chat") != null) return;
            string word = CleanWord(Str("commands.word")); if (word == "") word = "hotbar";
            string t = Tags[tag % 26];
            tag = (tag + 1) % 26; SaveState(); sent++;
            Log("Sent \"" + word + " " + cmd + " " + t + "\" to your alts");
            AddTask("chat", ChatTask(word + " " + cmd + " " + t), false);
        }
        IEnumerable SendNowTask(string cmd)
        {
            if (!front) { FocusRoblox(); yield return new Until(() => front, 2500); yield return 400; }
            if (!front) { Log("Couldn't bring Roblox to the front, nothing sent"); yield break; }
            SendCommand(cmd);
        }
        List<Cmd> ParseCommands(List<string> lines)
        {
            string word = CleanWord(Str("commands.word")); if (word == "") word = "hotbar";
            var re = new Regex(word + " ?(boost|start|stop) ?([a-z])[a-z]*");
            string name = Squash(Str("alt.mainName"));
            var outp = new List<Cmd>();
            for (int i = 0; i < lines.Count; i++)
            {
                string t = Regex.Replace((lines[i] ?? "").ToLowerInvariant(), "[^a-z0-9]+", " ");
                var m = re.Match(t); if (!m.Success) continue;
                if (name != "" && Squash(lines[i]).IndexOf(name, StringComparison.Ordinal) < 0 && !(i > 0 && Squash(lines[i - 1]).IndexOf(name, StringComparison.Ordinal) >= 0)) continue;
                var c = new Cmd(); c.Name = m.Groups[1].Value; c.Idx = m.Groups[2].Value[0] - 'a';
                outp.Add(c);
            }
            return outp;
        }
        List<Cmd> NewCommands(List<string> lines, double now)
        {
            var cmds = ParseCommands(lines);
            bool stale = now - lastRead > 120000;
            lastRead = now;
            var outp = new List<Cmd>();
            if (lastTag == -100 || stale) { lastTag = cmds.Count > 0 ? cmds[cmds.Count - 1].Idx : -1; return outp; }
            foreach (var c in cmds)
            {
                int d = lastTag < 0 ? 1 : ((c.Idx - lastTag) % 26 + 26) % 26;
                if (d >= 1 && d <= 12) { outp.Add(c); lastTag = c.Idx; }
            }
            return outp;
        }

        // ------------------------------------------------------------------ screen reading
        Bitmap CaptureClient()
        {
            if (!rb.Found) return null;
            int w = rb.W, h = rb.H;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            try
            {
                if (front && GetForegroundWindow() == rb.Hwnd)
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(rb.X, rb.Y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                }
                else
                {
                    RECT wr; GetWindowRect(rb.Hwnd, out wr);
                    int ww = wr.Right - wr.Left, wh = wr.Bottom - wr.Top;
                    if (ww <= 0 || wh <= 0) { bmp.Dispose(); return null; }
                    using (var full = new Bitmap(ww, wh, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(full)) { IntPtr hdc = g.GetHdc(); try { PrintWindow(rb.Hwnd, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
                        using (var g2 = Graphics.FromImage(bmp))
                            g2.DrawImage(full, new Rectangle(0, 0, w, h), new Rectangle(rb.X - wr.Left, rb.Y - wr.Top, w, h), GraphicsUnit.Pixel);
                    }
                }
                return bmp;
            }
            catch { bmp.Dispose(); return null; }
        }
        static Frame ToFrame(Bitmap src)
        {
            int w = Math.Min(640, src.Width);
            int h = Math.Max(1, (int)Math.Round(src.Height * (double)w / src.Width));
            using (var small = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(src, new Rectangle(0, 0, w, h)); }
                BitmapData data = small.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var f = new Frame(); f.W = w; f.H = h; f.Stride = Math.Abs(data.Stride); f.D = new byte[f.Stride * h];
                    Marshal.Copy(data.Scan0, f.D, 0, f.D.Length);
                    return f;
                }
                finally { small.UnlockBits(data); }
            }
        }
        Frame CaptureSmall()
        {
            if (Test) return lastFrame;
            if (!rb.Found) return null;
            using (var b = CaptureClient()) { if (b == null) return null; return ToFrame(b); }
        }
        // colours from the original macro's pictures: the sprinkler (01d8ff / 01ffff), a grown planter (1fe744) and a full bag (f70017)
        static bool LookSprinkler(int r, int g, int b) { return r <= 70 && g >= 195 && b >= 215; }
        static bool LookPlanter(int r, int g, int b) { return r <= 90 && g >= 195 && b <= 120 && g - r >= 110; }
        static bool LookBag(int r, int g, int b) { return r >= 215 && g <= 45 && b <= 70; }
        static Hit Scan(Frame f, Func<int, int, int, bool> test, double y0f, double y1f)
        {
            int y0 = (int)Math.Floor(f.H * y0f), y1 = (int)Math.Floor(f.H * y1f), st = f.W >= 200 ? 2 : 1;
            int n = 0; double sx = 0, sy = 0;
            for (int y = y0; y < y1; y += st)
            {
                int o = y * f.Stride;
                for (int x = 0; x < f.W; x += st, o += 4 * st)
                    if (test(f.D[o + 2], f.D[o + 1], f.D[o])) { n++; sx += x; sy += y; }
            }
            var hit = new Hit(); hit.N = n; hit.W = f.W; hit.H = f.H;
            if (n > 0) { hit.X = sx / n; hit.Y = sy / n; }
            return hit;
        }
        static Place PlaceOf(Hit f)
        {
            if (f == null || f.N < 3) return null;
            var p = new Place();
            p.Up = f.Y < f.H / 2.2; p.Down = f.Y > f.H / 1.8; p.Left = f.X < f.W / 2.2; p.Right = f.X > f.W / 1.8;
            return p;
        }
        Hit FindTarget(Frame f) { return Str("alt.align") == "planter" ? Scan(f, LookPlanter, 0.1, 0.85) : Scan(f, LookSprinkler, 0.1, 0.85); }
        static bool BagFull(Frame f) { return Scan(f, LookBag, 0, 0.14).N >= 2; }

        // the chat sits in the top-left of the window: crop it, make it a bit bigger, and hand it to Windows' text recognition
        IEnumerable ReadChat()
        {
            chatLines = null;
            if (Test) { chatLines = TestChat; yield break; }
            if (!OcrAvailable) { WarnOnce("ocr", "Text recognition isn't available on this PC, so the alt can't read the chat"); yield break; }
            if (!rb.Found) yield break;
            string path = Path.Combine(tmpDir, "chat.png");
            bool savedPng = false;
            using (var b = CaptureClient())
            {
                if (b == null) yield break;
                int cw = (int)(b.Width * 0.55), ch = (int)(b.Height * 0.64);
                double scale = ch < 800 ? 1.6 : 1.0;
                scale = Math.Min(scale, 2600.0 / Math.Max(cw, ch));
                int ow = Math.Max(1, (int)(cw * scale)), oh = Math.Max(1, (int)(ch * scale));
                using (var crop = new Bitmap(ow, oh, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(crop)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(b, new Rectangle(0, 0, ow, oh), new Rectangle(0, 0, cw, ch), GraphicsUnit.Pixel); }
                    try { crop.Save(path, ImageFormat.Png); savedPng = true; } catch { savedPng = false; }
                }
            }
            if (!savedPng) yield break;
            var req = new OcrRequest(); req.Path = path;
            lock (ocrLock) ocrQueue.Enqueue(req);
            yield return new Until(() => req.Done, 8000);
            if (!req.Done) { WarnOnce("ocrslow", "Reading the chat took too long"); yield break; }
            if (req.Error != null) { WarnOnce("ocrerr", "Couldn't read the chat: " + req.Error); yield break; }
            chatLines = new List<string>((req.Result ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }
        public List<string> TestChat = new List<string>();
        public OcrRequest NextOcr() { lock (ocrLock) return ocrQueue.Count > 0 ? ocrQueue.Dequeue() : null; }

        // ------------------------------------------------------------------ alt account
        static string DirKey(char d) { return d == 'f' ? "w" : d == 'l' ? "a" : d == 'b' ? "s" : "d"; }
        IEnumerable Walk(double ms, char dir) { string k = DirKey(dir); want[k] = true; yield return Math.Max(0, ms); want.Remove(k); }
        IEnumerable Zigzag(double size)
        {
            size *= 8; if (size < 80) { yield return 5000; yield break; }
            double sh = size / 6;
            for (int i = 0; i < 2; i++) { yield return Walk(size, 'f'); yield return Walk(sh, 'r'); yield return Walk(size, 'b'); yield return Walk(sh, 'r'); }
            for (int i = 0; i < 2; i++) { yield return Walk(size, 'f'); yield return Walk(sh, 'l'); yield return Walk(size, 'b'); yield return Walk(sh, 'l'); }
        }
        IEnumerable ZigzagPP(double size)
        {
            size *= 8; if (size < 80) { yield return 5000; yield break; }
            double side = size / 5, ret = side * 4, sidez = side * 0.8;
            for (int i = 0; i < 2; i++) { yield return Walk(sidez, 'r'); yield return Walk(size, 'f'); yield return Walk(side, 'r'); yield return Walk(size, 'b'); }
            yield return Walk(ret, 'l'); yield return Walk(size, 'f');
            for (int i = 0; i < 2; i++) { yield return Walk(side, 'r'); yield return Walk(size, 'b'); yield return Walk(side, 'r'); yield return Walk(size, 'f'); }
            yield return Walk(ret, 'l'); yield return Walk(size, 'b');
        }
        IEnumerable Squares(double size)
        {
            size *= 3; if (size < 15) { yield return 5000; yield break; }
            double x = size;
            for (int i = 0; i < 3; i++) { yield return Walk(size, 'f'); yield return Walk(size, 'r'); yield return Walk(size, 'b'); yield return Walk(size, 'l'); size += x; }
        }
        IEnumerable Spider(double size)
        {
            for (int i = 0; i < 15; i++) { yield return Walk(150, 'f'); yield return Walk(100, 'l'); }
            yield return Walk(1500, 'b'); yield return Walk(1000, 'r');
            for (int i = 0; i < 3; i++) yield return ZigzagPP(size);
            yield return Walk(400, 'f');
        }
        IEnumerable Pattern()
        {
            double size = Math.Max(0, Num("alt.size"));
            string p = Str("alt.pattern");
            mouseWant = Bool("alt.click");
            if (p == "zigzag") yield return Zigzag(size);
            else if (p == "zigzag++") yield return ZigzagPP(size);
            else if (p == "squares") yield return Squares(size);
            else if (p == "spider") yield return Spider(size);
            else yield return 1000;
            mouseWant = false;
            yield return 30;
        }
        IEnumerable WalkWhile(string key, string side)
        {
            double end = active + 2000;
            want[key] = true;
            while (active < end)
            {
                yield return 60;
                Frame f = CaptureSmall(); if (f == null) break;
                Place p = PlaceOf(FindTarget(f));
                if (p == null) break;
                bool still = side == "up" ? p.Up : side == "down" ? p.Down : side == "left" ? p.Left : p.Right;
                if (!still) break;
            }
            want.Remove(key);
            yield return 40;
        }
        IEnumerable AlignAndBag()
        {
            string align = Str("alt.align");
            bool micro = Bool("alt.micro") && Str("alt.microKey") != "";
            if (align == "off" && !micro) yield break;
            Frame f = CaptureSmall(); if (f == null) yield break;
            if (micro && BagFull(f) && Now() - lastMicro > 10000) { lastMicro = Now(); Tap(Str("alt.microKey")); Log("Bag full, used a Micro-Converter"); }
            if (align == "off") yield break;
            Place p = PlaceOf(FindTarget(f));
            if (p == null) { WarnOnce("noTarget", "Can't see the " + (align == "planter" ? "planter" : "sprinkler") + ", walking without it. Run the check on the Alt account page"); yield break; }
            warned.Remove("noTarget");
            if (p.Up) yield return WalkWhile("w", "up"); else if (p.Down) yield return WalkWhile("s", "down");
            f = CaptureSmall(); if (f == null) yield break;
            p = PlaceOf(FindTarget(f)); if (p == null) yield break;
            if (p.Left) yield return WalkWhile("a", "left"); else if (p.Right) yield return WalkWhile("d", "right");
        }
        IEnumerable UseBoost()
        {
            Log("Boost from your main");
            if (Bool("alt.jellybeans.on") && Str("alt.jellybeans.key") != "")
            { Tap(Str("alt.jellybeans.key")); yield return 80; Tap("shift"); yield return 3000; Tap("shift"); yield return 100; }
            if (Bool("alt.cloud.on") && Str("alt.cloud.key") != "")
            {
                double every = Num("alt.cloud.every"); if (every < 1) every = 1;
                if (every <= cloudCount) { Tap(Str("alt.cloud.key")); cloudCount = 1; Log("Used a cloud vial"); } else cloudCount++;
            }
            if (Bool("alt.gumdrops.on") && Str("alt.gumdrops.key") != "")
            {
                double secs = Num("alt.gumdrops.seconds"); if (secs < 1) secs = 40;
                double end = active + secs * 1000;
                CoTask t = FindTask("gumdrops");
                if (t != null) t.End = end;
                else { CoTask nt = AddTask("gumdrops", GumdropTask(), true); nt.End = end; }
            }
        }
        IEnumerable GumdropTask()
        {
            yield return 0;                                   // End is set right after the task is made
            for (;;)
            {
                CoTask me = FindTask("gumdrops");
                if (me == null || active >= me.End || !running) yield break;
                Tap(Str("alt.gumdrops.key"));
                yield return 250;
            }
        }
        IEnumerable ListenOnce()
        {
            yield return ReadChat();
            if (chatLines == null) yield break;
            foreach (var c in NewCommands(chatLines, Now()))
            {
                received++;
                if (c.Name == "boost") boostPending = true;
                else if (c.Name == "stop" && Bool("alt.remote")) { Log("Your main said stop"); AddTask("disarm", DisarmTask(), false); yield break; }
            }
        }
        IEnumerable AltLoop()
        {
            for (;;)
            {
                yield return Pattern();
                yield return AlignAndBag();
                if (Bool("alt.listen")) yield return ListenOnce();
                if (boostPending) { boostPending = false; yield return UseBoost(); }
            }
        }
        IEnumerable DisarmTask()
        {
            KillTask("walker"); KillTask("gumdrops"); ReleaseAll();
            yield return ChatTask("DISARMED");
            StopRun("stopped by your main");
        }
        IEnumerable ArmTask()
        {
            if (!front) { FocusRoblox(); yield return new Until(() => front, 3000); }
            yield return 700;
            yield return ChatTask("ARMED");
            StartRun("started by your main");
        }
        IEnumerable RemoteWait()
        {
            listening = true; Log("Waiting for your main to send Start");
            for (;;)
            {
                if (rb.Found)
                {
                    yield return ReadChat();
                    if (chatLines != null)
                        foreach (var c in NewCommands(chatLines, Now()))
                        {
                            received++;
                            if (c.Name == "start") { Log("Your main said start"); listening = false; AddTask("arm", ArmTask(), false); yield break; }
                        }
                }
                yield return 2000;
            }
        }
        bool RemoteWanted() { return premOn && Mode == "alt" && Bool("alt.listen") && Bool("alt.remote") && !running && !(Now() < remoteHold); }

        IEnumerable TestTask(string what)
        {
            var o = new List<string>();
            PollWindow();
            if (!rb.Found) { test = "Roblox isn't open, or its window is minimised"; yield break; }
            o.Add("Roblox window " + rb.W + " x " + rb.H);
            test = string.Join("\n", o) + "\nLooking";
            yield return 0;
            if (what != "chat")
            {
                Frame f = CaptureSmall();
                if (f == null) { test = string.Join("\n", o) + "\nCouldn't take a picture of the Roblox window"; yield break; }
                o.Add("Bag full: " + (BagFull(f) ? "yes" : "no"));
                o.Add("Supreme Sprinkler: " + Where(Scan(f, LookSprinkler, 0.1, 0.85)));
                o.Add("Planter: " + Where(Scan(f, LookPlanter, 0.1, 0.85)));
                test = string.Join("\n", o) + "\nReading the chat";
            }
            yield return ReadChat();
            if (chatLines == null) o.Add("Chat: couldn't read it");
            else
            {
                int from = Math.Max(0, chatLines.Count - 6);
                o.Add("Chat, last " + (chatLines.Count - from) + " line" + (chatLines.Count - from == 1 ? "" : "s") + ":");
                for (int i = from; i < chatLines.Count; i++) o.Add("  " + chatLines[i]);
                var cmds = ParseCommands(chatLines);
                if (cmds.Count == 0) o.Add("No commands in the chat");
                else { var parts = new List<string>(); foreach (var c in cmds) parts.Add(c.Name + " " + Tags[c.Idx]); o.Add("Commands seen: " + string.Join(", ", parts.ToArray())); }
            }
            test = string.Join("\n", o);
        }
        static string Where(Hit h)
        {
            Place p = PlaceOf(h); if (p == null) return "not found";
            string v = p.Up ? "ahead" : p.Down ? "behind" : "centre", s = p.Left ? "left" : p.Right ? "right" : "centre";
            return "found, " + (v == "centre" && s == "centre" ? "right under you" : v + " " + s);
        }

        // ------------------------------------------------------------------ the loop
        public void Tick()
        {
            double now = Now();
            double dt = lastTick > 0 ? Math.Min(250, Math.Max(0, now - lastTick)) : 0;
            lastTick = now;
            FlushUps(now);
            if (now - lastFront >= 100) { lastFront = now; PollFront(); }
            if (now - lastWin >= 1000) { lastWin = now; PollWindow(); }
            PollKeys(now);
            bool live = LiveNow();
            if (live) active += dt;
            SyncHeld(live);
            if (live) RunSlots();
            if (RemoteWanted()) { if (FindTask("remote") == null && FindTask("arm") == null) AddTask("remote", RemoteWait(), false); }
            else if (FindTask("remote") != null) { KillTask("remote"); listening = false; }
            RunTasks(now, live);
            if (live) FlushSlots(now);
            if (heartbeat && lastApi > 0 && now - lastApi > 20000) QuitRequested = true;
            if (now - lastLogSave >= 5000) { lastLogSave = now; SaveLog(); }
        }
        void Loop()
        {
            try { timeBeginPeriod(1); } catch { }
            while (!QuitRequested)
            {
                lock (L)
                {
                    try { Tick(); }
                    catch (Exception ex) { if (Now() - lastErr > 5000) { lastErr = Now(); Log("Problem: " + ex.Message); } }
                }
                Thread.Sleep(4);
            }
            lock (L) { try { KillTask(null); ReleaseAll(); } catch { } }
            try { timeEndPeriod(1); } catch { }
        }
        void SaveLog()
        {
            if (Test || logSaved == logVer) return;
            logSaved = logVer;
            try { string[] lines; lock (log) lines = log.ToArray(); File.WriteAllText(logPath, string.Join("\r\n", lines) + "\r\n"); } catch { }
        }

        string StatusText()
        {
            if (!running) return listening ? "Waiting for the main" : "Ready";
            if (paused) return "Paused";
            if (sending) return "Sending a command";
            if (chatTyping) return "Waiting, chat is open";
            if (Bool("game.robloxOnly") && !front) return rb.Found ? "Waiting for Roblox" : "Roblox isn't open";
            return "Running";
        }
        Dictionary<string, object> StateObj()
        {
            var st = new Dictionary<string, object>();
            st["running"] = running; st["paused"] = paused; st["listening"] = listening; st["status"] = StatusText();
            st["waiting"] = running && !paused && (chatTyping || (Bool("game.robloxOnly") && !front));
            st["uptime"] = running ? Now() - startedAt : 0;
            st["presses"] = presses; st["sent"] = sent; st["received"] = received; st["tag"] = tag;
            var r = new Dictionary<string, object>(); r["found"] = rb.Found; r["front"] = front; r["w"] = rb.W; r["h"] = rb.H;
            st["roblox"] = r;
            int n = SlotCount; var slots = new object[n];
            for (int i = 0; i < n; i++)
            {
                if (running && Bool("slots." + i + ".on") && Str("slots." + i + ".key") != "" && i < slotNext.Length)
                {
                    var s = new Dictionary<string, object>(); s["every"] = Num("slots." + i + ".every"); s["next"] = Math.Max(0, slotNext[i] - active);
                    slots[i] = s;
                }
            }
            st["slots"] = slots;
            st["test"] = test;
            st["perms"] = new Dictionary<string, object>();
            var pr = new Dictionary<string, object>(); pr["on"] = premOn; pr["name"] = premName; pr["msg"] = premMsg; pr["price"] = premPrice;
            st["premium"] = pr;
            lock (log) { int from = Math.Max(0, log.Count - 200); st["log"] = log.GetRange(from, log.Count - from).ToArray(); }
            return st;
        }

        // ------------------------------------------------------------------ web server for the window
        public string Start()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { try { SetProcessDPIAware(); } catch { } }
            PollFront(); PollWindow();
            Log("Decrade's Hotbar Macro " + Version + " started");
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            httpThread = new Thread(Accept); httpThread.IsBackground = true; httpThread.Start();
            engineThread = new Thread(Loop); engineThread.IsBackground = true; engineThread.Priority = ThreadPriority.AboveNormal; engineThread.Start();
            return Url;
        }
        public string Url { get { return "http://127.0.0.1:" + Port + "/index.html?t=" + Token; } }
        public void UseHeartbeat() { heartbeat = true; }
        public bool ShouldQuit() { return QuitRequested || (quitAt > 0 && Now() > quitAt); }
        public void Shutdown()
        {
            QuitRequested = true;
            try { if (engineThread != null) engineThread.Join(2000); } catch { }
            lock (L) { try { KillTask(null); ReleaseAll(); } catch { } SaveSettings(); SaveState(); logSaved = -1; SaveLog(); }
            try { listener.Stop(); } catch { }
        }
        void Accept()
        {
            while (!QuitRequested)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (QuitRequested) return; Thread.Sleep(50); continue; }
                ThreadPool.QueueUserWorkItem(Serve, c);
            }
        }
        static int HeaderEnd(byte[] b, int len)
        {
            for (int i = 3; i < len; i++) if (b[i - 3] == 13 && b[i - 2] == 10 && b[i - 1] == 13 && b[i] == 10) return i + 1;
            return -1;
        }
        void Serve(object state)
        {
            var c = (TcpClient)state;
            try
            {
                c.ReceiveTimeout = 5000; c.SendTimeout = 5000;
                NetworkStream ns = c.GetStream();
                var buf = new byte[65536]; int len = 0, he = -1;
                while (he < 0)
                {
                    if (len >= buf.Length) return;
                    int n = ns.Read(buf, len, buf.Length - len); if (n <= 0) return;
                    len += n; he = HeaderEnd(buf, len);
                }
                string head = Encoding.ASCII.GetString(buf, 0, he);
                string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] first = lines[0].Split(' ');
                if (first.Length < 2) return;
                string method = first[0], target = first[1];
                var headers = new Dictionary<string, string>();
                for (int i = 1; i < lines.Length; i++) { int k = lines[i].IndexOf(':'); if (k > 0) headers[lines[i].Substring(0, k).Trim().ToLowerInvariant()] = lines[i].Substring(k + 1).Trim(); }
                int clen = 0; string cl; if (headers.TryGetValue("content-length", out cl)) int.TryParse(cl, out clen);
                if (clen < 0 || clen > 1000000) { Reply(ns, 413, "text/plain", Encoding.ASCII.GetBytes("too big")); return; }
                var body = new byte[clen]; int have = Math.Min(clen, len - he);
                Buffer.BlockCopy(buf, he, body, 0, have);
                while (have < clen) { int n = ns.Read(body, have, clen - have); if (n <= 0) break; have += n; }
                string path = target, query = "";
                int q = target.IndexOf('?'); if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                // only this PC's pages may talk to the engine
                string host; headers.TryGetValue("host", out host);
                if (host != "127.0.0.1:" + Port && host != "localhost:" + Port) { Reply(ns, 403, "text/plain", Encoding.ASCII.GetBytes("no")); return; }
                if (method == "GET")
                {
                    if (path == "/" || path == "/index.html") Reply(ns, 200, "text/html; charset=utf-8", indexHtml);
                    else if (path == "/icon.png" || path == "/favicon.ico") Reply(ns, 200, "image/png", iconPng);
                    else if (path == "/defaults.json") Reply(ns, 200, "application/json", defaultsJson);
                    else Reply(ns, 404, "text/plain", Encoding.ASCII.GetBytes("not found"));
                    return;
                }
                if (method != "POST" || !path.StartsWith("/api/")) { Reply(ns, 405, "text/plain", Encoding.ASCII.GetBytes("no")); return; }
                string cmd = path.Substring(5);
                if (cmd == "bye")
                {
                    if (query == "t=" + Token) lock (L) { quitAt = Now() + 3000; }
                    Reply(ns, 200, "application/json", Encoding.ASCII.GetBytes("{}"));
                    return;
                }
                string tok; headers.TryGetValue("x-hotbar-token", out tok);
                if (tok != Token) { Reply(ns, 403, "application/json", Encoding.ASCII.GetBytes("{}")); return; }
                object data = null;
                try { if (clen > 0) data = Json.DeserializeObject(Encoding.UTF8.GetString(body, 0, have)); } catch { data = null; }
                string json;
                lock (L) { lastApi = Now(); quitAt = -1; json = Json.Serialize(Api(cmd, data as Dictionary<string, object>)); }
                Reply(ns, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
            }
            catch { }
            finally { try { c.Close(); } catch { } }
        }
        static void Reply(NetworkStream ns, int code, string type, byte[] body)
        {
            string reason = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Error";
            string head = "HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(head);
            ns.Write(hb, 0, hb.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
        Dictionary<string, object> Api(string cmd, Dictionary<string, object> d)
        {
            var r = new Dictionary<string, object>();
            string arg = "";
            if (d != null) { object v; if (d.TryGetValue("cmd", out v) || d.TryGetValue("what", out v) || d.TryGetValue("which", out v)) arg = Convert.ToString(v, CultureInfo.InvariantCulture); }
            switch (cmd)
            {
                case "init":
                    r["settings"] = S; r["defaults"] = DEF; r["platform"] = "windows"; r["version"] = Version;
                    break;
                case "save":
                    if (d != null)
                    {
                        string oldMode = Mode;
                        S = (Dictionary<string, object>)Merge(DEF, d); EnforcePremium(); SaveSettings();
                        if (Mode != oldMode && (running || listening)) StopRun("switched account");
                        ReconcileSlots();
                    }
                    break;
                case "start": if (!running) { FocusRoblox(); StartRun("button"); } else if (paused) TogglePause(); break;
                case "pause": TogglePause(); break;
                case "stop": StopRun("button"); break;
                case "capturing": capturing = d != null && d.ContainsKey("on") && d["on"] is bool && (bool)d["on"]; break;
                case "sendCommand":
                    if (arg != "boost" && arg != "start" && arg != "stop") break;
                    PollWindow();
                    if (rb.Hwnd == IntPtr.Zero) { r["message"] = "Open Roblox first"; Log("Open Roblox first, then send"); break; }
                    AddTask("sendnow", SendNowTask(arg), false);
                    break;
                case "test": test = "Looking at Roblox"; KillTask("test"); AddTask("test", TestTask(arg), false); break;
                case "focusRoblox": if (!FocusRoblox()) { Log("Roblox isn't open"); r["message"] = "Roblox isn't open"; } break;
                case "unlock":
                    { object kv = null; if (d != null) d.TryGetValue("key", out kv); UnlockPremium(kv as string); }
                    break;
                case "openLink":
                    string url;
                    if (arg == "premium") url = premUrl; else if (!Links.TryGetValue(arg, out url)) url = null;
                    if (url != null) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
                    break;
                case "quit": QuitRequested = true; break;
            }
            r["state"] = StateObj();
            return r;
        }

        // ------------------------------------------------------------------ self test (PowerShell: [DecradeHotbar.Engine]::SelfTest($filesDir))
        public static string SelfTest(string filesDirectory)
        {
            var e = new Engine(filesDirectory, Path.Combine(Path.GetTempPath(), "DecradeHotbarTest"));
            return e.RunSelfTest();
        }
        double fake;
        string RunSelfTest()
        {
            Test = true; var o = new List<string>(); int fails = 0;
            Action<string, bool, string> ok = (n, c, x) => { o.Add((c ? "ok   " : "FAIL ") + n + (x != null ? "  " + x : "")); if (!c) fails++; };
            S = (Dictionary<string, object>)Merge(DEF, null);
            front = true; rb = new RbWin(); rb.Found = true; rb.W = 1280; rb.H = 720;
            Func<string, int> presses_ = k => { int c = 0; foreach (var s in Sink) if (s == "+" + k) c++; return c; };
            Action<int> step = ms => { for (int i = 0; i < ms / 10; i++) FakeTick(10); };
            fake = 1000;
            Set("slots.0.on", true); Set("slots.0.every", 2000.0);
            Set("slots.1.on", true); Set("slots.1.every", 10000.0); Set("slots.1.after", 3.0);
            FakeTick(10); StartRun("test"); Sink.Clear();
            step(20000);
            ok("slot 2 every 2 s for 20 s", presses_("2") == 11, presses_("2") + " presses");
            ok("slot 3 after 3 s then every 10 s", presses_("3") == 2, presses_("3") + " presses");
            TogglePause(); Sink.Clear(); step(6000);
            ok("nothing while paused", presses_("2") == 0, null);
            TogglePause(); step(2000);
            ok("carries on after resume", presses_("2") == 1, null);
            Sink.Clear(); TestHeld["/"] = true; step(30); TestHeld.Remove("/"); step(4000);
            ok("waits while chat is open", presses_("2") == 0 && chatTyping, null);
            TestHeld["enter"] = true; step(30); TestHeld.Remove("enter"); step(2100);
            ok("carries on after Enter", presses_("2") >= 1 && !chatTyping, null);
            Set("commands.on", true); tag = 2; Sink.Clear();
            TestHeld["f"] = true; step(30); TestHeld.Remove("f"); step(3000);
            var sb = new StringBuilder(); foreach (var s in Sink) if (s.StartsWith("+") && (s.Length == 2 || s == "+space")) sb.Append(s == "+space" ? " " : s.Substring(1));
            ok("boost command typed", sb.ToString().Contains("/hotbar boost charlie"), sb.ToString());
            ok("only one command sent", sent == 1, null);
            StopRun("test");
            ok("stopped and released", !running && down.Count == 0, null);
            lastTag = -100; lastRead = 0;
            var r = NewCommands(new List<string> { "Main: hotbar boost alpha" }, fake);
            ok("first read primes", r.Count == 0 && lastTag == 0, null);
            r = NewCommands(new List<string> { "Main: hotbar boost alpha", "Main: hotbar boost bravo", "Main: hotbar start charlie" }, fake + 1000);
            ok("new commands in order", r.Count == 2 && r[0].Name == "boost" && r[1].Name == "start", null);
            r = NewCommands(new List<string> { "Main: hotbar start charlie" }, fake + 2000);
            ok("not obeyed twice", r.Count == 0, null);
            ok("junk keys refused", CheckKey("") == null && CheckKey("DHM1.QQ." + new string('A', 86)) == null && CheckKey("hello") == null, null);
            premOn = false; Set("mode", "alt"); EnforcePremium();
            ok("alt needs premium", Mode == "main", null);
            Set("mode", "alt"); StartRun("test");
            ok("alt won't start without premium", !running, null);
            premOn = true;
            Set("mode", "alt"); Set("alt.pattern", "zigzag"); Set("alt.size", 30.0); Set("alt.align", "off"); Set("alt.micro", false); Set("alt.listen", false);
            for (int i = 0; i < SlotCount; i++) Set("slots." + i + ".on", false);
            Sink.Clear(); StartRun("test"); step(12000);
            var mv = new StringBuilder(); foreach (var s in Sink) if (s == "+w" || s == "+a" || s == "+s" || s == "+d") mv.Append(s[1]);
            ok("zigzag order", mv.ToString().StartsWith("wdsdwdsdwasawasa"), mv.ToString());
            StopRun("test");
            ok("stop lets go", down.Count == 0 && !mouseDown, null);
            o.Add(fails == 0 ? "all passed" : fails + " failed");
            return string.Join("\n", o.ToArray());
        }
        void FakeTick(double ms) { fake += ms; Tick(); }
    }
}
