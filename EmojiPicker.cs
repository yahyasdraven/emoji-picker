// EmojiPicker.cs v3 - tray emoji picker (Win + .). Single source file; use with your existing .csproj.
// Data folder: %APPDATA%\EmojiPicker  (emoji.json, settings.json, recent.json, favorites.json, img\, lang\, themes\, crash.log)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Accessibility;
using Microsoft.Win32;

// ───────────────────────── Native ─────────────────────────
static class N
{
    public delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] public struct KBD { public uint vk, scan, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MSL { public POINT pt; public uint data, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct GTI { public int cb; public uint flags; public IntPtr active, focus, capture, menu, move, caret; public RECT rc; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags; public uint Color; public int Anim; }
    [StructLayout(LayoutKind.Sequential)] struct WCA { public int Attr; public IntPtr Data; public int Size; }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, Hook fn, IntPtr mod, uint tid);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? n);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint tid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ToUnicodeEx(uint vk, uint sc, byte[] state, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder buf, int len, uint flags, IntPtr hkl);
    [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint tid, ref GTI i);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCA d);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object obj);
    [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr h);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();

    public static INPUT Key(ushort vk, ushort scan, uint flags) =>
        new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { vk = vk, scan = scan, flags = flags } } };
    public static void SendUnicode(string s)   // KEYEVENTF_UNICODE (4) / KEYUP (2); clipboard untouched
    {
        var a = new INPUT[s.Length * 2]; int i = 0;
        foreach (char c in s) { a[i++] = Key(0, c, 4); a[i++] = Key(0, c, 4 | 2); }
        SendInput((uint)a.Length, a, Marshal.SizeOf<INPUT>());
    }
    public static void CtrlV() => SendInput(4, new[] { Key(0x11, 0, 0), Key(0x56, 0, 0), Key(0x56, 0, 2), Key(0x11, 0, 2) }, Marshal.SizeOf<INPUT>());

    // state: 0 off, 3 classic blur-behind, 4 acrylic. abgr = tint (acrylic only)
    public static void SetAccent(IntPtr hwnd, int state, uint abgr)
    {
        var a = new ACCENT { State = state, Flags = 2, Color = abgr };
        int sz = Marshal.SizeOf<ACCENT>(); IntPtr p = Marshal.AllocHGlobal(sz);
        try { Marshal.StructureToPtr(a, p, false); var d = new WCA { Attr = 19, Data = p, Size = sz }; SetWindowCompositionAttribute(hwnd, ref d); }
        finally { Marshal.FreeHGlobal(p); }
    }
}

// Global opener shortcuts. Keyboard chords use RegisterHotKey (reliable, no swallowed typing); middle/mouse 4/5 use the existing low-level mouse hook.
static class Hotkey
{
    public const int DefaultMods = 8, DefaultKey = 190, Id = 0xE301;
    public static bool IsMouse(int key) => key <= -3 && key >= -5;
    static bool IsFn(int key) => key >= 0x70 && key <= 0x87;
    public static bool IsValid(int mods, int key)
    {
        if (mods < 0 || (mods & ~15) != 0) return false;
        if (IsMouse(key)) return true;
        bool ordinary = (key >= 0x30 && key <= 0x39) || (key >= 0x41 && key <= 0x5A) || (key >= 0x60 && key <= 0x6F) || key == 0x20 || key == 0xBA || key == 0xBB || key == 0xBC || key == 0xBD || key == 0xBE || key == 0xBF || key == 0xC0 || key == 0xDB || key == 0xDC || key == 0xDD || key == 0xDE;
        return (ordinary && mods != 0) || IsFn(key);
    }
    public static string KeyLabel(int key)
    {
        if (key == -3) return "Middle click"; if (key == -4) return "Mouse 4"; if (key == -5) return "Mouse 5";
        if (key >= 0x70 && key <= 0x87) return "F" + (key - 0x6F); if (key >= 0x30 && key <= 0x39) return ((char)key).ToString(); if (key >= 0x41 && key <= 0x5A) return ((char)key).ToString();
        if (key >= 0x60 && key <= 0x69) return "Num " + (key - 0x60); if (key == 0x6A) return "Num *"; if (key == 0x6B) return "Num +"; if (key == 0x6D) return "Num -"; if (key == 0x6E) return "Num ."; if (key == 0x6F) return "Num /";
        return key switch { 0x20 => "Space", 0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'", _ => "Key " + key };
    }
    public static string[] Parts(int mods, int key)
    {
        if (IsMouse(key)) return new[] { KeyLabel(key) };
        var p = new List<string>(); if ((mods & 2) != 0) p.Add("Ctrl"); if ((mods & 1) != 0) p.Add("Alt"); if ((mods & 4) != 0) p.Add("Shift"); if ((mods & 8) != 0) p.Add("Win"); p.Add(KeyLabel(key)); return p.ToArray();
    }
    public static string Label(int mods, int key) => string.Join(" + ", Parts(mods, key));
    public static bool CurrentMods(out int mods)
    {
        mods = ((N.GetAsyncKeyState(0x5B) | N.GetAsyncKeyState(0x5C)) < 0 ? 8 : 0) | (N.GetAsyncKeyState(0x11) < 0 ? 2 : 0) | (N.GetAsyncKeyState(0x12) < 0 ? 1 : 0) | (N.GetAsyncKeyState(0x10) < 0 ? 4 : 0);
        return mods != 0;
    }
    public static bool IsModifierKey(int vk) => vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C || vk == 0xA0 || vk == 0xA1 || vk == 0xA2 || vk == 0xA3 || vk == 0xA4 || vk == 0xA5;
}

sealed class HotkeyRecorder : Window
{
    static int activeCount; public static bool Active => activeCount > 0;
    readonly TextBlock preview = new(), hint = new(); readonly N.Hook keyProc, mouseProc; IntPtr keyHook, mouseHook; bool ended;
    public int SelectedMods { get; private set; } public int SelectedKey { get; private set; }
    public HotkeyRecorder(int mods, int key)
    {
        SelectedMods = mods; SelectedKey = key; Title = "Change hotkey"; Width = 520; Height = 270; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Topmost = true; FontFamily = new FontFamily("Segoe UI"); Icon = UiAssets.WindowIcon; Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFB));
        var p = new StackPanel { Margin = new Thickness(26, 22, 26, 18) };
        p.Children.Add(new TextBlock { Text = "Press your new shortcut", FontSize = 20, FontWeight = FontWeights.SemiBold });
        p.Children.Add(new TextBlock { Text = "Hold the modifiers you want and press a key. You can also click the middle button or Mouse 4 / Mouse 5. Escape cancels.", TextWrapping = TextWrapping.Wrap, Opacity = 0.72, Margin = new Thickness(0, 6, 0, 14) });
        preview.Text = Hotkey.Label(mods, key); preview.FontSize = 24; preview.FontWeight = FontWeights.SemiBold; preview.HorizontalAlignment = HorizontalAlignment.Center; preview.Foreground = Brushes.White;
        p.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(24, 29, 38)), CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), BorderThickness = new Thickness(1), Padding = new Thickness(18, 14, 18, 14), Child = preview });
        hint.Text = "Waiting for a shortcut…"; hint.Opacity = 0.68; hint.Margin = new Thickness(0, 10, 0, 6); hint.TextWrapping = TextWrapping.Wrap; p.Children.Add(hint);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(16, 5, 16, 5), HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true }; cancel.Click += (_, _) => Finish(false); p.Children.Add(cancel);
        Content = p; keyProc = OnKey; mouseProc = OnMouse;
        activeCount++;
        Loaded += (_, _) => { keyHook = N.SetWindowsHookEx(13, keyProc, N.GetModuleHandle(null), 0); mouseHook = N.SetWindowsHookEx(14, mouseProc, N.GetModuleHandle(null), 0); Activate(); Focus(); };
        Closed += (_, _) => Release();
    }
    void Release()
    {
        if (ended) return; ended = true; activeCount = Math.Max(0, activeCount - 1);
        if (keyHook != IntPtr.Zero) { N.UnhookWindowsHookEx(keyHook); keyHook = IntPtr.Zero; }
        if (mouseHook != IntPtr.Zero) { N.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
    }
    void Accept(int mods, int key) { SelectedMods = mods; SelectedKey = key; preview.Text = Hotkey.Label(mods, key); hint.Text = "Shortcut selected."; Release(); try { DialogResult = true; } catch { Close(); } }
    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<N.KBD>(l); int m = (int)w;
            if (m == 0x100 || m == 0x104)
            {
                if (k.vk == 0x1B) { Finish(false); return (IntPtr)1; }
                if (Hotkey.IsModifierKey((int)k.vk)) { Hotkey.CurrentMods(out int mm); preview.Text = Hotkey.Label(mm, 0).Replace(" + Key 0", ""); return N.CallNextHookEx(IntPtr.Zero, code, w, l); }
                Hotkey.CurrentMods(out int mods);
                if (Hotkey.IsValid(mods, (int)k.vk)) { Accept(mods, (int)k.vk); return (IntPtr)1; }
                hint.Text = "Add Ctrl, Alt, Shift or Win to ordinary keys. Function keys may be used alone."; return (IntPtr)1;
            }
        }
        return N.CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            int m = (int)w; var ms = Marshal.PtrToStructure<N.MSL>(l);
            if ((ms.flags & 1) == 0 && (m == 0x207 || m == 0x20B))
            {
                int got = m == 0x207 ? -3 : (((ms.data >> 16) & 0xFFFF) == 1 ? -4 : (((ms.data >> 16) & 0xFFFF) == 2 ? -5 : 0));
                if (got != 0) { Hotkey.CurrentMods(out int mods); Accept(mods, got); return (IntPtr)1; }
            }
        }
        return N.CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    void Finish(bool ok) { Release(); try { DialogResult = ok; } catch { Close(); } }
}

// ───────────────────────── Settings, branding, themes ─────────────────────────
sealed class Settings
{
    public const double DefW = 360, DefH = 440;
    public string theme { get; set; } = "Dark Glass";
    public string engine { get; set; } = "theme";      // theme | acrylic | blur | fake
    public int corner { get; set; } = 14;
    public int emojiSize { get; set; } = 30;
    public int spacing { get; set; } = 8;
    public string pack { get; set; } = "noto3d";       // noto3d | noto2d | twemoji
    public string anchor { get; set; } = "pointer";    // pointer | caret
    public bool caretMsaa { get; set; } = true;
    public string mode { get; set; } = "unicode";      // unicode | clipboard
    public bool closeAfter { get; set; } = false;
    public bool keepSearch { get; set; } = true;       // keep query + highlight after inserting
    public bool variantPicker { get; set; } = true;    // long-press / hold Enter opens the skin-tone & variant popup
    public bool variantDot { get; set; } = true;       // little corner dot on emojis that have variants
    public int skinTone { get; set; } = 0;             // 0 = standard, 1..5 = light .. dark
    public bool rememberTone { get; set; } = true;     // remember the last tone picked per emoji
    public bool onboarded { get; set; } = false;       // false only for a brand new installation
    public bool prefetch { get; set; } = true;
    public bool showTrayIcon { get; set; } = true;       // false: keep running in the background with only the global shortcut
    public int maxRecent { get; set; } = 10;            // 5..15: around ten regulars plus a little room for one-offs
    public List<string> langs { get; set; } = new();   // extra search languages (CLDR codes)
    public List<string> extras { get; set; } = new();  // enabled extra tabs (kaomoji, arrows, ...)
    public int hotkeyMods { get; set; } = 8;           // Alt=1, Ctrl=2, Shift=4, Win=8 (Win32 RegisterHotKey bits); default Win + .
    public int hotkeyKey { get; set; } = 190;          // virtual-key code 0xBE (period), or -3 middle click / -4 mouse 4 / -5 mouse 5
    public bool updateAutoCheck { get; set; } = true;
    public string updateSkippedVersion { get; set; } = "";   // "don't remind me about this version"
    public string updateLastCheckUtc { get; set; } = "";
    public string updateLastPromptUtc { get; set; } = "";
    public string updateLastPromptVersion { get; set; } = "";
    public double w { get; set; } = DefW;
    public double h { get; set; } = DefH;
    public double labWidth { get; set; } = 560;        // temporary Labs tab: preferred Settings window width
    public double labHeight { get; set; } = 850;       // preferred height; always clamped to the monitor work area
    public bool labsUnlocked { get; set; } = false;    // hidden Labs tab unlocked by clicking the app logo 5 times within about 5 seconds
    public string settingsStyle { get; set; } = "glass";   // glass = onboarding-style glass Settings (default), classic = the simple basic Settings menu
    public double glassWidth { get; set; } = 980; public double glassHeight { get; set; } = 700;   // preferred glass Settings window size; clamped to the work area
    // temporary Layout & Glass tuning for the clear-glass onboarding (all persisted, all defaulted so old settings migrate silently)
    public int obDefaultsVersion { get; set; } = 0;   // 0 = settings created before the refined glass defaults; Normalize upgrades them once
    public string obStyle { get; set; } = "glass";     // glass = new clear-glass tour, classic = previous Aero tour
    public string obEngine { get; set; } = "blur";     // blur = Clear Glass airy real DWM blur (default), clear = DWM Acrylic, aurora = built-in preview wallpaper
    public double obWidth { get; set; } = 900; public double obHeight { get; set; } = 500; public double obCorner { get; set; } = 7;
    public double obMilk { get; set; } = 0.14; public double obGloss { get; set; } = 0.20; public double obRim { get; set; } = 0.0; public double obShadow { get; set; } = 0.35;
    public bool obStarsOn { get; set; } = true; public double obStarAmount { get; set; } = 120; public double obStarSize { get; set; } = 20; public double obStarSpeed { get; set; } = 1.13; public double obStarTwinkle { get; set; } = 0.94; public double obStarTurbulence { get; set; } = 1.0;
    public string obFont { get; set; } = "Inter Display"; public string obWeight { get; set; } = "SemiBold"; public double obSize { get; set; } = 72;
    public string obTextMode { get; set; } = "pearl"; public double obOutline { get; set; } = 0.50;
    public double obLogoSize { get; set; } = 145; public double obLogoGap { get; set; } = 4; public double obTitleGap { get; set; } = 10;
    public double obTaglineSize { get; set; } = 21; public double obTaglineGap { get; set; } = 4; public double obTaglineBacking { get; set; } = 0.55;

    static string P => Path.Combine(Store.Dir, "settings.json");
    public static Settings Load()
    {
        try
        {
            if (!File.Exists(P)) return new();
            var json = File.ReadAllText(P); var st = JsonSerializer.Deserialize<Settings>(json) ?? new();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && !doc.RootElement.TryGetProperty("onboarded", out _)) st.onboarded = true;   // settings from an older version = existing user, no tour
            st.maxRecent = Math.Clamp(st.maxRecent, 5, 15);
            st.labWidth = Math.Clamp(st.labWidth, 460, 960); st.labHeight = Math.Clamp(st.labHeight, 520, 1050);
            if (st.settingsStyle != "classic") st.settingsStyle = "glass";
            st.glassWidth = Math.Clamp(st.glassWidth, 760, 1240); st.glassHeight = Math.Clamp(st.glassHeight, 540, 920);
            if (st.obStyle != "classic") st.obStyle = "glass"; if (st.obEngine != "clear" && st.obEngine != "aurora") st.obEngine = "blur";
            if (st.obDefaultsVersion < 2) { st.obDefaultsVersion = 2; st.obWidth = 900; st.obHeight = 500; st.obCorner = 7; st.obGloss = 0.20; st.obRim = 0.0; }   // new clear-glass defaults replace the first experimental values once
            if (st.obDefaultsVersion < 3) { st.obDefaultsVersion = 3; st.obStarAmount = 120; st.obStarSize = 20; st.obStarSpeed = 1.13; st.obStarTwinkle = 0.94; st.obStarTurbulence = 1.0; }   // denser, larger drifting starfield with turbulence
            if (st.obDefaultsVersion < 4) { st.obDefaultsVersion = 4; st.obLogoSize = 145; st.obLogoGap = 4; st.obTitleGap = 10; st.obTaglineSize = 21; st.obTaglineGap = 4; st.obTaglineBacking = 0.55; }   // splash spacing, larger orb, crisp readable tagline backing
            if (st.obDefaultsVersion < 5) { st.obDefaultsVersion = 5; st.obFont = "Inter Display"; }   // open-licensed bundled font
            st.obWidth = Math.Clamp(st.obWidth, 600, 1400); st.obHeight = Math.Clamp(st.obHeight, 320, 860); st.obCorner = Math.Clamp(st.obCorner, 0, 70);
            st.obMilk = Math.Clamp(st.obMilk, 0, 0.8); st.obGloss = Math.Clamp(st.obGloss, 0, 1); st.obRim = Math.Clamp(st.obRim, 0, 1); st.obShadow = Math.Clamp(st.obShadow, 0, 1);
            st.obStarAmount = Math.Clamp(st.obStarAmount, 8, 160); st.obStarSize = Math.Clamp(st.obStarSize, 2, 24); st.obStarSpeed = Math.Clamp(st.obStarSpeed, 0, 3); st.obStarTwinkle = Math.Clamp(st.obStarTwinkle, 0.1, 3); st.obStarTurbulence = Math.Clamp(st.obStarTurbulence, 0, 3);
            if (string.IsNullOrEmpty(st.obFont)) st.obFont = "Inter Display"; if (st.obWeight != "Light" && st.obWeight != "Regular" && st.obWeight != "Medium" && st.obWeight != "Bold") st.obWeight = "SemiBold";
            st.obSize = Math.Clamp(st.obSize, 40, 140); if (st.obTextMode != "ink") st.obTextMode = "pearl"; st.obOutline = Math.Clamp(st.obOutline, 0, 1);
            st.obLogoSize = Math.Clamp(st.obLogoSize, 80, 220); st.obLogoGap = Math.Clamp(st.obLogoGap, 0, 60); st.obTitleGap = Math.Clamp(st.obTitleGap, 0, 60); st.obTaglineSize = Math.Clamp(st.obTaglineSize, 10, 48); st.obTaglineGap = Math.Clamp(st.obTaglineGap, 0, 60); st.obTaglineBacking = Math.Clamp(st.obTaglineBacking, 0, 1);
            if (!Hotkey.IsValid(st.hotkeyMods, st.hotkeyKey)) { st.hotkeyMods = 8; st.hotkeyKey = 190; }
            st.updateSkippedVersion ??= ""; st.updateLastCheckUtc ??= ""; st.updateLastPromptUtc ??= ""; st.updateLastPromptVersion ??= "";
            return st;
        }
        catch { return new(); }
    }
    public void Save() { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(P, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { } }
}

sealed class Branding   // compiled, tamper-resistant product links: no external file is read for branding
{
    public string appName { get; set; } = "Emoji Picker";
    public string kofiUrl { get; set; } = "https://ko-fi.com/yahyasdraven";
    public string githubUrl { get; set; } = "https://github.com/yahyasdraven/emoji-picker";
    public string websiteUrl { get; set; } = "";
    public string supportText { get; set; } = "Enjoying the app? You can support its development.";
    public string credits { get; set; } = "Onboarding typography: Inter Display (SIL Open Font License 1.1).";
    public static Branding Load() => new();
}

enum Glass { Acrylic, Blur, Fake, Solid }
sealed class Theme
{
    public string Name = ""; public Glass Kind; public Color Top, Bot, Fg, Accent; public byte A; public bool Light, Gloss;
    public double Angle = 90; public bool BuiltIn = true; public string SourceFile = "";
    public Color Dim => Color.FromArgb(0xB0, Fg.R, Fg.G, Fg.B);
    public Color Field => Light ? Color.FromArgb(0x1C, 0, 0, 0) : Color.FromArgb(0x28, 255, 255, 255);
    public Color Hot => Light ? Color.FromArgb(0x26, 0, 0, 0) : Color.FromArgb(0x32, 255, 255, 255);
    public Color Edge => Light ? Color.FromArgb(0x48, 0, 0, 0) : Color.FromArgb(0x58, 255, 255, 255);
    public Color Pop => Light ? Color.FromRgb(0xFB, 0xFC, 0xFE) : Color.FromRgb(0x2B, 0x2D, 0x33);
}
sealed class ThemeFile
{
    public string name { get; set; } = ""; public string kind { get; set; } = "Fake"; public string top { get; set; } = "#FFFFFF"; public string bottom { get; set; } = "#E4E9F2";
    public int alpha { get; set; } = 96; public bool light { get; set; } public string fg { get; set; } = "#FFFFFF"; public string accent { get; set; } = "#6CB6FF"; public bool gloss { get; set; } = true;
    public double angle { get; set; } = 90;
}
static class Themes
{
    static Color C(string h) => (Color)ColorConverter.ConvertFromString(h);
    static Theme T(string n, Glass k, string top, string bot, byte a, bool light, string fg, string acc, bool gloss, bool builtIn = true, string source = "", double angle = 90) =>
        new Theme { Name = n, Kind = k, Top = C(top), Bot = C(bot), A = a, Light = light, Fg = C(fg), Accent = C(acc), Gloss = gloss, BuiltIn = builtIn, SourceFile = source, Angle = double.IsFinite(angle) ? angle : 90 };
    public static string[] Dirs => new[] { Path.Combine(AppContext.BaseDirectory, "themes"), Path.Combine(Store.Dir, "themes") };
    public static List<Theme> All = Build();
    public static void Reload() => All = Build();

    static List<Theme> Build()
    {
        var l = new List<Theme>
        {
            T("Dark Glass",   Glass.Acrylic, "#2A2B30", "#16171A", 0x30, false, "#FFFFFF", "#6CB6FF", false),
            T("Light Glass",  Glass.Acrylic, "#FFFFFF", "#EDEFF4", 0x30, true,  "#1B1B1F", "#2D6CDF", false),
            T("Aero Sky",     Glass.Blur,    "#BEE8FF", "#4FA3E6", 0x98, true,  "#0A2A4A", "#1E78D2", true),
            T("Aero Meadow",  Glass.Blur,    "#DDF7B8", "#3DB36B", 0x98, true,  "#0B3A1F", "#1E9E4F", true),
            T("Aero Night",   Glass.Blur,    "#1D5A8A", "#0A2540", 0xA8, false, "#FFFFFF", "#5CE1FF", true),
            T("Frosted Night",Glass.Fake,    "#2B3340", "#12161C", 0x60, false, "#FFFFFF", "#7AA2FF", true),
            T("Milk Pearl",   Glass.Fake,    "#FFFFFF", "#E4E9F2", 0x70, true,  "#22262E", "#5B7CFA", true),
            T("Sunset",       Glass.Fake,    "#7A4AA8", "#E8744A", 0x60, false, "#FFFFFF", "#FFD36B", true),
            T("Solid Dark",   Glass.Solid,   "#232428", "#1B1C1F", 0xFF, false, "#FFFFFF", "#6CB6FF", false),
            T("Solid Light",  Glass.Solid,   "#FAFAFB", "#EEF0F3", 0xFF, true,  "#1B1B1F", "#2D6CDF", false),
        };
        foreach (var d in Dirs)
        {
            try
            {
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d, "*.json"))
                {
                    if (Path.GetFileName(f).StartsWith("_")) continue;
                    try
                    {
                        var tf = JsonSerializer.Deserialize<ThemeFile>(File.ReadAllBytes(f)); if (tf == null || tf.name.Length == 0 || l.Any(x => x.Name == tf.name)) continue;
                        if (!Enum.TryParse<Glass>(tf.kind, true, out var k)) k = Glass.Fake;
                        l.Add(T(tf.name, k, tf.top, tf.bottom, (byte)Math.Clamp(tf.alpha, 0, 255), tf.light, tf.fg, tf.accent, tf.gloss, false, f, tf.angle));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return l;
    }
    public static void WriteExample()
    {
        try
        {
            var d = Path.Combine(Store.Dir, "themes"); if (Directory.Exists(d)) return; Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "_example.json"),
"{\n  \"_help\": \"Easiest way to make a theme: Settings > Theme Editor. Or copy this file, remove the leading underscore from the name, edit it, then use Settings > Reload themes. kind: Acrylic | Blur | Fake | Solid. Colours are #RRGGBB (top to bottom gradient). angle 0-360 rotates the gradient (90 = top to bottom). alpha 0-255 = tint strength. light=true gives dark text.\",\n  \"name\": \"My Theme\",\n  \"kind\": \"Fake\",\n  \"top\": \"#BEE8FF\",\n  \"bottom\": \"#4FA3E6\",\n  \"angle\": 90,\n  \"alpha\": 96,\n  \"light\": true,\n  \"fg\": \"#0A2A4A\",\n  \"accent\": \"#1E78D2\",\n  \"gloss\": true\n}\n");
        }
        catch { }
    }
    public static Theme Get(string n) => All.FirstOrDefault(t => t.Name == n) ?? All[0];
    public static Glass Kind(Theme t, string engine) => engine switch { "acrylic" => Glass.Acrylic, "blur" => Glass.Blur, "fake" => Glass.Fake, _ => t.Kind };
}

// ───────────────────────── Emoji data ─────────────────────────
sealed class Emo
{
    public string c { get; set; } = ""; public string n { get; set; } = ""; public string k { get; set; } = "";
    public List<string> a { get; set; } = new();   // skin-tone / couple variants (long-press)
    public string Hay = "", Lx = ""; public int T;   // T: 0 emoji image, 1 text symbol, 2 kaomoji (not saved)
    public string Base = "";   // for a synthetic skin-tone variant: the base emoji it belongs to
}
sealed class Cat { public string name { get; set; } = ""; public string icon { get; set; } = ""; public List<Emo> emoji { get; set; } = new(); }
sealed class Db { public int format { get; set; } = 0; public List<Cat> categories { get; set; } = new(); }

static class Store
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EmojiPicker");
    public static readonly string DbPath = Path.Combine(Dir, "emoji.json");
    public static bool FirstRun;

    static readonly Dictionary<string, string> Icons = new()
    {
        ["Smileys & People"] = "😀", ["Animals & Nature"] = "🐻", ["Food & Drink"] = "🍔", ["Travel & Places"] = "🌍",
        ["Activities"] = "⚽", ["Objects"] = "💡", ["Symbols"] = "❤️", ["Flags"] = "🏁"
    };

    public static Db Load()
    {
        try { if (File.Exists(DbPath)) { var d = JsonSerializer.Deserialize<Db>(File.ReadAllBytes(DbPath)); if (d != null && d.format == 2 && d.categories.Count > 0) return d; } } catch { }
        FirstRun = true; var s = Seed(); Save(s); return s;   // old/missing file -> seed now, full list downloads in background
    }
    public static void Save(Db d) { Directory.CreateDirectory(Dir); File.WriteAllText(DbPath, JsonSerializer.Serialize(d)); }

    public static async Task<bool> DownloadAsync()
    {
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var txt = await http.GetStringAsync("https://unicode.org/Public/emoji/latest/emoji-test.txt");
            Import(txt.Split('\n')); return true;
        }
        catch { return false; }
    }
    public static void ImportFile(string path) => Import(File.ReadAllLines(path));

    // Samsung-style grouping: faces + people merged; skin tones / couple combos become long-press variants.
    static void Import(IEnumerable<string> lines)
    {
        var cats = new Dictionary<string, Cat>(); var order = new List<Cat>(); var baseByKey = new Dictionary<string, Emo>();
        Cat? cur = null; string sub = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim(); if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                if (line.StartsWith("# group:"))
                {
                    var g = line[8..].Trim(); if (g == "Component") { cur = null; continue; }
                    if (g == "Smileys & Emotion" || g == "People & Body") g = "Smileys & People";
                    if (!cats.TryGetValue(g, out cur)) { cur = new Cat { name = g, icon = Icons.GetValueOrDefault(g, "") }; cats[g] = cur; order.Add(cur); }
                }
                else if (line.StartsWith("# subgroup:")) sub = line[11..].Trim().Replace('-', ' ');
                continue;
            }
            if (cur == null) continue;
            int semi = line.IndexOf(';'), hash = line.IndexOf('#'); if (semi < 0 || hash < 0) continue;
            if (line.Substring(semi + 1, hash - semi - 1).Trim() != "fully-qualified") continue;
            var p = line[(hash + 1)..].Trim().Split(' ', 3);   // emoji, E13.1, name
            if (p.Length < 3 || !p[1].StartsWith("E")) continue;
            string name = p[2];
            if (name.Contains("skin tone"))
            {
                if (baseByKey.TryGetValue(StripTones(name), out var b)) b.a.Add(p[0]);
                continue;
            }
            var e = new Emo { c = p[0], n = name, k = sub }; cur.emoji.Add(e); baseByKey[name] = e;
        }
        Save(new Db { format = 2, categories = order.Where(c => c.emoji.Count > 0).ToList() });
    }
    static string StripTones(string n)
    {
        int i = n.IndexOf(':'); if (i < 0) return n;
        var rest = n[(i + 1)..].Split(',').Select(x => x.Trim()).Where(x => !x.Contains("skin tone")).ToArray();
        return rest.Length > 0 ? n[..i] + ": " + string.Join(", ", rest) : n[..i];
    }
    public static string Tone(string c)
    {
        var l = new List<string>();
        foreach (var r in c.EnumerateRunes())
            switch (r.Value) { case 0x1F3FB: l.Add("light"); break; case 0x1F3FC: l.Add("medium-light"); break; case 0x1F3FD: l.Add("medium"); break; case 0x1F3FE: l.Add("medium-dark"); break; case 0x1F3FF: l.Add("dark"); break; }
        return string.Join(", ", l);
    }
    public static readonly string[] ToneNames = { "Standard", "Light", "Medium-light", "Medium", "Medium-dark", "Dark" };

    // Picks the variant where every person has the chosen tone (single person, or a couple with the same tone).
    // Mixed-tone couples and other special variants stay available in the popup.
    public static string ToneVariant(Emo e, int tone)
    {
        if (tone < 1 || tone > 5 || e.a.Count == 0) return e.c;
        int target = 0x1F3FA + tone;   // light = 1F3FB ... dark = 1F3FF
        foreach (var v in e.a)
        {
            int n = 0; bool ok = true;
            foreach (var r in v.EnumerateRunes())
                if (r.Value >= 0x1F3FB && r.Value <= 0x1F3FF) { n++; if (r.Value != target) { ok = false; break; } }
            if (ok && n > 0) return v;
        }
        return e.c;
    }
    // The character a grid cell should show (and an ordinary click should insert).
    // A non-standard global default tone always wins over a remembered per-emoji choice, so what is
    // displayed matches what a normal click inserts. Remembered choices only apply while the default is Standard.
    // remembered may be the base itself (user explicitly picked the standard version) or one of its variants.
    public static string EffectiveVariant(Emo e, int defaultTone, string? remembered)
    {
        if (e.a.Count == 0) return e.c;
        if (defaultTone >= 1 && defaultTone <= 5) return ToneVariant(e, defaultTone);
        if (remembered != null && (remembered == e.c || e.a.Contains(remembered))) return remembered;
        return e.c;
    }

    static Db Seed()
    {
        var d = new Db { format = 2 };
        void C(string n, string s)
        {
            var c = new Cat { name = n, icon = Icons.GetValueOrDefault(n, "") };
            foreach (var p in s.Split('|')) { int i = p.IndexOf(' '); c.emoji.Add(new Emo { c = p[..i], n = p[(i + 1)..] }); }
            d.categories.Add(c);
        }
        C("Smileys & People", "😀 grinning face|😂 face with tears of joy|😍 smiling face with heart-eyes|😎 smiling face with sunglasses|🤔 thinking face|😭 loudly crying face|🥳 partying face|👍 thumbs up|👋 waving hand|🙏 folded hands|❤️ red heart");
        C("Animals & Nature", "🐶 dog face|🐱 cat face|🐻 bear|🦊 fox|🐼 panda|🦄 unicorn|🌵 cactus|🌹 rose|🌈 rainbow");
        C("Food & Drink", "🍎 red apple|🍕 pizza|🍔 hamburger|🍟 french fries|🍣 sushi|🍰 shortcake|☕ hot beverage|🍺 beer mug");
        C("Travel & Places", "🚗 automobile|✈️ airplane|🏠 house|🌍 globe showing Europe-Africa|🌙 crescent moon|⏰ alarm clock");
        C("Activities", "⚽ soccer ball|🎆 fireworks|🎮 video game|🏆 trophy|🎨 artist palette|🎉 party popper");
        C("Objects", "💡 light bulb|💻 laptop|📱 mobile phone|🎹 musical keyboard|🎬 clapper board|🔧 wrench|👕 t-shirt");
        C("Symbols", "✨ sparkles|✅ check mark button|❌ cross mark|⭐ star|💯 hundred points|⚠️ warning|🔥 fire");
        return d;
    }
}

// Built-in text symbol groups (toggle in Settings). Items are "name~chars"; '_' in names = space.
sealed class ExtraGroup { public string Id = "", Name = "", Icon = ""; public bool Kao; public string[] Items = Array.Empty<string>(); }
static class Extras
{
    static string[] S(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    public static readonly ExtraGroup[] All =
    {
        new ExtraGroup { Id = "kaomoji", Name = "Kaomoji", Icon = "ツ", Kao = true, Items = new[] {
            @"shrug~¯\_(ツ)_/¯", @"table flip~(╯°□°）╯︵ ┻━┻", @"put table back~┬─┬ ノ( ゜-゜ノ)", @"happy~(◕‿◕)", @"joy~(＾▽＾)", @"smile~(^‿^)", @"wink~(^_~)",
            @"love~(♥‿♥)", @"heart eyes~(´∀｀)♡", @"hug~(づ｡◕‿‿◕｡)づ", @"kiss~(づ￣ ³￣)づ", @"cry~(╥﹏╥)", @"tears~(T_T)", @"sad~(︶︹︶)", @"angry~(ಠ_ಠ)",
            @"rage~(╬ Ò﹏Ó)", @"shock~Σ(°△°|||)︴", @"surprised~(°o°)", @"embarrassed~(⁄ ⁄•⁄ω⁄•⁄ ⁄)", @"confused~(・・ ) ?", @"thinking~(¬‿¬)", @"lenny~( ͡° ͜ʖ ͡°)",
            @"cool~(⌐■_■)", @"deal with it~(•_•) ( •_•)>⌐■-■ (⌐■_■)", @"bear~ʕ•ᴥ•ʔ", @"cat~(=^･ω･^=)", @"dog~U・ᴥ・U", @"sparkles~(ﾉ◕ヮ◕)ﾉ*:･ﾟ✧", @"dance~♪(┌・。・)┌",
            @"running~ε=ε=ε=┌(;*´Д`)ﾉ", @"sleepy~(－_－) zzZ", @"facepalm~(－‸ლ)", @"tired~(´-ω-`)", @"worried~(；一_一)", @"excited~＼(^o^)／", @"fight~(ง •̀_•́)ง",
            @"salute~(｀･ω･´)ゞ", @"bow~m(_ _)m", @"peace~(￣▽￣)v", @"giving up~orz", @"magic~(∩｀-´)⊃━☆ﾟ.*･｡ﾟ", @"gimme~༼ つ ◕_◕ ༽つ", @"zombie~[¬º-°]¬", @"cheers~( ^_^)o自自o(^_^ )" } },
        new ExtraGroup { Id = "arrows", Name = "Arrows", Icon = "→", Items = S("arrow_left~← arrow_up~↑ arrow_right~→ arrow_down~↓ left_right_arrow~↔ up_down_arrow~↕ arrow_up_left~↖ arrow_up_right~↗ arrow_down_right~↘ arrow_down_left~↙ double_arrow_left~⇐ double_arrow_up~⇑ double_arrow_right~⇒ double_arrow_down~⇓ double_arrow_left_right~⇔ heavy_arrow~➜ arrow~➔ arrowhead~➤ black_arrow_right~➡ black_arrow_left~⬅ black_arrow_up~⬆ black_arrow_down~⬇ return_arrow~↩ forward_arrow~↪ anticlockwise_arrow~↺ clockwise_arrow~↻ maps_to~↦ arrows_left_right~⇄ arrows_up_down~⇅ turn_arrow_up_left~↰ turn_arrow_up_right~↱ turn_arrow_down_left~↲ turn_arrow_down_right~↳ curving_up~⤴ curving_down~⤵ curved_arrow~➥ white_arrow_left~⇦ white_arrow_right~⇨ white_arrow_up~⇧ white_arrow_down~⇩ play~▶ reverse~◀ triangle_up~▲ triangle_down~▼") },
        new ExtraGroup { Id = "math", Name = "Math", Icon = "∑", Items = S("plus_minus~± multiply~× divide~÷ not_equal~≠ approximately~≈ less_equal~≤ greater_equal~≥ infinity~∞ square_root~√ sum~∑ product~∏ integral~∫ partial~∂ delta~∆ nabla~∇ pi~π micro~µ degree~° per_mille~‰ quarter~¼ half~½ three_quarters~¾ squared~² cubed~³ element_of~∈ not_element~∉ intersection~∩ union~∪ subset~⊂ superset~⊃ for_all~∀ exists~∃ empty_set~∅ and~∧ or~∨ not~¬ identical~≡ proportional~∝ circled_plus~⊕ circled_times~⊗ angle~∠ perpendicular~⊥ parallel~∥ therefore~∴ because~∵ much_less~≪ much_greater~≫ real_numbers~ℝ natural_numbers~ℕ integers~ℤ rationals~ℚ") },
        new ExtraGroup { Id = "currency", Name = "Currency", Icon = "€", Items = S("dollar~$ euro~€ pound~£ yen~¥ cent~¢ rupee~₹ ruble~₽ won~₩ lira~₺ bitcoin~₿ dong~₫ shekel~₪ baht~฿ hryvnia~₴ naira~₦ peso~₱ currency~¤ colon~₡ guarani~₲ cedi~₵ tenge~₸ manat~₼ lari~₾") },
        new ExtraGroup { Id = "shapes", Name = "Shapes & lines", Icon = "◆", Items = S("square~■ white_square~□ triangle~▲ white_triangle~△ down_triangle~▼ white_down_triangle~▽ diamond~◆ white_diamond~◇ circle~○ black_circle~● bullseye~◎ star~★ white_star~☆ spade~♠ club~♣ heart~♥ diamond_suit~♦ note~♪ notes~♫ quarter_note~♩ beamed_notes~♬ sun~☀ cloud~☁ umbrella~☂ snowman~☃ check~✓ heavy_check~✔ ballot_x~✗ heavy_ballot_x~✘ four_pointed_star~✦ white_four_pointed_star~✧ diamond_cross~❖ reference_mark~※ flower~✿ white_flower~❀ eight_petal~❁ asterisk~✱ open_asterisk~✲ peace~☮ yin_yang~☯ telephone~☎ envelope~✉ scissors~✂ airplane~✈ skull~☠ radioactive~☢ recycle~♻ lightning~⚡ flag~⚑ white_flag~⚐ line~─ vertical_line~│ corner_top_left~┌ corner_top_right~┐ corner_bottom_left~└ corner_bottom_right~┘ tee_right~├ tee_left~┤ tee_down~┬ tee_up~┴ cross~┼ double_line~═ double_vertical~║ full_block~█ dark_shade~▓ medium_shade~▒ light_shade~░ middle_dot~· bullet~• white_bullet~◦") },
        new ExtraGroup { Id = "letters", Name = "Greek & accents", Icon = "Ω", Items = S("alpha~α beta~β gamma~γ delta~δ epsilon~ε zeta~ζ eta~η theta~θ iota~ι kappa~κ lambda~λ mu~μ nu~ν xi~ξ omicron~ο pi~π rho~ρ sigma~σ tau~τ upsilon~υ phi~φ chi~χ psi~ψ omega~ω Gamma~Γ Delta~Δ Theta~Θ Lambda~Λ Xi~Ξ Pi~Π Sigma~Σ Phi~Φ Psi~Ψ Omega~Ω a_umlaut~ä o_umlaut~ö u_umlaut~ü A_umlaut~Ä O_umlaut~Ö U_umlaut~Ü sharp_s~ß e_acute~é e_grave~è e_circumflex~ê a_grave~à a_circumflex~â c_cedilla~ç n_tilde~ñ a_ring~å ae~æ o_slash~ø oe~œ i_grave~ì i_circumflex~î o_circumflex~ô u_circumflex~û l_stroke~ł s_cedilla~ş g_breve~ğ dotless_i~ı") },
        new ExtraGroup { Id = "punct", Name = "Punctuation & legal", Icon = "§", Items = S("copyright~© registered~® trademark~™ section~§ pilcrow~¶ dagger~† double_dagger~‡ bullet~• ellipsis~… en_dash~– em_dash~— left_guillemet~« right_guillemet~» left_double_quote~“ right_double_quote~” left_single_quote~‘ right_single_quote~’ inverted_question~¿ inverted_exclamation~¡ numero~№ celsius~℃ fahrenheit~℉ interrobang~‽ asterism~⁂ reference_mark~※ prime~′ double_prime~″ single_left_guillemet~‹ single_right_guillemet~› low_single_quote~‚ low_double_quote~„ exclamation_question~⁉ question_exclamation~⁈ care_of~℅ service_mark~℠ hyphen~‐ figure_dash~‒") },
    };
    public static Cat Build(ExtraGroup g)
    {
        var c = new Cat { name = g.Name, icon = g.Icon };
        foreach (var it in g.Items) { int i = it.IndexOf('~'); if (i <= 0 || i >= it.Length - 1) continue; c.emoji.Add(new Emo { c = it[(i + 1)..], n = it[..i].Replace('_', ' '), k = g.Name, T = g.Kao ? 2 : 1 }); }
        return c;
    }
}

sealed class Recents
{
    public List<string> Items = new(); Dictionary<string, int> counts = new(); int max;
    static string P => Path.Combine(Store.Dir, "recent.json"); static string CP => Path.Combine(Store.Dir, "recent-counts.json");
    public Recents(int max)
    {
        this.max = Math.Clamp(max, 5, 15);
        try { if (File.Exists(P)) Items = (JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(P)) ?? new()).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList(); } catch { }
        try { if (File.Exists(CP)) counts = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(CP)) ?? new(); } catch { }
        foreach (var e in Items) if (!counts.ContainsKey(e)) counts[e] = 1;   // old history without counts: every entry counts as used once
        Trim();
    }
    public int Max => max;
    public int CountOf(string e) => counts.TryGetValue(e, out var n) ? n : 0;
    void Trim()
    {
        if (Items.Count <= max) return;
        foreach (var gone in Items.Skip(max)) counts.Remove(gone);
        Items.RemoveRange(max, Items.Count - max);
    }
    void Save()
    {
        try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(P, JsonSerializer.Serialize(Items)); File.WriteAllText(CP, JsonSerializer.Serialize(counts)); } catch { }
    }
    public void Add(string e)
    {
        Items.Remove(e); Items.Insert(0, e); counts[e] = CountOf(e) + 1; Trim(); Save();
    }
    public void Resize(int n) { max = Math.Clamp(n, 5, 15); Trim(); Save(); }
    public void Remove(string e) { Items.RemoveAll(x => x == e); counts.Remove(e); Save(); }
    public void Clear() { Items.Clear(); counts.Clear(); Save(); }
    // Older releases stored the toned character that was inserted. Recents are now keyed by the original
    // emoji, so fold any legacy toned entries back into their base emoji and merge their usage counts.
    public bool Normalize(Func<string, string> canonical)
    {
        bool changed = false; var ni = new List<string>(); var nc = new Dictionary<string, int>();
        foreach (var it in Items)
        {
            var k = canonical(it); if (k != it) changed = true;
            if (nc.ContainsKey(k)) nc[k] += CountOf(it); else { ni.Add(k); nc[k] = CountOf(it); }
        }
        if (!changed) return false;
        Items = ni; counts = nc; Trim(); Save(); return true;
    }
    // A blend of how often and how recently: a brand new emoji starts near the top, frequent ones stay near it.
    public IEnumerable<string> Ranked()
    {
        return Items.Select((c, i) => (c, i, score: CountOf(c) + 3.0 * Math.Pow(0.8, i)))
                    .OrderByDescending(x => x.score).ThenBy(x => x.i).Select(x => x.c).ToList();
    }
}
sealed class FavItem { public string c { get; set; } = ""; public bool pinned { get; set; } }
sealed class FavFile { public int version { get; set; } = 2; public List<FavItem> items { get; set; } = new(); }
sealed class Favs
{
    public List<FavItem> Items = new(); public HashSet<string> Set = new(); public HashSet<string> PinnedSet = new(); static string P => Path.Combine(Store.Dir, "favorites.json");
    public Favs()
    {
        try
        {
            if (File.Exists(P))
            {
                var raw = File.ReadAllText(P).TrimStart();
                if (raw.StartsWith("["))   // v1: plain array of emoji, oldest first
                    Items = (JsonSerializer.Deserialize<List<string>>(raw) ?? new()).Where(x => !string.IsNullOrEmpty(x)).Distinct().Select(x => new FavItem { c = x }).ToList();
                else
                    Items = (JsonSerializer.Deserialize<FavFile>(raw)?.items ?? new()).Where(x => x != null && !string.IsNullOrEmpty(x.c)).GroupBy(x => x.c).Select(g => g.First()).ToList();
            }
        }
        catch { Items = new(); }
        RebuildSets();
    }
    void RebuildSets() { Set = new HashSet<string>(Items.Select(x => x.c)); PinnedSet = new HashSet<string>(Items.Where(x => x.pinned).Select(x => x.c)); }
    void Save() { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(P, JsonSerializer.Serialize(new FavFile { items = Items }, new JsonSerializerOptions { WriteIndented = true })); } catch { } }
    public bool Toggle(string c)
    {
        bool add;
        if (Set.Contains(c)) { Items.RemoveAll(x => x.c == c); add = false; }
        else { Items.Add(new FavItem { c = c }); add = true; }
        RebuildSets(); Save(); return add;
    }
    public void Remove(string c) { if (!Set.Contains(c)) return; Items.RemoveAll(x => x.c == c); RebuildSets(); Save(); }
    public void Pin(string c, bool on)
    {
        var it = Items.FirstOrDefault(x => x.c == c); if (it == null) return;
        it.pinned = on; Normalize(); RebuildSets(); Save();
    }
    void Normalize() { var sorted = Items.Where(x => x.pinned).Concat(Items.Where(x => !x.pinned)).ToList(); Items.Clear(); Items.AddRange(sorted); }
    public bool CanMove(string c, int dir)
    {
        int i = Items.FindIndex(x => x.c == c); if (i < 0) return false;
        int j = i + dir; return j >= 0 && j < Items.Count && Items[j].pinned == Items[i].pinned;
    }
    public void Move(string c, int dir)
    {
        if (!CanMove(c, dir)) return;
        int i = Items.FindIndex(x => x.c == c), j = i + dir;
        (Items[i], Items[j]) = (Items[j], Items[i]); RebuildSets(); Save();
    }
    // Favorites are keyed by the original emoji too: fold legacy toned favorites into one base entry.
    public bool Normalize(Func<string, string> canonical)
    {
        bool changed = false; var list = new List<FavItem>();
        foreach (var it in Items)
        {
            var k = canonical(it.c); if (k != it.c) changed = true;
            var ex = list.FirstOrDefault(x => x.c == k);
            if (ex == null) list.Add(new FavItem { c = k, pinned = it.pinned }); else if (it.pinned) ex.pinned = true;
        }
        if (!changed) return false;
        Items = list; Normalize(); RebuildSets(); Save(); return true;
    }
}
// Per-emoji last chosen tone ("remember my last choice"). Stored separately from settings; a value equal to the
// base emoji means the user explicitly picked the standard yellow version.
static class ToneMemory
{
    static readonly Dictionary<string, string> map = LoadMap(); static string P => Path.Combine(Store.Dir, "tones.json");
    static Dictionary<string, string> LoadMap() { try { if (File.Exists(P)) return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(P)) ?? new(); } catch { } return new(); }
    public static int Count => map.Count;
    public static IEnumerable<string> Values => map.Values;
    public static string? Get(string baseEmoji) => map.TryGetValue(baseEmoji, out var v) ? v : null;
    public static void Set(string baseEmoji, string picked)
    {
        if (map.TryGetValue(baseEmoji, out var old) && old == picked) return;
        map[baseEmoji] = picked; Save();
    }
    static void Save() { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(P, JsonSerializer.Serialize(map)); } catch { } }
    public static void Clear() { map.Clear(); try { if (File.Exists(P)) File.Delete(P); } catch { } }
}

// ───────────────────────── Search languages (Unicode CLDR keywords) ─────────────────────────
static class Langs
{
    public static readonly (string code, string name)[] All =
    {
        ("de", "Deutsch (German)"), ("es", "Español (Spanish)"), ("fr", "Français (French)"), ("it", "Italiano (Italian)"), ("pt", "Português (Portuguese)"),
        ("nl", "Nederlands (Dutch)"), ("pl", "Polski (Polish)"), ("tr", "Türkçe (Turkish)"), ("ru", "Русский (Russian)"), ("sv", "Svenska (Swedish)"),
        ("ja", "日本語 (Japanese)"), ("ko", "한국어 (Korean)"), ("zh", "中文 (Chinese)")
    };
    static string PathOf(string c) => Path.Combine(Store.Dir, "lang", c + ".json");
    public static string Strip(string e) => e.Replace("\uFE0F", "");
    public static Dictionary<string, string>? Load(string c) { try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(PathOf(c))); } catch { return null; } }

    public static async Task<bool> EnsureAsync(string c)
    {
        if (File.Exists(PathOf(c))) return true;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            var map = new Dictionary<string, string>();
            string b = "https://raw.githubusercontent.com/unicode-org/cldr-json/main/cldr-json/";
            foreach (var url in new[] { b + $"cldr-annotations-full/annotations/{c}/annotations.json", b + $"cldr-annotations-derived-full/annotationsDerived/{c}/annotations.json" })
            {
                var json = await http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var ann = doc.RootElement.EnumerateObject().First().Value.GetProperty("annotations");
                foreach (var p in ann.EnumerateObject())
                {
                    if (p.Name.EnumerateRunes().Any(r => r.Value >= 0x1F3FB && r.Value <= 0x1F3FF)) continue;   // skip skin-tone entries
                    var words = new List<string>();
                    foreach (var key in new[] { "tts", "default" }) if (p.Value.TryGetProperty(key, out var arr)) foreach (var w in arr.EnumerateArray()) words.Add(w.GetString() ?? "");
                    var k = Strip(p.Name); var text = string.Join(" ", words).ToLowerInvariant();
                    map[k] = map.TryGetValue(k, out var old) ? old + " " + text : text;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(c))!); File.WriteAllText(PathOf(c), JsonSerializer.Serialize(map)); return true;
        }
        catch { return false; }
    }
}

// ───────────────────────── Emoji images (bundled -> disk cache -> download) ─────────────────────────
static class Img
{
    static string pack = "noto3d"; static int px = 48, gen;
    static readonly Dictionary<string, ImageSource> mem = new(); static readonly HashSet<string> busy = new(), failed = new();
    static readonly SemaphoreSlim Gate = new(4);
    static readonly Lazy<System.Net.Http.HttpClient> Http = new(() =>
    { var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("EmojiPicker/3"); return h; });
    public static event Action? Changed; static bool queued;

    static string[] Dirs(string pk) => new[] { Path.Combine(AppContext.BaseDirectory, "img", pk), Path.Combine(Store.Dir, "img", pk) };   // bundled first, then cache

    public static void Configure(string pk, int pixels)
    {
        pixels = Math.Max(24, pixels);
        if (pk == pack && pixels == px) return;
        pack = pk; px = pixels; gen++; mem.Clear(); busy.Clear(); failed.Clear();
    }
    public static bool Failed(string e) => failed.Contains(e);
    public static ImageSource? Get(string e)
    {
        if (mem.TryGetValue(e, out var s)) return s;
        if (!failed.Contains(e) && busy.Add(e)) _ = Load(e);
        return null;
    }

    static string[] Candidates(string e, string pk)
    {
        var cps = e.EnumerateRunes().Select(r => r.Value).ToList();
        string J(IEnumerable<int> c) => pk == "twemoji" ? string.Join("-", c.Select(v => v.ToString("x"))) : "emoji_u" + string.Join("_", c.Select(v => v.ToString("x4")));
        var full = J(cps); var strip = J(cps.Where(v => v != 0xFE0F));
        if (full == strip) return new[] { full };
        bool keepFirst = pk == "twemoji" && cps.Contains(0x200D);   // Twemoji keeps FE0F inside ZWJ sequences; Noto never does
        return keepFirst ? new[] { full, strip } : new[] { strip, full };
    }
    static string Url(string key, string pk) => pk switch
    {
        "twemoji" => $"https://raw.githubusercontent.com/jdecked/twemoji/main/assets/72x72/{key}.png",
        "noto2d" => $"https://raw.githubusercontent.com/googlefonts/noto-emoji/main/2D/png/128/{key}.png",
        _ => $"https://raw.githubusercontent.com/googlefonts/noto-emoji/main/3D/png/128/{key}.png"
    };
    static string? Find(string[] keys, string pk) { foreach (var d in Dirs(pk)) foreach (var k in keys) { var f = Path.Combine(d, k + ".png"); if (File.Exists(f)) return f; } return null; }

    static async Task<byte[]?> Fetch(string e, string pk, bool needBytes)
    {
        var keys = Candidates(e, pk); var found = Find(keys, pk);
        if (found != null) return needBytes ? File.ReadAllBytes(found) : Array.Empty<byte>();
        var cache = Dirs(pk)[1];
        foreach (var k in keys)
        {
            try
            {
                var b = await Http.Value.GetByteArrayAsync(Url(k, pk));
                Directory.CreateDirectory(cache); File.WriteAllBytes(Path.Combine(cache, k + ".png"), b); return b;
            }
            catch { }
        }
        return null;
    }
    static ImageSource? Decode(byte[] b, int pixels)
    {
        try { var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = pixels; bi.StreamSource = new MemoryStream(b); bi.EndInit(); bi.Freeze(); return bi; }
        catch { return null; }
    }
    static async Task Load(string e)
    {
        int g = gen; string pk = pack; int p = px; ImageSource? src = null;
        await Gate.WaitAsync();
        try { src = await Task.Run(async () => { var b = await Fetch(e, pk, true); return b == null ? null : Decode(b, p); }); } catch { }
        finally { Gate.Release(); }
        if (g != gen) return;
        busy.Remove(e);
        if (src != null) { if (mem.Count > 500) mem.Clear(); mem[e] = src; } else failed.Add(e);
        Notify();
    }
    static void Notify()
    {
        if (queued) return; queued = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { queued = false; Changed?.Invoke(); }));
    }

    public static async Task PrefetchAsync(List<string> all, string pk, bool ignoreDoneMarker = false)
    {
        if (!ignoreDoneMarker) foreach (var d in Dirs(pk)) if (File.Exists(Path.Combine(d, ".done"))) return;   // a bundled or finished cache needs no prefetch
        var cache = Dirs(pk)[1]; Directory.CreateDirectory(cache); int fails = 0;
        await Parallel.ForEachAsync(all.Distinct(), new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (e, _) => { if (await Fetch(e, pk, false) == null) Interlocked.Increment(ref fails); });
        if (fails < Math.Max(5, all.Count / 40)) File.WriteAllText(Path.Combine(cache, ".done"), "");
    }
}

// ───────────────────────── White text with black outline (symbols, kaomoji) ─────────────────────────
static class Outline
{
    static readonly Typeface Face = new(new FontFamily("Segoe UI, Segoe UI Symbol, Yu Gothic UI, Meiryo UI, Microsoft YaHei UI, Segoe UI Emoji"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Pen Edge = MakePen();
    static readonly Dictionary<(string, double), (FormattedText ft, Geometry g)> cache = new();
    static Pen MakePen() { var b = new SolidColorBrush(Color.FromArgb(0xE6, 0, 0, 0)); b.Freeze(); var p = new Pen(b, 3.2) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }
    static (FormattedText ft, Geometry g) Get(string t, double sz, double ppd)
    {
        if (cache.TryGetValue((t, sz), out var v)) return v;
        if (cache.Count > 600) cache.Clear();
        var ft = new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, sz, Brushes.White, ppd);
        var g = ft.BuildGeometry(new Point(0, 0)); try { g.Freeze(); } catch { }
        return cache[(t, sz)] = (ft, g);
    }
    public static double Width(string t, double sz, double ppd) => Get(t, sz, ppd).ft.WidthIncludingTrailingWhitespace;
    public static double Height(string t, double sz, double ppd) => Get(t, sz, ppd).ft.Height;
    public static void Draw(DrawingContext dc, string t, double sz, Point o, double ppd)
    {
        var (ft, g) = Get(t, sz, ppd);
        dc.PushTransform(new TranslateTransform(o.X, o.Y)); dc.DrawGeometry(null, Edge, g); dc.Pop();
        dc.DrawText(ft, o);
    }
}

// ───────────────────────── Category tab bar (scrolls when the window is narrow) ─────────────────────────
sealed class TabBar : FrameworkElement
{
    readonly List<(string icon, string name, bool text)> items = new(); int active = -1, hot = -1, kb = -1; double scroll; const double MinSlot = 38;
    Brush hotB = Brushes.Gray, accB = Brushes.White; Pen kbPen = new(Brushes.White, 1.6);
    public event Action<string>? Clicked;
    public TabBar() { ClipToBounds = true; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }
    static Brush Br(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public void SetTheme(Theme t) { hotB = Br(t.Hot); accB = Br(t.Accent); kbPen = new Pen(accB, 1.8); InvalidateVisual(); }
    public void Set(List<(string, string, bool)> l) { items.Clear(); items.AddRange(l); active = -1; kb = -1; scroll = 0; InvalidateVisual(); }
    public int Count => items.Count; public int ActiveIndex => active; public string NameAt(int i) => items[i].name;
    double SlotW => Math.Max(MinSlot, ActualWidth / Math.Max(1, items.Count));
    double Content => SlotW * items.Count;
    void Clamp() => scroll = Math.Clamp(scroll, 0, Math.Max(0, Content - ActualWidth));
    void EnsureVisible(int i) { double l = i * SlotW, r = l + SlotW; if (l < scroll) scroll = l; else if (r > scroll + ActualWidth) scroll = r - ActualWidth; Clamp(); }
    public void SetActive(string name) { int i = items.FindIndex(x => x.name == name); if (i >= 0 && i != active) { active = i; EnsureVisible(i); InvalidateVisual(); } }
    public void SetKb(int i) { kb = i; if (i >= 0) EnsureVisible(i); InvalidateVisual(); }
    protected override Size MeasureOverride(Size a) => new Size(double.IsInfinity(a.Width) ? 300 : a.Width, 38);
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Clamp(); InvalidateVisual(); }
    Rect Slot(int i) => new Rect(i * SlotW - scroll, 0, SlotW, ActualHeight);
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < items.Count; i++)
        {
            var s = Slot(i); if (s.Right < 0 || s.X > ActualWidth) continue;
            if (i == hot) dc.DrawRoundedRectangle(hotB, null, new Rect(s.X + 2, 3, s.Width - 4, s.Height - 6), 7, 7);
            if (i == kb) dc.DrawRoundedRectangle(null, kbPen, new Rect(s.X + 2, 3, s.Width - 4, s.Height - 6), 7, 7);
            if (items[i].text)
            {
                double w = Outline.Width(items[i].icon, 15, ppd), h = Outline.Height(items[i].icon, 15, ppd);
                Outline.Draw(dc, items[i].icon, 15, new Point(s.X + (s.Width - w) / 2, (s.Height - h) / 2 - 1), ppd);
            }
            else
            {
                var r = new Rect(s.X + (s.Width - 20) / 2, (s.Height - 20) / 2 - 1, 20, 20); var img = Img.Get(items[i].icon);
                if (img != null) dc.DrawImage(img, r);
                else if (Img.Failed(items[i].icon)) Outline.Draw(dc, items[i].icon, 15, new Point(r.X, r.Y), ppd);
            }
            if (i == active) dc.DrawRoundedRectangle(accB, null, new Rect(s.X + s.Width / 2 - 8, s.Height - 4, 16, 2.5), 1.2, 1.2);
        }
    }
    int At(Point p) { if (items.Count == 0) return -1; int i = (int)((p.X + scroll) / SlotW); return i >= 0 && i < items.Count ? i : -1; }
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e) { int i = At(e.GetPosition(this)); if (i != hot) { hot = i; ToolTip = i >= 0 ? items[i].name : null; InvalidateVisual(); } }
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { hot = -1; InvalidateVisual(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { scroll -= e.Delta * 0.5; Clamp(); InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { int i = At(e.GetPosition(this)); if (i >= 0) Clicked?.Invoke(items[i].name); }
}

// ───────────────────────── Custom-drawn grid (emoji images, symbols, kaomoji) ─────────────────────────
sealed class EmojiGrid : FrameworkElement
{
    const double Pad = 10, HeadH = 30, NoteH = 28;
    double Sz = 30, Gap = 8, ppd = 1; double Cell => Sz + Gap;
	double KSz => Math.Clamp(Sz * 0.55, 13, 22);
	double SSz => Math.Clamp(Sz * 0.8, 16, 34);
    public sealed class Row { public string? Head, Note; public Emo[]? Items; public double[] X = Array.Empty<double>(), W = Array.Empty<double>(); public double Y, H; }
    readonly List<(string t, IList<Emo> items, string? note)> secs = new();
    readonly List<Row> rows = new(); readonly Dictionary<string, double> anchors = new();
    double total, offset; string curSec = "";
    Row? hotRow; int hotCol = -1; Row? selRow; int selCol = -1; Emo? selEmo;
    Row? pRow; int pCol = -1; bool lpFired, dragging; double dragY0, dragOff0;
    bool variantsOn = true, dotsOn = true;
    int preferredTone; bool rememberToneOn = true;   // grid display override: global default tone first, then a remembered per-emoji tone
    readonly DispatcherTimer lp = new() { Interval = TimeSpan.FromMilliseconds(420) };
    Emo? varFor; List<string> varList = new(); Rect varBox; readonly List<Rect> varRects = new(); int varHot = -1, varCols = 1;
    public HashSet<string>? Favs, Pinned;
    Brush dim = Brushes.Gray, hotB = Brushes.Gray, accFill = Brushes.Blue, popB = Brushes.Black, thumbB = Brushes.White; Pen accPen = new(Brushes.Blue, 1.6), popPen = new(Brushes.Gray, 1);
    static readonly Typeface Face = new("Segoe UI"); static readonly Brush Gold = MakeGold();
    static Brush MakeGold() { var b = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)); b.Freeze(); return b; }
    public event Action<string>? Picked, VariantPicked, Hovered, SectionChanged, Favorite;

    public EmojiGrid()
    {
        ClipToBounds = true; SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        lp.Tick += (_, _) => { lp.Stop(); if (variantsOn && pRow != null && pRow.Items![pCol].a.Count > 0) { lpFired = true; SetSel(pRow, pCol); OpenVar(pRow.Items[pCol], CellRect(pRow, pCol)); } };
    }
    static Brush Br(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public void SetTheme(Theme t)
    {
        dim = Br(t.Dim); hotB = Br(t.Hot); var a = t.Accent; var ab = Br(a);
        accFill = Br(Color.FromArgb(0x40, a.R, a.G, a.B)); accPen = new Pen(ab, 1.8); popB = Br(t.Pop); popPen = new Pen(Br(t.Edge), 1);
        thumbB = Br(Color.FromArgb(0x99, t.Fg.R, t.Fg.G, t.Fg.B)); InvalidateVisual();
    }
    public void Configure(double sz, double gap, bool variants, bool dots, int defaultTone = 0, bool rememberTone = true)
    {
        Sz = sz; Gap = gap; variantsOn = variants; dotsOn = dots && variants; preferredTone = defaultTone; rememberToneOn = rememberTone; Layout();
    }

    // The character painted in a cell. Favorites, recents and favorites markers keep using the original emoji code (e.c),
    // while the artwork is the preferred tone variant. A remembered per-emoji tone is shown only while the default is Standard.
    string Shown(Emo e)
    {
        if (!rememberToneOn) return Store.EffectiveVariant(e, preferredTone, null);
        return Store.EffectiveVariant(e, preferredTone, ToneMemory.Get(e.c));
    }

    public void Clear() { secs.Clear(); offset = 0; CloseVar(); }
    public void Add(string title, IList<Emo> items) => secs.Add((title, items, null));
    public void AddNote(string title, string note) => secs.Add((title, Array.Empty<Emo>(), note));
    public void Done() => Layout();
    public void JumpTo(string name) { if (anchors.TryGetValue(name, out var y)) SetOffset(y); }

    double ItemW(Emo e) => e.T == 2 ? Math.Max(Cell, Outline.Width(e.c, KSz, ppd) + 24) : Cell;
    void Layout()
    {
        rows.Clear(); anchors.Clear(); total = 0; hotRow = null; selRow = null; pRow = null; CloseVar();
        double w = ActualWidth; if (w <= 0) { InvalidateVisual(); return; }
        ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double avail = w - 2 * Pad; int cols = Math.Max(3, (int)(avail / Cell)); double x0 = (w - cols * Cell) / 2;
        var cur = new List<Emo>(); var ws = new List<double>(); double used = 0;
        void Flush()
        {
            if (cur.Count == 0) return;
            bool uni = ws.All(v => v == Cell); double x = uni ? x0 : Pad; var xs = new double[cur.Count];
            for (int i = 0; i < xs.Length; i++) { xs[i] = x; x += ws[i]; }
            rows.Add(new Row { Items = cur.ToArray(), X = xs, W = ws.ToArray(), Y = total, H = Cell }); total += Cell; cur.Clear(); ws.Clear(); used = 0;
        }
        foreach (var (t, items, note) in secs)
        {
            anchors[t] = total; rows.Add(new Row { Head = t, Y = total, H = HeadH }); total += HeadH;
            if (note != null) { rows.Add(new Row { Note = note, Y = total, H = NoteH }); total += NoteH; }
            foreach (var e in items) { double iw = ItemW(e); if (used + iw > avail && cur.Count > 0) Flush(); cur.Add(e); ws.Add(iw); used += iw; }
            Flush();
        }
        total += 6;
        if (selEmo != null) foreach (var r in rows) if (r.Items != null) { int c = Array.IndexOf(r.Items, selEmo); if (c >= 0) { selRow = r; selCol = c; } }
        offset = Math.Clamp(offset, 0, MaxOff()); UpdateSection(); InvalidateVisual();
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Layout(); }
    double MaxOff() => Math.Max(0, total - ActualHeight);
    void SetOffset(double v) { offset = Math.Clamp(v, 0, MaxOff()); UpdateSection(); InvalidateVisual(); }
    void UpdateSection()
    {
        string cur = ""; foreach (var kv in anchors) if (kv.Value <= offset + HeadH * 0.6) cur = kv.Key;
        if (cur != curSec) { curSec = cur; SectionChanged?.Invoke(cur); }
    }

    // ── keyboard selection ──
    public Emo? Current => selRow?.Items?[selCol];
    public void ClearSel() { selRow = null; selCol = -1; selEmo = null; InvalidateVisual(); }
    public void SelectFirst() { var r = rows.FirstOrDefault(x => x.Items != null); if (r == null) { ClearSel(); return; } SetSel(r, 0); }
    public void SelectFirstOfSection(string name) { if (!anchors.TryGetValue(name, out var y)) return; var r = rows.FirstOrDefault(x => x.Items != null && x.Y >= y); if (r != null) SetSel(r, 0); }
    void SetSel(Row r, int c) { selRow = r; selCol = c; selEmo = r.Items![c]; EnsureVisible(r); Hovered?.Invoke(selEmo.n); InvalidateVisual(); }
    int NextRow(int ri, int dir) { for (int i = ri + dir; i >= 0 && i < rows.Count; i += dir) if (rows[i].Items != null) return i; return -1; }
    static int Nearest(Row r, double cx) { int best = 0; double bd = double.MaxValue; for (int i = 0; i < r.Items!.Length; i++) { double d = Math.Abs(r.X[i] + r.W[i] / 2 - cx); if (d < bd) { bd = d; best = i; } } return best; }
    public bool Move(int dx, int dy)   // false = tried to go up past the first row (caller jumps to the category bar)
    {
        if (selRow == null) { if (dy < 0) return false; var r0 = rows.FirstOrDefault(x => x.Items != null && x.Y + x.H > offset); if (r0 != null) SetSel(r0, 0); return true; }
        int ri = rows.IndexOf(selRow), c = selCol; var r = selRow;
        if (dx != 0)
        {
            if (c + dx >= 0 && c + dx < r.Items!.Length) c += dx;
            else { int nr = NextRow(ri, dx); if (nr >= 0) { r = rows[nr]; c = dx > 0 ? 0 : r.Items!.Length - 1; } }
        }
        if (dy != 0)
        {
            int nr = NextRow(ri, dy); if (nr < 0) return dy > 0;
            double cx = r.X[c] + r.W[c] / 2; r = rows[nr]; c = Nearest(r, cx);
        }
        SetSel(r, c); return true;
    }
    public void Page(int dir) => SetOffset(offset + dir * ActualHeight * 0.85);
    void EnsureVisible(Row r)
    {
        double top = r.Y; int i = rows.IndexOf(r); if (i > 0 && rows[i - 1].Head != null) top = rows[i - 1].Y;
        if (top < offset) SetOffset(top); else if (r.Y + r.H > offset + ActualHeight) SetOffset(r.Y + r.H - ActualHeight + 4);
    }

    // ── geometry ──
    Rect CellRect(Row r, int c) => new Rect(r.X[c], r.Y - offset, r.W[c], r.H);
    bool Locate(Point p, out Row? row, out int col)
    {
        row = null; col = -1; double y = p.Y + offset;
        foreach (var r in rows)
            if (y >= r.Y && y < r.Y + r.H)
            {
                if (r.Items == null) return false;
                for (int i = 0; i < r.Items.Length; i++) if (p.X >= r.X[i] && p.X < r.X[i] + r.W[i]) { row = r; col = i; return true; }
                return false;
            }
        return false;
    }
    (double ty, double th) Thumb() { double h = ActualHeight, th = Math.Max(30, h * h / total), mo = MaxOff(); return (mo > 0 ? offset / mo * (h - th) : 0, th); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        foreach (var r in rows)
        {
            if (r.Y + r.H < offset) continue; if (r.Y > offset + h) break;
            double y = r.Y - offset;
            if (r.Head != null) { dc.DrawText(new FormattedText(r.Head, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12.5, dim, ppd), new Point(Pad + 2, y + 8)); continue; }
            if (r.Note != null) { dc.DrawText(new FormattedText(r.Note, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, dim, ppd), new Point(Pad + 2, y + 4)); continue; }
            for (int i = 0; i < r.Items!.Length; i++)
            {
                var e = r.Items[i]; var cr = CellRect(r, i); var inner = new Rect(cr.X + 1, cr.Y + 1, cr.Width - 2, cr.Height - 2);
                if (r == hotRow && i == hotCol) dc.DrawRoundedRectangle(hotB, null, inner, 9, 9);
                if (r == selRow && i == selCol) dc.DrawRoundedRectangle(accFill, accPen, inner, 9, 9);
                if (e.T == 0) { var shown = e.Base.Length > 0 ? e.c : Shown(e); DrawEmoji(dc, shown, new Rect(cr.X + (cr.Width - Sz) / 2, cr.Y + (cr.Height - Sz) / 2, Sz, Sz)); }
                else
                {
                    double fs = e.T == 2 ? KSz : SSz; double tw = Outline.Width(e.c, fs, ppd), th = Outline.Height(e.c, fs, ppd);
                    Outline.Draw(dc, e.c, fs, new Point(cr.X + (cr.Width - tw) / 2, cr.Y + (cr.Height - th) / 2), ppd);
                }
                if (dotsOn && e.a.Count > 0) dc.DrawEllipse(dim, null, new Point(cr.Right - 4, cr.Bottom - 4), 1.8, 1.8);
                if (Favs != null && Favs.Contains(e.c)) dc.DrawText(new FormattedText("★", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, Gold, ppd), new Point(cr.Right - 13, cr.Y + 1));
                if (Pinned != null && Pinned.Contains(e.c)) DrawPin(dc, cr);
            }
        }
        if (total > h) { var (ty, th) = Thumb(); dc.DrawRoundedRectangle(thumbB, null, new Rect(w - 7, ty, 4, th), 2, 2); }
        if (varFor != null)
        {
            dc.DrawRoundedRectangle(popB, popPen, varBox, 11, 11);
            for (int i = 0; i < varRects.Count; i++)
            {
                var q = varRects[i];
                if (i == varHot) dc.DrawRoundedRectangle(accFill, accPen, q, 8, 8);
                DrawEmoji(dc, varList[i], new Rect(q.X + 3, q.Y + 3, Sz, Sz));
                if (Favs != null && Favs.Contains(varFor.c)) dc.DrawText(new FormattedText("★", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, Gold, ppd), new Point(q.Right - 13, q.Y + 1));
                if (Pinned != null && Pinned.Contains(varFor.c)) DrawPin(dc, q);
            }
        }
    }
    void DrawPin(DrawingContext dc, Rect r) => dc.DrawRoundedRectangle(Gold, null, new Rect(r.X + (r.Width - 12) / 2, r.Bottom - 5, 12, 2.4), 1.2, 1.2);   // small gold bar = pinned favorite
    void DrawEmoji(DrawingContext dc, string c, Rect r)
    {
        var img = Img.Get(c);
        if (img != null) dc.DrawImage(img, r);
        else if (Img.Failed(c)) Outline.Draw(dc, c, Sz * 0.75, new Point(r.X, r.Y), ppd);
        else dc.DrawEllipse(hotB, null, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width * 0.3, r.Height * 0.3);
    }

    // ── variants popup (long-press with the mouse, or hold Enter) ──
    public bool VarOpen => varFor != null;
    public string? VarCurrent => varFor != null && varHot >= 0 ? varList[varHot] : null;
    void OpenVar(Emo e, Rect cell)
    {
        if (!variantsOn || e.a.Count == 0) return;
        varFor = e; varList = new List<string> { e.c }; varList.AddRange(e.a);
        int n = varList.Count, vc = Math.Min(n, 6), vr = (n + vc - 1) / vc; varCols = vc; double vs = Sz + 6, bw = vc * vs + 12, bh = vr * vs + 12;
        double x = Math.Clamp(cell.X + cell.Width / 2 - bw / 2, 4, Math.Max(4, ActualWidth - bw - 4)), y = cell.Y - bh - 4; if (y < 4) y = cell.Bottom + 4;
        y = Math.Clamp(y, 4, Math.Max(4, ActualHeight - bh - 4)); varBox = new Rect(x, y, bw, bh);
        varRects.Clear(); for (int i = 0; i < n; i++) varRects.Add(new Rect(x + 6 + (i % vc) * vs, y + 6 + (i / vc) * vs, vs, vs));
        varHot = varList.IndexOf(Shown(e));   // highlight the variant currently shown in the grid; every choice stays available
        InvalidateVisual();
    }
    public void OpenVarForCurrent()
    {
        if (!variantsOn || selRow == null || Current == null || Current.a.Count == 0) return;
        OpenVar(Current, CellRect(selRow, selCol)); Hovered?.Invoke(Current.n); InvalidateVisual();
    }
    void CloseVar() { if (varFor != null) { varFor = null; varRects.Clear(); InvalidateVisual(); } }
    public void CloseVariants() => CloseVar();
    public void VarMove(int dx, int dy)
    {
        if (varFor == null) return; int n = varList.Count, i = varHot < 0 ? 0 : varHot;
        if (dx != 0) i = Math.Clamp(i + dx, 0, n - 1);
        if (dy != 0) { int ni = i + dy * varCols; if (ni >= 0 && ni < n) i = ni; }
        varHot = i; Hovered?.Invoke(varFor.n + (i > 0 ? " · " + Store.Tone(varList[i]) : "")); InvalidateVisual();
    }
    int VarAt(Point p) { for (int i = 0; i < varRects.Count; i++) if (varRects[i].Contains(p)) return i; return -1; }

    // ── mouse ──
    void UpdateHot(Point p)
    {
        Locate(p, out var r, out var c);
        if (r != hotRow || c != hotCol) { hotRow = r; hotCol = c; InvalidateVisual(); if (r != null) Hovered?.Invoke(r.Items![c].n); }
    }
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (dragging) { var (_, th) = Thumb(); double span = ActualHeight - th; if (span > 0) SetOffset(dragOff0 + (p.Y - dragY0) * MaxOff() / span); return; }
        if (varFor != null)
        {
            int i = VarAt(p); if (i != varHot) { varHot = i; InvalidateVisual(); if (i >= 0) Hovered?.Invoke(varFor.n + (i > 0 ? " · " + Store.Tone(varList[i]) : "")); }
            return;
        }
        UpdateHot(p);
    }
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { if (!dragging) { hotRow = null; hotCol = -1; InvalidateVisual(); } }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { CloseVar(); SetOffset(offset - e.Delta * 0.6); UpdateHot(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (varFor != null) { int i = VarAt(p); if (i >= 0) { var c = varList[i]; CloseVar(); VariantPicked?.Invoke(c); } else CloseVar(); e.Handled = true; return; }
        if (total > ActualHeight && p.X >= ActualWidth - 14)
        {
            var (ty, th) = Thumb();
            if (p.Y < ty) Page(-1); else if (p.Y > ty + th) Page(1); else { dragging = true; dragY0 = p.Y; dragOff0 = offset; CaptureMouse(); }
            return;
        }
        if (Locate(p, out var r, out var c2)) { pRow = r; pCol = c2; lpFired = false; CaptureMouse(); if (variantsOn && r!.Items![c2].a.Count > 0) lp.Start(); }
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        lp.Stop(); var p = e.GetPosition(this); if (IsMouseCaptured) ReleaseMouseCapture();
        if (dragging) { dragging = false; return; }
        if (lpFired) { lpFired = false; pRow = null; int i = VarAt(p); if (i >= 0) { var c = varList[i]; CloseVar(); VariantPicked?.Invoke(c); } return; }
        if (pRow != null)
        {
            if (Locate(p, out var r, out var c2) && r == pRow && c2 == pCol) { SetSel(r!, c2); Picked?.Invoke(r!.Items![c2].c); }
            pRow = null;
        }
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)   // right-click toggles favorite
    {
        var p = e.GetPosition(this);
        if (varFor != null) { int i = VarAt(p); if (i >= 0) { Favorite?.Invoke(varList[i]); InvalidateVisual(); } return; }
        if (Locate(p, out var r, out var c)) { Favorite?.Invoke(r!.Items![c].c); InvalidateVisual(); }
    }
}

// ───────────────────────── Resize grip ─────────────────────────
sealed class Grip : FrameworkElement
{
    public Brush B = Brushes.Gray;
    public Grip() { Width = 18; Height = 18; Cursor = Cursors.SizeNWSE; }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 18, 18));
        for (int i = 0; i < 3; i++) for (int j = 0; j <= i; j++) dc.DrawEllipse(B, null, new Point(15 - j * 4.5, 6 + i * 4.5), 1.1, 1.1);
    }
}

// ───────────────────────── Popup window ─────────────────────────
sealed class Popup : Window
{
    public readonly bool Layered; readonly Settings s; Db db; readonly Recents rec; readonly Favs favs;
    readonly Border shell = new(), gloss = new(), fieldBox = new(), footer = new();
    readonly EmojiGrid grid = new(); readonly TabBar tabs = new(); readonly Grip grip = new();
    readonly TextBlock qText = new(), status = new(), gear = new(), heart = new(); readonly Run qRun = new(), caretRun = new("▏");
    readonly List<Cat> view = new(), extraCats = new(); readonly List<Emo> flat = new(); readonly Dictionary<string, Emo> byChar = new();
    readonly IntPtr hwnd; IntPtr target, kbHook, msHook; readonly N.Hook kbProc, msProc;
    bool hotRegistered, hotViaHook; int hotMods = Hotkey.DefaultMods, hotKey = Hotkey.DefaultKey;
    readonly HashSet<uint> eaten = new(); Brush fgB = Brushes.White, dimB = Brushes.Gray;
    string query = ""; bool rq, preview, resizing, tabFocus, enterHeld, enterFired, enterSwallow; double rw0, rh0; N.POINT rp0; int tabIdx; Emo? enterEmo;
    readonly DispatcherTimer enterT = new() { Interval = TimeSpan.FromMilliseconds(420) };
    const string IdlePlain = "Type to search · arrows select · Enter inserts · Esc closes";
    string Idle => s.variantPicker ? "Type to search · arrows select · Enter inserts (hold for skin tones) · Esc closes" : IdlePlain;

    public static bool NeedLayered(Settings s) { var k = Themes.Kind(Themes.Get(s.theme), s.engine); return k == Glass.Fake || k == Glass.Solid; }
    public bool Previewing => preview;

    public Popup(Settings st, Db d, Recents r, Favs f, bool layered)
    {
        s = st; db = d; rec = r; favs = f; Layered = layered; grid.Favs = f.Set; grid.Pinned = f.PinnedSet;
        AllowsTransparency = layered; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        Background = Brushes.Transparent; MinWidth = 260; MinHeight = 300; Width = Math.Max(260, s.w); Height = Math.Max(300, s.h);
        UseLayoutRounding = true; SnapsToDevicePixels = true;

        qText.Inlines.Add(qRun); qText.Inlines.Add(caretRun); qText.FontSize = 14; qText.VerticalAlignment = VerticalAlignment.Center; qText.TextTrimming = TextTrimming.CharacterEllipsis;
        fieldBox.Child = qText; fieldBox.CornerRadius = new CornerRadius(9); fieldBox.Padding = new Thickness(11, 8, 11, 8); fieldBox.Margin = new Thickness(10, 10, 10, 4);
        status.FontSize = 11.5; status.VerticalAlignment = VerticalAlignment.Center; status.TextTrimming = TextTrimming.CharacterEllipsis; status.Text = IdlePlain;
        gear.Text = "⚙"; gear.FontFamily = new FontFamily("Segoe UI Symbol"); gear.FontSize = 15; gear.Cursor = Cursors.Hand; gear.Margin = new Thickness(6, 0, 4, 0); gear.VerticalAlignment = VerticalAlignment.Center; gear.Background = Brushes.Transparent; gear.ToolTip = "Settings";
        gear.MouseLeftButtonUp += (_, _) => Program.OpenSettings();
        heart.Text = "♥"; heart.FontFamily = new FontFamily("Segoe UI Symbol"); heart.FontSize = 14; heart.Cursor = Cursors.Hand; heart.Margin = new Thickness(6, 0, 2, 0); heart.VerticalAlignment = VerticalAlignment.Center;
        heart.Background = Brushes.Transparent; heart.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5E, 0x7E)); heart.ToolTip = "Support this app";
        heart.Visibility = Program.B.kofiUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed; heart.MouseLeftButtonUp += (_, _) => Program.OpenUrl(Program.B.kofiUrl);
        var fg = new Grid(); fg.ColumnDefinitions.Add(new ColumnDefinition()); for (int i = 0; i < 3; i++) fg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(heart, 1); Grid.SetColumn(gear, 2); Grid.SetColumn(grip, 3); fg.Children.Add(status); fg.Children.Add(heart); fg.Children.Add(gear); fg.Children.Add(grip);
        footer.Child = fg; footer.Padding = new Thickness(12, 4, 2, 2); footer.BorderThickness = new Thickness(0, 1, 0, 0);

        var root = new Grid(); foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) root.RowDefinitions.Add(new RowDefinition { Height = h });
        Grid.SetRow(fieldBox, 0); Grid.SetRow(tabs, 1); Grid.SetRow(grid, 2); Grid.SetRow(footer, 3);
        root.Children.Add(fieldBox); root.Children.Add(tabs); root.Children.Add(grid); root.Children.Add(footer);
        gloss.VerticalAlignment = VerticalAlignment.Top; gloss.IsHitTestVisible = false;
        var layer = new Grid(); layer.Children.Add(gloss); layer.Children.Add(root);
        shell.Child = layer; shell.BorderThickness = new Thickness(1); Content = shell;

        grid.Picked += c => OnPick(c); grid.VariantPicked += c => OnPick(c, true); grid.Favorite += ToggleFav; grid.Hovered += n => status.Text = n; grid.MouseLeave += (_, _) => status.Text = Idle;
        grid.SectionChanged += n => tabs.SetActive(n);
        tabs.Clicked += n => { if (query.Length > 0) { query = ""; Rebuild(); } grid.JumpTo(n); };
        enterT.Tick += (_, _) => { enterT.Stop(); if (enterHeld) { enterFired = true; grid.OpenVarForCurrent(); enterSwallow = grid.VarOpen; } };   // the release that ends this hold must not choose anything
        grip.MouseLeftButtonDown += (_, e) => { resizing = true; grip.CaptureMouse(); N.GetCursorPos(out rp0); rw0 = Width; rh0 = Height; e.Handled = true; };
        grip.MouseMove += (_, _) =>
        {
            if (!resizing) return; N.GetCursorPos(out var c); double sc = Scale(), wa = SystemParameters.WorkArea.Width, ha = SystemParameters.WorkArea.Height;
            Width = Math.Clamp(rw0 + (c.X - rp0.X) / sc, MinWidth, wa); Height = Math.Clamp(rh0 + (c.Y - rp0.Y) / sc, MinHeight, ha);
        };
        grip.MouseLeftButtonUp += (_, _) => { if (!resizing) return; resizing = false; grip.ReleaseMouseCapture(); s.w = Width; s.h = Height; s.Save(); };

        hwnd = new WindowInteropHelper(this).EnsureHandle();
        N.SetWindowLong(hwnd, -20, N.GetWindowLong(hwnd, -20) | 0x08000000 | 0x80 | 0x8);   // NOACTIVATE | TOOLWINDOW | TOPMOST
        var src = HwndSource.FromHwnd(hwnd); src.AddHook(WndProc); if (!layered) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        SizeChanged += (_, _) => { UpdateRegion(); gloss.Height = ActualHeight * 0.42; };
        Img.Changed += OnImg;

        ApplyAll(); Reload(d);
        kbProc = OnKey; msProc = OnMouse; kbHook = N.SetWindowsHookEx(13, kbProc, N.GetModuleHandle(null), 0);
        TrySetHotkey(s.hotkeyMods, s.hotkeyKey, out _);
    }
    void OnImg() { grid.InvalidateVisual(); tabs.InvalidateVisual(); }
    double Scale() => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
    public double ScaleSafe() => Scale();
    IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x21) { handled = true; return (IntPtr)3; }   // never activate
        if (msg == 0x0312 && w.ToInt32() == Hotkey.Id) { if (!HotkeyRecorder.Active) Post(Toggle); return IntPtr.Zero; }   // WM_HOTKEY
        return IntPtr.Zero;
    }

    public void Shutdown()
    {
        Img.Changed -= OnImg;
        if (kbHook != IntPtr.Zero) N.UnhookWindowsHookEx(kbHook); if (msHook != IntPtr.Zero) N.UnhookWindowsHookEx(msHook);
        if (hotRegistered) N.UnregisterHotKey(hwnd, Hotkey.Id);
        kbHook = msHook = IntPtr.Zero; Close();
    }

    // ── theme / layout ──
    public void ApplyAll()
    {
        status.Text = Idle;
        Img.Configure(s.pack, (int)Math.Round(s.emojiSize * Scale())); grid.Configure(s.emojiSize, s.spacing, s.variantPicker, s.variantDot && s.variantPicker, s.skinTone, s.rememberTone);
        ApplyTheme(); UpdateRegion(); Rebuild();
    }
    public void ResetSize() { s.w = Settings.DefW; s.h = Settings.DefH; Width = s.w; Height = s.h; s.Save(); }
    static Brush Br(Color c) => new SolidColorBrush(c);
    void ApplyTheme()
    {
        var t = Themes.Get(s.theme); var k = Themes.Kind(t, s.engine);
        byte a = k switch { Glass.Acrylic => t.A, Glass.Blur => t.A, Glass.Fake => (byte)Math.Min(255, t.A + 0x78), _ => (byte)255 };
        fgB = Br(t.Fg); dimB = Br(t.Dim);
        shell.Background = new LinearGradientBrush(Color.FromArgb(a, t.Top.R, t.Top.G, t.Top.B), Color.FromArgb(a, t.Bot.R, t.Bot.G, t.Bot.B), t.Angle);
        shell.BorderBrush = Br(t.Edge); shell.CornerRadius = new CornerRadius(s.corner);
        gloss.Visibility = t.Gloss ? Visibility.Visible : Visibility.Collapsed;
        gloss.Background = new LinearGradientBrush(Color.FromArgb(t.Light ? (byte)0x80 : (byte)0x38, 255, 255, 255), Color.FromArgb(0x08, 255, 255, 255), 90);
        gloss.CornerRadius = new CornerRadius(Math.Max(0, s.corner - 1), Math.Max(0, s.corner - 1), 40, 40);
        fieldBox.Background = Br(t.Field); caretRun.Foreground = Br(t.Accent);
        status.Foreground = dimB; gear.Foreground = dimB; grip.B = dimB; grip.InvalidateVisual(); footer.BorderBrush = Br(t.Edge);
        grid.SetTheme(t); tabs.SetTheme(t); UpdateQueryText();
        if (!Layered)
        {
            if (k == Glass.Acrylic) { var b = t.Bot; uint al = t.Light ? 0xCCu : 0xB0u; N.SetAccent(hwnd, 4, (al << 24) | ((uint)b.B << 16) | ((uint)b.G << 8) | b.R); }
            else if (k == Glass.Blur) N.SetAccent(hwnd, 3, 0); else N.SetAccent(hwnd, 0, 0);
        }
    }
    void UpdateRegion()
    {
        if (Layered || hwnd == IntPtr.Zero) return; double sc = Scale();
        if (s.corner <= 0) { N.SetWindowRgn(hwnd, IntPtr.Zero, true); return; }
        int w = (int)Math.Round(ActualWidth * sc), h = (int)Math.Round(ActualHeight * sc), d = (int)(s.corner * 2 * sc); if (w <= 0 || h <= 0) return;
        N.SetWindowRgn(hwnd, N.CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d), true);
    }

    // ── hooks ──
    static bool Down(int vk) => (N.GetAsyncKeyState(vk) & 0x8000) != 0;
    void SyncMouseHook()
    {
        bool need = IsVisible || Hotkey.IsMouse(hotKey);
        if (need) { if (msHook == IntPtr.Zero) msHook = N.SetWindowsHookEx(14, msProc, N.GetModuleHandle(null), 0); }
        else if (msHook != IntPtr.Zero) { N.UnhookWindowsHookEx(msHook); msHook = IntPtr.Zero; }
    }
    public int ActiveHotkeyMods => hotMods; public int ActiveHotkeyKey => hotKey;
    public bool TrySetHotkey(int mods, int key, out string error)
    {
        error = "";
        if (!Hotkey.IsValid(mods, key)) { error = "That shortcut is not supported. Use at least one modifier with a letter, number or punctuation key, a function key, or a mouse button."; return false; }
        int oldM = hotMods, oldK = hotKey; bool oldReg = hotRegistered, oldHook = hotViaHook;
        if (hotRegistered) { N.UnregisterHotKey(hwnd, Hotkey.Id); hotRegistered = false; }
        hotViaHook = false; hotMods = mods; hotKey = key;
        if (Hotkey.IsMouse(key)) { SyncMouseHook(); return true; }
        if (N.RegisterHotKey(hwnd, Hotkey.Id, (uint)(mods | 0x4000), (uint)key)) { hotRegistered = true; SyncMouseHook(); return true; }
        int code = Marshal.GetLastWin32Error();
        // Win + . is the historical default and Windows may reserve it; the existing low-level hook handles it reliably.
        if (mods == 8 && key == 0xBE) { hotViaHook = true; SyncMouseHook(); return true; }
        hotMods = oldM; hotKey = oldK; hotRegistered = false; hotViaHook = false;
        if (oldReg && !Hotkey.IsMouse(oldK)) hotRegistered = N.RegisterHotKey(hwnd, Hotkey.Id, (uint)(oldM | 0x4000), (uint)oldK);
        if (!hotRegistered && oldHook) hotViaHook = true;
        SyncMouseHook();
        error = code == 1409 ? "That shortcut is already in use by Windows or another app. Try a different combination." : "Windows could not register that shortcut (error " + code + "). Try a different combination.";
        return false;
    }
    void Post(Action a) => Dispatcher.BeginInvoke(a);
    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<N.KBD>(l); int m = (int)w;
            if ((k.flags & 0x10) == 0)   // ignore injected events (our own)
            {
                bool down = m == 0x100 || m == 0x104, up = m == 0x101 || m == 0x105;
                if (up)
                {
                    if (k.vk == 0x0D && enterHeld)   // Enter released: short press inserts the base emoji, long press already opened the variants
                    {
                        enterHeld = false; enterSwallow = false; enterT.Stop(); bool fired = enterFired; enterFired = false; var em = enterEmo; eaten.Remove(k.vk);
                        if (!fired && em != null) { var c = em.c; Post(() => OnPick(c)); }
                        return (IntPtr)1;
                    }
                    if (eaten.Remove(k.vk)) return (IntPtr)1;
                }
                if (down)
                {
                    if (hotViaHook && !HotkeyRecorder.Active && !preview && (int)k.vk == hotKey && Hotkey.CurrentMods(out int hm) && hm == hotMods)
                    {
                        if (hotMods == 8 && k.vk == 0xBE) N.SendInput(2, new[] { N.Key(0xE8, 0, 0), N.Key(0xE8, 0, 2) }, Marshal.SizeOf<N.INPUT>());   // stops Start menu opening for Win + .
                        if (eaten.Add(k.vk)) Post(Toggle);
                        return (IntPtr)1;
                    }
                    if (IsVisible && !preview && Capture(k)) { eaten.Add(k.vk); return (IntPtr)1; }
                }
            }
        }
        return N.CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    bool Capture(N.KBD k)   // type-to-search + keyboard navigation without ever taking focus
    {
        bool win = Down(0x5B) || Down(0x5C), ctrl = Down(0x11), alt = Down(0x12);
        if (win || ctrl != alt) return false;   // Ctrl-only / Alt-only shortcuts pass through; Ctrl+Alt = AltGr is allowed
        switch (k.vk)
        {
            case 0x1B: Post(Back); return true;
            case 0x0D:
                {
                    if (tabFocus) { Post(() => LeaveTabs(true)); return true; }
                    if (grid.VarOpen) { if (enterSwallow) return true; var vc = grid.VarCurrent; if (vc == null) return true; Post(() => OnPick(vc, true)); return true; }   // guard ignores auto-repeat from the opening hold; fresh presses select/spam variants
                    var e = grid.Current; if (e == null) return query.Length > 0;
                    if (s.variantPicker && e.a.Count > 0) { if (!enterHeld) { enterHeld = true; enterFired = false; enterEmo = e; enterT.Start(); } return true; }
                    var c = e.c; Post(() => OnPick(c)); return true;
                }
            case 0x08: if (query.Length == 0) return false; SetQuery(query[..^1]); return true;
            case 0x25: Post(() => Arrow(-1, 0)); return true;
            case 0x27: Post(() => Arrow(1, 0)); return true;
            case 0x26: Post(() => Arrow(0, -1)); return true;
            case 0x28: Post(() => Arrow(0, 1)); return true;
            case 0x21: Post(() => grid.Page(-1)); return true;
            case 0x22: Post(() => grid.Page(1)); return true;
            case 0x2D: Post(ToggleFavCurrent); return true;   // Insert = favorite / unfavorite the highlighted emoji
        }
        var str = Translate(k); if (string.IsNullOrEmpty(str)) return false;
        foreach (char ch in str) if (char.IsControl(ch)) return false;
        SetQuery(query + str); return true;
    }
    static string? Translate(N.KBD k)
    {
        var st = new byte[256];
        if (Down(0x10)) st[0x10] = 0x80; if (Down(0x11)) st[0x11] = 0x80; if (Down(0x12)) st[0x12] = 0x80; if ((N.GetKeyState(0x14) & 1) != 0) st[0x14] = 1;
        uint tid = N.GetWindowThreadProcessId(N.GetForegroundWindow(), out _); var sb = new StringBuilder(8);
        int n = N.ToUnicodeEx(k.vk, k.scan, st, sb, sb.Capacity, 4, N.GetKeyboardLayout(tid));   // flag 4: don't disturb dead-key state
        return n > 0 ? sb.ToString(0, n) : null;
    }
    IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && !preview && !HotkeyRecorder.Active)
        {
            int m = (int)w; var ms = Marshal.PtrToStructure<N.MSL>(l);
            if (Hotkey.IsMouse(hotKey) && (m == 0x207 || m == 0x20B) && (ms.flags & 1) == 0)
            {
                int got = m == 0x207 ? -3 : (((ms.data >> 16) & 0xFFFF) == 1 ? -4 : (((ms.data >> 16) & 0xFFFF) == 2 ? -5 : 0));
                Hotkey.CurrentMods(out int mm);
                if (got == hotKey && mm == hotMods) { Post(Toggle); return (IntPtr)1; }
            }
            if (m == 0x201 || m == 0x204 || m == 0x207 || m == 0x20B)
            {
                N.GetWindowRect(hwnd, out var r);
                if (ms.pt.X < r.l || ms.pt.X >= r.r || ms.pt.Y < r.t || ms.pt.Y >= r.b) Post(HidePopup);   // click outside closes
            }
        }
        return N.CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    // ── keyboard navigation helpers ──
    void Arrow(int dx, int dy)
    {
        if (grid.VarOpen) { grid.VarMove(dx, dy); return; }
        if (tabFocus) { if (dx != 0) TabMove(dx); else if (dy > 0) LeaveTabs(true); return; }
        if (!grid.Move(dx, dy) && dy < 0) EnterTabs();   // Up from the first row = jump to the category bar
    }
    void Back() { if (grid.VarOpen) grid.CloseVariants(); else if (tabFocus) LeaveTabs(false); else HidePopup(); }   // Esc goes back one step
    void EnterTabs() { if (tabs.Count == 0) return; tabFocus = true; tabIdx = Math.Max(0, tabs.ActiveIndex); tabs.SetKb(tabIdx); status.Text = tabs.NameAt(tabIdx); }
    void TabMove(int d)
    {
        tabIdx = Math.Clamp(tabIdx + d, 0, tabs.Count - 1); tabs.SetKb(tabIdx); var n = tabs.NameAt(tabIdx);
        if (query.Length > 0) { query = ""; Rebuild(); }
        grid.JumpTo(n); status.Text = n;
    }
    void LeaveTabs(bool intoGrid) { if (!tabFocus) return; tabFocus = false; var n = tabs.NameAt(tabIdx); tabs.SetKb(-1); if (intoGrid) grid.SelectFirstOfSection(n); status.Text = Idle; }
    void ToggleFavCurrent() { var c = grid.VarOpen ? grid.VarCurrent : grid.Current?.c; if (c != null) ToggleFav(c); }
    void ToggleFav(string c) { c = BaseOf(c); bool add = favs.Toggle(c); status.Text = add ? "★ Added to favorites (shows in the Favorites tab next time you open)" : "Removed from favorites"; grid.InvalidateVisual(); }
    void ResetModes() { tabFocus = false; tabs.SetKb(-1); enterHeld = false; enterFired = false; enterSwallow = false; enterT.Stop(); grid.CloseVariants(); }

    // ── show / hide ──
    public void Toggle()
    {
        if (preview) { preview = false; ResetModes(); if (IsVisible) Hide(); ShowNear(); return; }   // the real picker wins over Settings preview
        if (IsVisible) HidePopup(); else ShowNear();
    }

    (int x, int top, int bottom) Anchor()
    {
        if (s.anchor == "caret" && !Hotkey.IsMouse(hotKey) && target != IntPtr.Zero)   // mouse shortcuts always open at the pointer
        {
            uint tid = N.GetWindowThreadProcessId(target, out _); var gi = new N.GTI { cb = Marshal.SizeOf<N.GTI>() };
            if (N.GetGUIThreadInfo(tid, ref gi))
            {
                if (gi.caret != IntPtr.Zero)
                {
                    var a = new N.POINT { X = gi.rc.l, Y = gi.rc.t }; var b = new N.POINT { X = gi.rc.l, Y = gi.rc.b };
                    if (N.ClientToScreen(gi.caret, ref a) && N.ClientToScreen(gi.caret, ref b)) return (a.X, a.Y, b.Y);
                }
                if (s.caretMsaa) { var m = MsaaCaret(gi.focus != IntPtr.Zero ? gi.focus : target); if (m != null) return m.Value; }
            }
        }
        N.GetCursorPos(out var p); return (p.X, p.Y, p.Y + 18);
    }
    static (int, int, int)? MsaaCaret(IntPtr h)   // browsers / Electron: wakes their accessibility tree
    {
        try
        {
            var t = Task.Run<(int, int, int)?>(() =>
            {
                var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
                if (N.AccessibleObjectFromWindow(h, 0xFFFFFFF8, ref iid, out var o) != 0 || o is not IAccessible acc) return null;
                acc.accLocation(out int l, out int tp, out int wd, out int ht, 0);
                if (l == 0 && tp == 0 && wd == 0 && ht == 0) return null; return (l, tp, tp + ht);
            });
            return t.Wait(250) ? t.Result : null;
        }
        catch { return null; }
    }

    void ShowNear()
    {
        target = N.GetForegroundWindow(); if (target == hwnd) target = IntPtr.Zero;
        var (ax, top, bottom) = Anchor();
        ResetModes(); query = ""; Rebuild();
        double sc = Scale(); int w = (int)(Width * sc), h = (int)(Height * sc);
        var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(ax, top)).WorkingArea;
        int x = Math.Max(wa.Left, Math.Min(ax, wa.Right - w)), y = bottom + 6; if (y + h > wa.Bottom) y = Math.Max(wa.Top, top - h - 6);
        preview = false; Left = x / sc; Top = y / sc; Show();
        N.SetWindowPos(hwnd, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        SyncMouseHook();
        UpdateRegion();
    }
    public void ShowPreview(int xPx, int yPx)   // used by the settings window: no key capture, no click-away close
    {
        preview = true; ResetModes(); query = ""; Rebuild(); double sc = Scale(); Left = xPx / sc; Top = yPx / sc;
        if (!IsVisible) Show(); N.SetWindowPos(hwnd, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); UpdateRegion();
    }
    public void EndPreview() { if (preview) { preview = false; ResetModes(); Hide(); } }
    public void HidePopup()
    {
        if (!IsVisible) return;
        ResetModes(); preview = false;
        Hide(); SyncMouseHook(); Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Trim));
    }
    public static void Trim() { GC.Collect(); N.EmptyWorkingSet(N.GetCurrentProcess()); }

    // ── inserting ──
    string ResolveChoice(Emo e)
    {
        if (e.Base.Length > 0 && byChar.TryGetValue(e.Base, out var canonical)) e = canonical;
        string? remembered = s.rememberTone ? ToneMemory.Get(e.c) : null;
        return Store.EffectiveVariant(e, s.skinTone, remembered);
    }
    void OnPick(string c, bool explicitVariants = false)
    {
        string baseKey = BaseOf(c), toInsert = c;
        Emo? baseEmo = byChar.TryGetValue(baseKey, out var be) ? be : null;
        bool isVariantCode = baseKey != c;   // c itself is a toned / special variant
        if (explicitVariants || isVariantCode)
        {
            // Popup choice (including the standard version at index 0) or a legacy toned entry: remember it against the base emoji.
            if (baseEmo != null && s.rememberTone) ToneMemory.Set(baseKey, c);
        }
        else if (baseEmo != null && baseEmo.a.Count > 0)
        {
            toInsert = ResolveChoice(baseEmo);   // ordinary pick: global default tone wins, otherwise remembered, otherwise standard
        }
        if (byChar.TryGetValue(toInsert, out var target) && target.Base.Length > 0) status.Text = target.n;   // show the tone that was actually inserted
        if (s.mode == "clipboard") PasteViaClipboard(toInsert); else N.SendUnicode(toInsert);
        rec.Add(baseKey);   // favorites, recents and search always stay keyed by the original emoji, never by the toned character
        if (s.rememberTone) grid.InvalidateVisual();   // a freshly remembered tone may now be the preferred grid artwork (Standard default only)
        if (s.closeAfter) { HidePopup(); return; }
        if (query.Length > 0 && !s.keepSearch) { query = ""; Rebuild(); }   // keepSearch: query + highlight stay so Enter can be spammed
        // Home view: keep rows, scroll offset and highlight untouched so Enter/click can be spammed or nearby emojis picked.
        // Recents counts update silently; their new ranking is shown the next time the picker opens.
    }
    void PasteViaClipboard(string c)
    {
        System.Windows.IDataObject? old = null;
        try { var o = Clipboard.GetDataObject(); if (o != null) { var copy = new DataObject(); foreach (var f in o.GetFormats(false)) { try { copy.SetData(f, o.GetData(f, false)); } catch { } } old = copy; } } catch { }
        try { Clipboard.SetText(c); } catch { return; }
        N.CtrlV();
        _ = Task.Delay(300).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { try { if (old != null) Clipboard.SetDataObject(old, true); } catch { } })));
    }

    // ── data / UI ──
    public void Reload(Db d)
    {
        db = d; view.Clear(); extraCats.Clear(); flat.Clear(); byChar.Clear();
        foreach (var c in d.categories)
        {
            if (c.emoji.Count == 0) continue;
            foreach (var e in c.emoji)
            {
                e.Hay = (e.n + " " + e.k).ToLowerInvariant(); e.Lx = ""; flat.Add(e); byChar[e.c] = e;
                foreach (var v in e.a) byChar[v] = new Emo { c = v, n = e.n + " (" + Store.Tone(v) + ")", Base = e.c };
            }
            view.Add(c);
        }
        foreach (var g in Extras.All)
        {
            if (!s.extras.Contains(g.Id)) continue; var c = Extras.Build(g); extraCats.Add(c);
            foreach (var e in c.emoji) { e.Hay = (e.n + " " + g.Name).ToLowerInvariant(); flat.Add(e); byChar[e.c] = e; }
        }
        foreach (var code in s.langs)   // extra search languages: CLDR keywords appended to each emoji
        {
            var m = Langs.Load(code); if (m == null) continue;
            foreach (var e in flat) if (e.T == 0 && m.TryGetValue(Langs.Strip(e.c), out var kw)) e.Lx += " " + kw;
        }
        // v5.0 stored the toned character that was inserted in recents/favorites. Fold those legacy entries back into
        // their original emoji (keeping order, pinned state and combined usage counts) before building any views.
        rec.Normalize(BaseOf);
        if (favs.Normalize(BaseOf)) { grid.Favs = favs.Set; grid.Pinned = favs.PinnedSet; }
        var tl = new List<(string, string, bool)> { ("⭐", "Favorites", false), ("🕒", "Recently Used", false) };
        foreach (var c in view) tl.Add((c.icon.Length > 0 ? c.icon : c.emoji[0].c, c.name, false));
        foreach (var c in extraCats) tl.Add((c.icon, c.name, true));
        tabs.Set(tl); Rebuild();
    }
    public string DisplayName(string c) => byChar.TryGetValue(c, out var e) ? e.n : c;
    public string BaseOf(string c) => byChar.TryGetValue(c, out var e) && e.Base.Length > 0 ? e.Base : c;
    public void RefreshLibrary() { grid.Favs = favs.Set; grid.Pinned = favs.PinnedSet; Rebuild(); }   // favorites / recents were edited from Settings
    void SetQuery(string q) { query = q; if (tabFocus) { tabFocus = false; tabs.SetKb(-1); } Post(() => Rebuild()); }   // called from the key hook: keep it fast
    void UpdateQueryText()
    {
        if (query.Length == 0) { qRun.Text = "Type to search…"; qRun.Foreground = dimB; } else { qRun.Text = query; qRun.Foreground = fgB; }
        caretRun.Text = "▏";
    }
    void Rebuild()
    {
        UpdateQueryText(); string q = query.Trim().ToLowerInvariant(); grid.Clear();
        if (q.Length == 0)
        {
            var fv = favs.Items.Where(x => byChar.ContainsKey(x.c)).Select(x => byChar[x.c]).ToList();
            if (fv.Count > 0) grid.Add("Favorites", fv); else grid.AddNote("Favorites", "Right-click an emoji (or press Insert) to add it here");
            var r = rec.Ranked().Where(byChar.ContainsKey).Select(c => byChar[c]).ToList();
            if (r.Count > 0) grid.Add("Recently Used", r);
            foreach (var c in view) grid.Add(c.name, c.emoji);
            foreach (var c in extraCats) grid.Add(c.name, c.emoji);
        }
        else { var res = Search(q); grid.Add(res.Count > 0 ? "Results" : "No results", res); }
        grid.Done();
        if (q.Length > 0) grid.SelectFirst(); else grid.ClearSel();
    }
    List<Emo> Search(string q)
    {
        var toks = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); var res = new List<(int s, Emo e)>();
        foreach (var e in flat)
        {
            int tot = 0;
            foreach (var t in toks)
            {
                int sc = Score(t, e.Hay);
                if (e.Lx.Length > 0) { int ls = ScoreSub(t, e.Lx) - 15; if (ls > sc) sc = ls; }   // other languages: substring only, never fuzzy
                if (sc <= 0) { tot = 0; break; } tot += sc;
            }
            if (tot > 0) res.Add((tot - e.n.Length, e));
        }
        return res.OrderByDescending(r => r.s).Take(200).Select(r => r.e).ToList();
    }
    static int ScoreSub(string t, string h) { int i = h.IndexOf(t, StringComparison.Ordinal); return i < 0 ? 0 : Math.Max(1, 1000 - Math.Min(i, 600) - (i == 0 || h[i - 1] == ' ' ? 0 : 200)); }
    static int Score(string t, string h)
    {
        int sub = ScoreSub(t, h); if (sub > 0) return sub;
        if (t.Length < 3) return 0;
        int qi = 0, gaps = 0, last = -1;
        for (int j = 0; j < h.Length && qi < t.Length; j++) if (h[j] == t[qi]) { if (last >= 0) gaps += j - last - 1; last = j; qi++; }
        return qi == t.Length ? Math.Max(1, 300 - gaps * 8) : 0;
    }
}

// ───────────────────────── Settings window ─────────────────────────
sealed class SettingsWin : Window
{
    // ── Developer switch ──────────────────────────────────────────────────────
    // Set to true to show the Layout & Glass "Labs" tuning tab again. Release build: false.
    public const bool EnableLabs = false;
    // ──────────────────────────────────────────────────────────────────────────
    readonly Settings s; readonly bool glass; GlassTabStrip? glassTabs; System.Windows.Controls.Primitives.Popup? colorPopup;
    bool loading = true, editorActive, editorLoading, previewBeforeEditor, previewWanted;
    readonly CheckBox prev = new() { Content = "Live preview next to this window" };
    readonly ComboBox themeBox = new(), engineBox; readonly TabControl tabs = new(); readonly TabItem editorTab = new() { Header = "Theme Editor" };
    readonly ComboBox edBase = new(), edKind = new(); readonly TextBox edName = new(), edTop = new(), edBottom = new(), edFg = new(), edAccent = new();
    readonly Border edTopSw = new(), edBottomSw = new(), edFgSw = new(), edAccentSw = new();
    readonly Slider edAlpha = new() { Minimum = 0, Maximum = 255, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
    readonly Slider edAngle = new() { Minimum = 0, Maximum = 360, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock edAlphaVal = new() { Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, edAngleVal = new() { Width = 46, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, edStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontStyle = FontStyles.Italic };
    readonly CheckBox edLight = new() { Content = "Light surfaces (use a dark text colour for contrast)", Margin = new Thickness(0, 4, 0, 4) }, edGloss = new() { Content = "Glossy highlight across the top", Margin = new Thickness(0, 4, 0, 4) };
    Theme? edTheme; string edSource = "", themeBeforeEditor = "", engineBeforeEditor = ""; Color edTopC, edBottomC, edFgC, edAccentC;
    readonly StackPanel favPanel = new(), recentPanel = new(); readonly TextBlock libStatus = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 4, 0, 0) };
    static readonly string[] KindKeys = { "Acrylic", "Blur", "Fake", "Solid" };
    static readonly string[] KindNames = { "Acrylic · frosted real blur", "Aero · classic Windows blur", "Layered glass · smooth rounded corners", "Solid · opaque" };

    public SettingsWin(Settings st)
    {
        s = st; glass = st.settingsStyle == "glass"; Title = "Emoji Picker v" + Program.AppVersion + " — Settings"; double wa = SystemParameters.WorkArea.Height, ww = SystemParameters.WorkArea.Width;
        Icon = UiAssets.WindowIcon;
        if (glass)
        {
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = false; Background = Brushes.Transparent;
            Width = Math.Min(Math.Clamp(s.glassWidth, 760, 1240), ww * 0.94); Height = Math.Min(Math.Clamp(s.glassHeight, 540, 920), wa * 0.92);
            WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = UiFonts.Display; FontSize = 13; UseLayoutRounding = true; SnapsToDevicePixels = true;
            var implicitText = new Style(typeof(TextBlock));
            implicitText.Setters.Add(new Setter(TextBlock.ForegroundProperty, GlassUi.Text));
            implicitText.Setters.Add(new Setter(TextBlock.FontFamilyProperty, UiFonts.Display));
            Resources.Add(typeof(TextBlock), implicitText);
            var implicitScroll = new Style(typeof(System.Windows.Controls.Primitives.ScrollBar));
            implicitScroll.Setters.Add(new Setter(Control.TemplateProperty, GlassUi.ScrollBarTemplate));
            implicitScroll.Setters.Add(new Setter(FrameworkElement.WidthProperty, 13.0));
            implicitScroll.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), implicitScroll);
        }
        else
        {
            Width = Math.Min(Math.Clamp(s.labWidth, 460, 960), ww * 0.94); Height = Math.Min(Math.Clamp(s.labHeight, 520, 1050), wa * 0.92); ResizeMode = ResizeMode.NoResize;   // fixed: never grows when switching tabs; tall but clamped to the monitor work area
            WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI");
        }
        var root = new Grid(); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void StyleCheck(CheckBox cb) { if (!glass) return; cb.Template = GlassUi.CheckBoxTemplate; cb.Foreground = GlassUi.Text; cb.FontFamily = UiFonts.Display; cb.FontSize = 12.5; cb.Background = Brushes.Transparent; }
        void StyleSlider(Slider sl) { if (!glass) return; sl.Template = GlassUi.SliderTemplate; sl.IsMoveToPointEnabled = true; sl.MinHeight = 24; }
        void StyleCombo(ComboBox cb) { if (!glass) return; cb.Template = GlassUi.ComboBoxTemplate; cb.Foreground = GlassUi.Text; cb.Background = Brushes.Transparent; cb.BorderThickness = new Thickness(0); cb.FontFamily = UiFonts.Display; cb.FontSize = 12.5; cb.MinHeight = 30; cb.ItemContainerStyle = GlassUi.ComboItemStyle; cb.Padding = new Thickness(0); }
        void StyleInput(TextBox box) { if (!glass) return; box.Template = GlassUi.TextBoxTemplate; box.Background = Brushes.Transparent; box.BorderBrush = GlassUi.FieldEdge; box.Foreground = GlassUi.Text; box.CaretBrush = Brushes.White; box.SelectionBrush = GlassUi.Accent; box.FontFamily = UiFonts.Display; box.FontSize = 12.5; box.BorderThickness = new Thickness(1); box.Padding = new Thickness(0); }

        void Row(StackPanel stack, string label, UIElement c)
        {
            var g = new Grid { Margin = new Thickness(0, glass ? 3 : 4, 0, glass ? 3 : 4) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(glass ? 128 : 150) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(c, 1); g.Children.Add(t); g.Children.Add(c); stack.Children.Add(g);
        }
        void Head(StackPanel stack, string t)
        {
            if (glass) stack.Children.Add(new PearlText(t, 19, s, false, true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6.5, -6, -6.5, -9) });
            else stack.Children.Add(new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Margin = new Thickness(0, 10, 0, 2) });
        }
        void Note(StackPanel stack, string text) => stack.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = glass ? 0.82 : 0.68, Margin = new Thickness(0, 0, 0, 2), FontSize = 12 });
        StackPanel Group() => new();
        TabItem AddTab(string header, UIElement content)
        {
            var ti = new TabItem { Header = header, Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } };
            tabs.Items.Add(ti); return ti;
        }
        ComboBox Combo(string[] names, string[] keys, string cur, Action<string> set)
        {
            var cb = new ComboBox(); foreach (var n in names) cb.Items.Add(n); cb.SelectedIndex = Math.Max(0, Array.IndexOf(keys, cur));
            cb.SelectionChanged += (_, _) => { if (loading || cb.SelectedIndex < 0) return; set(keys[cb.SelectedIndex]); Changed(false); }; StyleCombo(cb); return cb;
        }
        UIElement Slide(double min, double max, double val, Action<int> set, string unit)
        {
            var sl = new Slider { Minimum = min, Maximum = max, Value = val, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
            var lb = new TextBlock { Width = 62, TextAlignment = TextAlignment.Right, Text = (int)val + unit, VerticalAlignment = VerticalAlignment.Center };
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(lb, 1); g.Children.Add(sl); g.Children.Add(lb);
            sl.ValueChanged += (_, _) => { lb.Text = (int)sl.Value + unit; if (loading) return; set((int)sl.Value); Changed(false); }; StyleSlider(sl); return g;
        }
        CheckBox Chk(string text, bool cur, Action<bool> set, bool reload = false)
        {
            var cb = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = cur, Margin = new Thickness(0, glass ? 2 : 3, 0, glass ? 2 : 3) };
            System.Windows.Automation.AutomationProperties.SetName(cb, text);
            cb.Click += (_, _) => { if (loading) return; set(cb.IsChecked == true); Changed(reload); }; StyleCheck(cb); return cb;
        }
        Button Btn(string text, Action a)
        {
            if (glass) return new GlassButton(text, a) { Margin = new Thickness(0, 0, 6, 3) };
            var b = new Button { Content = text, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 7, 0) }; b.Click += (_, _) => a(); return b;
        }
        UIElement Exp(string header, StackPanel content, bool expanded = false)
        {
            if (glass) { var sec = new StackPanel(); sec.Children.Add(new PearlText(header, 19, s, false, true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6.5, -6, -6.5, -9) }); sec.Children.Add(content); return sec; }
            return new Expander { Header = header, Content = content, IsExpanded = expanded, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(0) };
        }
        Border GlassCard(UIElement content)
        {
            // Same dark-veil card recipe as the onboarding step cards: dark blue tint whose alpha follows Milk opacity,
            // no bright rim, a soft drop shadow, and only 7px corners. Darkness alone separates the categories.
            byte ta = (byte)Math.Clamp(48 + s.obMilk * 70, 0, 110), tb = (byte)Math.Clamp(28 + s.obMilk * 45, 0, 80); Color tc = Color.FromRgb(9, 16, 34);
            return new Border
            {
                Child = content, Padding = new Thickness(16, 10, 16, 14), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(0), BorderBrush = Brushes.Transparent,
                Background = new LinearGradientBrush(Color.FromArgb(ta, tc.R, tc.G, tc.B), Color.FromArgb(tb, tc.R, tc.G, tc.B), 105),
                Effect = new DropShadowEffect { Color = Color.FromRgb(0, 5, 20), BlurRadius = 38, ShadowDepth = 12, Direction = 270, Opacity = 0.18 + s.obShadow * 0.44 }, Margin = new Thickness(0, 0, 0, 10)
            };
        }
        FrameworkElement Compose(UIElement[] left, UIElement[]? right = null, bool alignLast = false)
        {
            if (!glass)
            {
                var p = new StackPanel { Margin = new Thickness(18, 9, 18, 14) }; foreach (var g in left) p.Children.Add(g); if (right != null) foreach (var g in right) p.Children.Add(g); return p;
            }
            StackPanel Col(params UIElement[] groups) { var c = new StackPanel(); foreach (var g in groups) c.Children.Add(GlassCard(g)); return c; }
            // Equal-height variant: the last card in each column sits in a star row. Both columns are arranged to the
            // taller column's height, so the last card in the shorter column (its backdrop) stretches to the same bottom line.
            Grid AlignedCol(params UIElement[] groups)
            {
                var c = new Grid();
                for (int i = 0; i < groups.Length; i++)
                {
                    c.RowDefinitions.Add(new RowDefinition { Height = i == groups.Length - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                    var card = GlassCard(groups[i]); if (i == groups.Length - 1) card.VerticalAlignment = VerticalAlignment.Stretch;
                    Grid.SetRow(card, i); c.Children.Add(card);
                }
                return c;
            }
            var grid = new Grid();
            grid.VerticalAlignment = VerticalAlignment.Top;   // keep two-column grids at their natural height (the aligned variant then stretches only to the taller column)
            if (right == null || right.Length == 0) { grid.Children.Add(Col(left)); return grid; }
            grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition());
            FrameworkElement l = alignLast ? AlignedCol(left) : Col(left); FrameworkElement r = alignLast ? AlignedCol(right) : Col(right);
            l.Margin = new Thickness(0, 0, 6, 0); r.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(l, 0); Grid.SetColumn(r, 1); grid.Children.Add(l); grid.Children.Add(r); return grid;
        }
        Grid TwoCols(IEnumerable<FrameworkElement> items)
        {
            var grid = new Grid { Margin = new Thickness(2, 0, 0, 0) }; grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition());
            int count = 0; foreach (var item in items) { int r = count / 2, c = count % 2; if (c == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(item, r); Grid.SetColumn(item, c); item.HorizontalAlignment = HorizontalAlignment.Left; grid.Children.Add(item); count++; }
            return grid;
        }

        if (glass)
        {
            StyleCombo(themeBox); StyleCombo(edBase); StyleCombo(edKind);
            StyleInput(edName); StyleInput(edTop); StyleInput(edBottom); StyleInput(edFg); StyleInput(edAccent);
            StyleSlider(edAlpha); StyleSlider(edAngle);
            StyleCheck(edLight); StyleCheck(edGloss); StyleCheck(prev);
        }

        int aboutIndex = -1; TabItem? labsTab = null;
        // ── 1. Appearance: theme, glass, emoji appearance and a compact About card ──
        var apLook = Group();
        Head(apLook, "Theme & glass");
        Row(apLook, "Settings Theme", Combo(new[] { "Glass · onboarding style", "Classic · simple menu" }, new[] { "glass", "classic" }, s.settingsStyle, v =>
        {
            if (s.settingsStyle == v) return;
            s.settingsStyle = v; s.Save();
            Dispatcher.BeginInvoke(new Action(() => { try { Close(); } catch { } Program.OpenSettings(); }));
        }));
        FillThemes(); themeBox.SelectionChanged += (_, _) => { if (loading || themeBox.SelectedItem == null) return; s.theme = (string)themeBox.SelectedItem; Changed(false); };
        Row(apLook, "Theme", themeBox);
        engineBox = Combo(new[] { "Theme default", "Real blur · Acrylic", "Real blur · Classic (Aero)", "Fake glass (smooth corners)" }, new[] { "theme", "acrylic", "blur", "fake" }, s.engine, v => s.engine = v);
        Row(apLook, "Glass engine", engineBox);
        Row(apLook, "Corner radius", Slide(0, 28, s.corner, v => s.corner = v, " px"));
        var apEmoji = Group();
        Head(apEmoji, "Emoji appearance");
        Row(apEmoji, "Emoji style", Combo(new[] { "Noto 3D (glossy)", "Noto flat", "Twemoji (Discord look)" }, new[] { "noto3d", "noto2d", "twemoji" }, s.pack, v => s.pack = v));
        Row(apEmoji, "Emoji size", Slide(20, 56, s.emojiSize, v => s.emojiSize = v, " px"));
        Row(apEmoji, "Emoji spacing", Slide(0, 20, s.spacing, v => s.spacing = v, " px"));
        Panel tb = glass ? new WrapPanel() : new StackPanel { Orientation = Orientation.Horizontal };
        tb.Margin = new Thickness(0, 5, 0, 0);
        tb.Children.Add(Btn("Reset window size", () => Program.P.ResetSize()));
        tb.Children.Add(Btn("Open themes folder", () => { var d = Path.Combine(Store.Dir, "themes"); Directory.CreateDirectory(d); Process.Start(new ProcessStartInfo(d) { UseShellExecute = true }); }));
        tb.Children.Add(Btn("Reload themes", () => { Themes.Reload(); FillThemes(); Changed(false); }));
        apEmoji.Children.Add(tb);
        Note(apEmoji, "Want your own look? The Theme Editor tab is a live studio for colours, gradients and glass.");
        var gTone = Group();
        Row(gTone, "Default skin tone", Combo(Store.ToneNames, new[] { "0", "1", "2", "3", "4", "5" }, Math.Clamp(s.skinTone, 0, 5).ToString(), v => { s.skinTone = int.Parse(v); Program.PrefetchTone(s.skinTone); }));
        Note(gTone, "The grid shows this tone straight away, including Favorites and Recently Used. It wins over remembered tones; remembered tones apply only with Standard default.");
        gTone.Children.Add(Chk("Remember per-emoji tones (used only with Standard default)", s.rememberTone, v => s.rememberTone = v));
        var toneStatus = new TextBlock { Opacity = 0.8, Margin = new Thickness(0, 1, 0, 1), TextWrapping = TextWrapping.Wrap };
        var toneRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        toneRow.Children.Add(Btn("Forget remembered tones", () => { int n = ToneMemory.Count; ToneMemory.Clear(); toneStatus.Text = n > 0 ? "Cleared. Emojis follow your default tone again." : "There are no remembered tones yet."; Program.P.ApplyAll(); }));
        gTone.Children.Add(toneRow); gTone.Children.Add(toneStatus);
        var variantPick = Chk("Enable the variant popup (long-press or hold Enter)", s.variantPicker, v => s.variantPicker = v);
        var variantDot = Chk("Show the little corner dot on emojis that have variants", s.variantDot, v => s.variantDot = v);
        var variantNote = new TextBlock { Text = "Popup off: emojis insert their standard or preferred tone directly; the corner dot is hidden.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 2), FontSize = 11.5 };
        variantDot.IsEnabled = s.variantPicker; variantNote.Visibility = s.variantPicker ? Visibility.Collapsed : Visibility.Visible;
        variantPick.Click += (_, _) => { bool on = variantPick.IsChecked == true; variantDot.IsEnabled = on; variantNote.Visibility = on ? Visibility.Collapsed : Visibility.Visible; };
        gTone.Children.Add(variantPick); gTone.Children.Add(variantDot); gTone.Children.Add(variantNote);
        var apToneSec = Exp("Skin tones & variants", gTone, true);
        var apAbout = Group();
        Head(apAbout, "About");
        var B = Program.B;
        Panel miniButtons = glass ? new WrapPanel { Margin = new Thickness(0, 6, 0, 0) } : new StackPanel { Orientation = Orientation.Horizontal };
        if (B.kofiUrl.Length > 0) miniButtons.Children.Add(Btn("♥ Support on Ko-fi", () => Program.OpenUrl(B.kofiUrl)));
        miniButtons.Children.Add(Btn("Replay welcome tour", () => Program.StartTour(false)));
        miniButtons.Children.Add(Btn("More in About →", () => { if (aboutIndex >= 0) tabs.SelectedIndex = aboutIndex; }));
        if (glass)
        {
            var mini = new StackPanel();
            var miniTop = new Grid(); miniTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); miniTop.ColumnDefinitions.Add(new ColumnDefinition());
            if (UiAssets.Orb is ImageSource miniOrbSource)
            {
                var miniOrb = new Image { Source = miniOrbSource, Width = 40, Height = 40, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Effect = new DropShadowEffect { Color = Color.FromRgb(0, 8, 26), BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.45 } };
                RenderOptions.SetBitmapScalingMode(miniOrb, BitmapScalingMode.HighQuality); miniTop.Children.Add(miniOrb);
            }
            var miniTitle = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(miniTitle, 1);
            miniTitle.Children.Add(new TextBlock { Text = B.appName + " v" + Program.AppVersion, FontWeight = FontWeights.SemiBold, FontSize = 14.5 });
            miniTitle.Children.Add(new TextBlock { Text = "Free, no ads, no tracking.", Opacity = 0.72, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0) });
            miniTop.Children.Add(miniTitle); mini.Children.Add(miniTop);
            if (B.supportText.Length > 0 && (B.kofiUrl.Length > 0 || B.githubUrl.Length > 0)) mini.Children.Add(new TextBlock { Text = B.supportText, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
            mini.Children.Add(miniButtons);
            mini.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)), Margin = new Thickness(0, 7, 0, 5) });
            mini.Children.Add(new TextBlock { Text = "Emoji art: Noto Emoji · Twemoji. Search keywords: Unicode CLDR.", Opacity = 0.6, FontSize = 10.5 });
            apAbout.Children.Add(mini);
        }
        else
        {
            var mini = new StackPanel();
            mini.Children.Add(new TextBlock { Text = B.appName + " v" + Program.AppVersion + " — free, no ads, no tracking.", FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 1) });
            if (B.supportText.Length > 0 && (B.kofiUrl.Length > 0 || B.githubUrl.Length > 0)) mini.Children.Add(new TextBlock { Text = B.supportText, TextWrapping = TextWrapping.Wrap, Opacity = 0.72, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
            mini.Children.Add(miniButtons);
            mini.Children.Add(new TextBlock { Text = "Emoji art: Noto Emoji · Twemoji. Search keywords: Unicode CLDR.", Opacity = 0.58, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
            apAbout.Children.Add(new Border { Child = mini, Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF8, 0xFC)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xE5, 0xEF)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 7, 9, 7), Margin = new Thickness(0, 1, 0, 0) });
        }
        AddTab("Appearance", Compose(new UIElement[] { apLook, apEmoji }, new UIElement[] { apToneSec, apAbout }, true));

        // ── 2. Preferences: opening, inserting, startup and extras (skin tones now live in Appearance) ──
        var gOpen = new StackPanel();
        var hotRow = new StackPanel { Orientation = glass ? Orientation.Vertical : Orientation.Horizontal };
        var hotLabel = new TextBlock { Text = Hotkey.Label(s.hotkeyMods, s.hotkeyKey), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 135, Margin = new Thickness(0, 0, 8, 0) };
        Button HotBtn(string text) => glass ? new GlassButton(text) { Margin = new Thickness(0, 0, 7, 4) } : new Button { Content = text, Padding = new Thickness(11, 4, 11, 4), Margin = new Thickness(0, 0, 7, 0) };
        var changeHot = HotBtn("Change…"); var resetHot = HotBtn("Reset to Win + ."); hotRow.Children.Add(hotLabel);
        if (glass) { var hotBtns = new WrapPanel(); hotBtns.Children.Add(changeHot); hotBtns.Children.Add(resetHot); hotRow.Children.Add(hotBtns); }
        else { hotRow.Children.Add(changeHot); hotRow.Children.Add(resetHot); }
        void ApplyHotkey(int mods, int key)
        {
            if (!Program.P.TrySetHotkey(mods, key, out string err)) { MessageBox.Show(this, err, "Open shortcut", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            s.hotkeyMods = mods; s.hotkeyKey = key; Program.SaveNow(); hotLabel.Text = Hotkey.Label(mods, key); Program.RefreshHotkeyPresentation();
        }
        changeHot.Click += (_, _) => { var dlg = new HotkeyRecorder(s.hotkeyMods, s.hotkeyKey) { Owner = this }; if (dlg.ShowDialog() == true) ApplyHotkey(dlg.SelectedMods, dlg.SelectedKey); };
        resetHot.Click += (_, _) => ApplyHotkey(Hotkey.DefaultMods, Hotkey.DefaultKey);
        Row(gOpen, "Open shortcut", hotRow);
        Note(gOpen, "Keyboard chords use Windows global hotkeys; the middle button, Mouse 4 and Mouse 5 are also supported. Mouse shortcuts always place the picker at the pointer, even when Open at is set to Text cursor.");
        Row(gOpen, "Open at", Combo(new[] { "Mouse pointer", "Text cursor" }, new[] { "pointer", "caret" }, s.anchor, v => s.anchor = v));
        gOpen.Children.Add(Chk("Find the text cursor in browsers / Discord / Electron apps (turns on their accessibility mode, may slow them slightly)", s.caretMsaa, v => s.caretMsaa = v));
        var openSec = Exp("Opening the picker", gOpen, true);

        var gInsert = new StackPanel();
        Row(gInsert, "Insert method", Combo(new[] { "Type directly (SendInput)", "Paste with Ctrl+V (clipboard restored)" }, new[] { "unicode", "clipboard" }, s.mode, v => s.mode = v));
        gInsert.Children.Add(Chk("Keep search results and highlight after inserting (spam Enter, Esc to close)", s.keepSearch, v => s.keepSearch = v));
        gInsert.Children.Add(Chk("Close the picker after inserting an emoji", s.closeAfter, v => s.closeAfter = v));
        var insertSec = Exp("Inserting emojis", gInsert, true);

        var gStart = new StackPanel();
        gStart.Children.Add(Chk("Download all emoji images in the background (otherwise on demand)", s.prefetch, v => s.prefetch = v));
        gStart.Children.Add(Chk("Start with Windows", Program.Autostart(), v => Program.SetAutostart(v)));
        gStart.Children.Add(Chk("Show the Emoji Picker icon in the system tray", s.showTrayIcon, v => { s.showTrayIcon = v; Program.RefreshTrayVisibility(); }));
        Note(gStart, "With the tray icon hidden, Emoji Picker keeps running in the background and the shortcut still opens it. Open the picker and click its gear to return to Settings, or use Quit below to stop it completely.");
        var quitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 2) };
        quitRow.Children.Add(Btn("Quit Emoji Picker", () => { Program.SaveNow(); Application.Current.Shutdown(); }));
        gStart.Children.Add(quitRow);
        var startSec = Exp("Startup & resources", gStart, true);

        var gExtras = new StackPanel();
        Note(gExtras, "Symbol tabs appear at the far right of the category bar. Make the window wider if you enable many.");
        var extraChecks = new List<FrameworkElement>();
        foreach (var g in Extras.All) { var id = g.Id; extraChecks.Add(Chk(g.Name, s.extras.Contains(id), v => { if (v) { if (!s.extras.Contains(id)) s.extras.Add(id); } else s.extras.Remove(id); }, true)); }
        gExtras.Children.Add(TwoCols(extraChecks));
        var gLang = new StackPanel();
        Note(gLang, "English is always searched. Tick languages to also match their keywords (downloaded once from Unicode CLDR).");
        var langStatus = new TextBlock { Opacity = 0.8, Margin = new Thickness(0, 2, 0, 2) };
        var langChecks = new List<FrameworkElement>();
        foreach (var (code, name) in Langs.All)
        {
            var cb = new CheckBox { Content = name, IsChecked = s.langs.Contains(code), Margin = new Thickness(0, glass ? 1 : 2, 0, glass ? 1 : 2) }; StyleCheck(cb); var cc = code; var nn = name;
            cb.Click += async (_, _) =>
            {
                if (loading) return;
                if (cb.IsChecked == true)
                {
                    langStatus.Text = "Downloading " + nn + "…"; cb.IsEnabled = false; bool ok = await Langs.EnsureAsync(cc); cb.IsEnabled = true;
                    if (!ok) { cb.IsChecked = false; langStatus.Text = "Download failed (offline?)"; return; }
                    langStatus.Text = ""; if (!s.langs.Contains(cc)) s.langs.Add(cc);
                }
                else s.langs.Remove(cc);
                Changed(true);
            };
            langChecks.Add(cb);
        }
        gLang.Children.Add(langStatus); gLang.Children.Add(TwoCols(langChecks)); gExtras.Children.Add(Exp("Search languages", gLang, true));
        var extrasSec = Exp("Extras & languages", gExtras, true);
        AddTab("Preferences", Compose(new[] { openSec, insertSec, startSec }, new[] { extrasSec }));

        // ── 3. Library: compact management lists (artwork + usage counts, no long descriptions) ──
        var lib = Group();
        Head(lib, "Favorites");
        Note(lib, "Shown first in the picker. Pin favorites to keep them at the front, reorder them, or remove them here. Right-click an emoji or press Insert to add one.");
        lib.Children.Add(favPanel);
        Head(lib, "Recently Used");
        Note(lib, "Ordered by how often and how recently you use each emoji. Ten regulars with a little room for one-offs is usually plenty.");
        Row(lib, "History size", Slide(5, 15, Math.Clamp(s.maxRecent, 5, 15), v => { s.maxRecent = v; Program.R.Resize(v); RefreshRecents(); libStatus.Text = "History is capped at " + v + " emojis."; }, " emojis"));
        var recentButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 2) };
        recentButtons.Children.Add(Btn("Clear recent history", () => { if (Program.R.Items.Count == 0) { libStatus.Text = "Recent history is already empty."; return; } Program.R.Clear(); Program.P.RefreshLibrary(); RefreshRecents(); libStatus.Text = "Recent history cleared. Your favorites are untouched."; }));
        lib.Children.Add(recentButtons); lib.Children.Add(recentPanel); lib.Children.Add(libStatus);
        AddTab("Library", Compose(new[] { lib }));

        // ── 4. Theme Editor ──
        var edLeft = Group(); var edRight = Group();
        Head(edLeft, "Design your own theme");
        Note(edLeft, "The picker on the right updates as you change things — preview is always on while you're on this tab. Nothing is written to disk until you press Save theme.");
        Row(edLeft, "Start from", edBase);
        Row(edLeft, "Theme name", edName);
        Row(edLeft, "Glass type", edKind);
        foreach (var k in KindNames) edKind.Items.Add(k);
        UIElement ColorRow(TextBox box, Border sw)
        {
            sw.Width = 28; sw.Height = 24; sw.CornerRadius = new CornerRadius(5); sw.BorderThickness = new Thickness(1); sw.BorderBrush = glass ? GlassUi.FieldEdge : Brushes.SlateGray; sw.VerticalAlignment = VerticalAlignment.Center;
            sw.Cursor = Cursors.Hand; sw.ToolTip = "Click to open the colour picker";
            sw.MouseEnter += (_, _) => sw.BorderBrush = glass ? GlassUi.Accent : Brushes.DodgerBlue;
            sw.MouseLeave += (_, _) => sw.BorderBrush = glass ? GlassUi.FieldEdge : Brushes.SlateGray;
            sw.MouseLeftButtonUp += (_, _) =>
            {
                Color fallback = box == edTop ? edTopC : box == edBottom ? edBottomC : box == edFg ? edFgC : edAccentC;
                OpenColorPicker(box, sw, TryHex(box.Text, out var cur) ? cur : fallback);
            };
            box.Width = 100; box.VerticalContentAlignment = VerticalAlignment.Center; box.Margin = new Thickness(9, 0, 0, 0); box.CharacterCasing = CharacterCasing.Upper;
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; p.Children.Add(sw); p.Children.Add(box); return p;
        }
        Row(edLeft, "Gradient top", ColorRow(edTop, edTopSw));
        Row(edLeft, "Gradient bottom", ColorRow(edBottom, edBottomSw));
        Row(edLeft, "Text colour", ColorRow(edFg, edFgSw));
        Row(edLeft, "Accent colour", ColorRow(edAccent, edAccentSw));
        Note(edLeft, "Colours use #RRGGBB — type a hex value or click a swatch for the colour picker. Text colour is the main text/icons; accent is the search caret, selection ring and active-tab underline.");
        UIElement EdSlide(Slider sl, TextBlock val)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(val, 1); g.Children.Add(sl); g.Children.Add(val); return g;
        }
        Row(edRight, "Tint strength", EdSlide(edAlpha, edAlphaVal));
        Row(edRight, "Gradient angle", EdSlide(edAngle, edAngleVal));
        Note(edRight, "Tint strength (0–255): higher makes glass more opaque. It sets the gradient overlay for Acrylic and Blur; Layered glass adds built-in base opacity, Solid is always opaque. Angle rotates the gradient; 0 is left-to-right.");
        edRight.Children.Add(edLight); edRight.Children.Add(edGloss);
        Panel edButtons = glass ? new WrapPanel() : new StackPanel { Orientation = Orientation.Horizontal };
        edButtons.Margin = new Thickness(0, 8, 0, 0);
        edButtons.Children.Add(Btn("Save theme", SaveEditor)); edButtons.Children.Add(Btn("Revert changes", RevertEditor)); edButtons.Children.Add(Btn("Delete custom theme", DeleteEditor));
        edRight.Children.Add(edButtons); edRight.Children.Add(edStatus);
        var edScroll = new ScrollViewer { Content = Compose(new UIElement[] { edLeft }, new UIElement[] { edRight }), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        editorTab.Content = edScroll; tabs.Items.Add(editorTab);

        // ── 5. Layout & Glass (temporary tuning tab, removed at the end of the project) ──
        var lab = Group();
        Head(lab, "Layout & Glass");
        Note(lab, "Tuning playground for the Settings window and the onboarding glass. Values save automatically in settings.json. Settings stays fixed while switching tabs; only these controls change its size.");
        var labInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 4, 0, 2) };
        void ApplyLabWindow()
        {
            double wa = SystemParameters.WorkArea.Height, ww = SystemParameters.WorkArea.Width;
            double w = glass ? Math.Min(Math.Clamp(s.glassWidth, 760, 1240), ww * 0.94) : Math.Min(Math.Clamp(s.labWidth, 460, 960), ww * 0.94);
            double h = glass ? Math.Min(Math.Clamp(s.glassHeight, 540, 920), wa * 0.92) : Math.Min(Math.Clamp(s.labHeight, 520, 1050), wa * 0.92);
            Width = w; Height = h;
            labInfo.Text = "Current size: " + (int)Math.Round(w) + " × " + (int)Math.Round(h) + " px.  Clamped to your work area (" + (int)ww + " × " + (int)wa + "): up to " + (int)(ww * 0.94) + " wide and " + (int)(wa * 0.92) + " tall. Default: " + (glass ? "980 × 700" : "560 × 850") + ".";
        }
        var labSliders = new List<Slider>();
        UIElement LabSizeSlider(double min, double max, double value, string unit, Action<int> set)
        {
            var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
            labSliders.Add(sl); StyleSlider(sl);
            var lb = new TextBlock { Width = 70, TextAlignment = TextAlignment.Right, Text = (int)sl.Value + unit, VerticalAlignment = VerticalAlignment.Center };
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(lb, 1); g.Children.Add(sl); g.Children.Add(lb);
            sl.ValueChanged += (_, _) => { lb.Text = (int)Math.Round(sl.Value) + unit; if (loading) return; set((int)Math.Round(sl.Value)); ApplyLabWindow(); s.Save(); if (prev.IsChecked == true) Program.Preview(this); };
            return g;
        }
        Row(lab, "Window width", LabSizeSlider(glass ? 760 : 440, glass ? 1240 : 960, glass ? s.glassWidth : s.labWidth, " px", v => { if (glass) s.glassWidth = v; else s.labWidth = v; }));
        Row(lab, "Window height", LabSizeSlider(glass ? 540 : 520, glass ? 920 : 1050, glass ? s.glassHeight : s.labHeight, " px", v => { if (glass) s.glassHeight = v; else s.labHeight = v; }));
        var labRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var labReset = Btn(glass ? "Reset to 980 × 700" : "Reset to 560 × 850", () =>
        {
            if (glass) { s.glassWidth = 980; s.glassHeight = 700; labSliders[0].Value = 980; labSliders[1].Value = 700; }
            else { s.labWidth = 560; s.labHeight = 850; labSliders[0].Value = 560; labSliders[1].Value = 850; }
            ApplyLabWindow(); s.Save(); if (prev.IsChecked == true) Program.Preview(this);
        });
        labRow.Children.Add(labReset); lab.Children.Add(labRow); lab.Children.Add(labInfo);
        ApplyLabWindow();
        Head(lab, "Onboarding glass");
        var obPreviewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        obPreviewRow.Children.Add(Btn("Preview onboarding", () => Program.StartTour(false)));
        obPreviewRow.Children.Add(Btn("Reset onboarding look", () =>
        {
            s.obStyle = "glass"; s.obEngine = "blur"; s.obWidth = 900; s.obHeight = 500; s.obCorner = 7; s.obMilk = 0.14; s.obGloss = 0.20; s.obRim = 0.0; s.obShadow = 0.35;
            s.obStarsOn = true; s.obStarAmount = 120; s.obStarSize = 20; s.obStarSpeed = 1.13; s.obStarTwinkle = 0.94; s.obStarTurbulence = 1.0;
            s.obFont = "Inter Display"; s.obWeight = "SemiBold"; s.obSize = 72; s.obTextMode = "pearl"; s.obOutline = 0.50;
            s.obLogoSize = 145; s.obLogoGap = 4; s.obTitleGap = 10; s.obTaglineSize = 21; s.obTaglineGap = 4; s.obTaglineBacking = 0.55; s.obDefaultsVersion = 5; s.Save();
            try { Close(); } catch { } Dispatcher.BeginInvoke(new Action(() => Program.OpenSettings()));
        }));
        lab.Children.Add(obPreviewRow);
        UIElement ObSlide(double min, double max, double value, string unit, Action<double> set)
        {
            var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
            StyleSlider(sl);
            var lb = new TextBlock { Width = 70, TextAlignment = TextAlignment.Right, Text = (int)Math.Round(sl.Value) + unit, VerticalAlignment = VerticalAlignment.Center };
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(lb, 1); g.Children.Add(sl); g.Children.Add(lb);
            sl.ValueChanged += (_, _) => { lb.Text = (int)Math.Round(sl.Value) + unit; if (loading) return; set(Math.Round(sl.Value)); s.Save(); };
            return g;
        }
        ComboBox LabCombo(string[] names, int selected, Action<int> set)
        {
            var cb = new ComboBox(); foreach (var n in names) cb.Items.Add(n); cb.SelectedIndex = Math.Clamp(selected, 0, names.Length - 1);
            cb.SelectionChanged += (_, _) => { if (loading || cb.SelectedIndex < 0) return; set(cb.SelectedIndex); s.Save(); }; StyleCombo(cb); return cb;
        }
        TextBox LabText(string cur, Action<string> set)
        {
            var tb = new TextBox { Text = cur ?? "" }; tb.TextChanged += (_, _) => { if (loading) return; set(tb.Text); s.Save(); }; StyleInput(tb); return tb;
        }
        Row(lab, "Tour style", LabCombo(new[] { "Clear glass · new", "Classic Aero · previous tour" }, s.obStyle == "classic" ? 1 : 0, i => s.obStyle = i == 1 ? "classic" : "glass"));
        Row(lab, "Glass engine", LabCombo(new[] { "Clear Glass · airy real blur, weak veil (recommended)", "Acrylic · frosted Windows Acrylic blur", "Aurora preview · built-in vivid wallpaper" }, s.obEngine == "clear" ? 1 : s.obEngine == "aurora" ? 2 : 0, i => s.obEngine = i == 1 ? "clear" : i == 2 ? "aurora" : "blur"));
        Note(lab, "Clear Glass and Acrylic are real Windows DWM blur of whatever is behind the window. Clear Glass is the most transparent; Acrylic adds a stronger frosted tint. Windows does not expose its blur radius; Milk opacity controls the weak white veil on top. Aurora is rendered internally for previewing.");
        Row(lab, "Onboarding width", ObSlide(600, 1400, s.obWidth, " px", v => s.obWidth = v));
        Row(lab, "Onboarding height", ObSlide(320, 860, s.obHeight, " px", v => s.obHeight = v));
        Row(lab, "Corner radius", ObSlide(0, 70, s.obCorner, " px", v => s.obCorner = v));
        Row(lab, "Milk opacity", ObSlide(0, 80, s.obMilk * 100, "%", v => s.obMilk = v / 100.0));
        Row(lab, "Gloss", ObSlide(0, 100, s.obGloss * 100, "%", v => s.obGloss = v / 100.0));
        Row(lab, "Rim light", ObSlide(0, 100, s.obRim * 100, "%", v => s.obRim = v / 100.0));
        Row(lab, "Drop shadow", ObSlide(0, 100, s.obShadow * 100, "%", v => s.obShadow = v / 100.0));
        var starsChk = new CheckBox { Content = "Onboarding stars (twinkling drifting sparkles — not used in Settings)", IsChecked = s.obStarsOn, Margin = new Thickness(0, 4, 0, 2) }; StyleCheck(starsChk);
        starsChk.Click += (_, _) => { s.obStarsOn = starsChk.IsChecked == true; s.Save(); }; lab.Children.Add(starsChk);
        Row(lab, "Star amount", ObSlide(8, 160, s.obStarAmount, "", v => s.obStarAmount = v));
        Row(lab, "Star size", ObSlide(2, 24, s.obStarSize, " px", v => s.obStarSize = v));
        Row(lab, "Twinkle frequency", ObSlide(10, 300, s.obStarTwinkle * 100, "%", v => s.obStarTwinkle = v / 100.0));
        Row(lab, "Star drift speed", ObSlide(0, 300, s.obStarSpeed * 100, "%", v => s.obStarSpeed = v / 100.0));
        Row(lab, "Star turbulence", ObSlide(0, 300, s.obStarTurbulence * 100, "%", v => s.obStarTurbulence = v / 100.0));
        Head(lab, "Onboarding type");
        Row(lab, "Text tone", LabCombo(new[] { "Pearl glass · light letters with dark halo", "Ink glass · dark letters with light halo" }, s.obTextMode == "ink" ? 1 : 0, i => s.obTextMode = i == 1 ? "ink" : "pearl"));
        Row(lab, "Font family", LabText(s.obFont, v => s.obFont = string.IsNullOrWhiteSpace(v) ? "Segoe UI Variable Display, Segoe UI" : v));
        Row(lab, "Font weight", LabCombo(new[] { "Light", "Regular", "Medium", "SemiBold", "Bold" }, Math.Max(0, Array.IndexOf(new[] { "Light", "Regular", "Medium", "SemiBold", "Bold" }, s.obWeight)), i => s.obWeight = new[] { "Light", "Regular", "Medium", "SemiBold", "Bold" }[i]));
        Row(lab, "Title size", ObSlide(40, 140, s.obSize, " px", v => s.obSize = v));
        Row(lab, "Outline & shadow", ObSlide(0, 100, s.obOutline * 100, "%", v => s.obOutline = v / 100.0));
        Head(lab, "Splash layout & readability");
        Row(lab, "Logo size", ObSlide(80, 220, s.obLogoSize, " px", v => s.obLogoSize = v));
        Row(lab, "Logo → overline gap", ObSlide(0, 60, s.obLogoGap, " px", v => s.obLogoGap = v));
        Row(lab, "Overline → wordmark gap", ObSlide(0, 60, s.obTitleGap, " px", v => s.obTitleGap = v));
        Row(lab, "Tagline size", ObSlide(10, 48, s.obTaglineSize, " px", v => s.obTaglineSize = v));
        Row(lab, "Wordmark → tagline gap", ObSlide(0, 60, s.obTaglineGap, " px", v => s.obTaglineGap = v));
        Row(lab, "Tagline backing", ObSlide(0, 100, s.obTaglineBacking * 100, "%", v => s.obTaglineBacking = v / 100.0));
        Note(lab, "The new tour uses the supplied clear-glass wordmark artwork and orb image; text tone, size and weight tune the supporting slide titles. The classic Aero tour stays available from Tour style at any time.");
        var labsContent = Compose(new[] { lab });

        // ── 6. About ──
        var abtMain = Group(); var abtSide = Group();
        Head(abtMain, "About");
        var hero = new Grid { Margin = new Thickness(0, 2, 0, 6) }; hero.ColumnDefinitions.Add(new ColumnDefinition()); hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heroLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heroLeft.Children.Add(new TextBlock { Text = B.appName + " v" + Program.AppVersion + " — free, no ads, no tracking.", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap });
        if (B.supportText.Length > 0 && (B.kofiUrl.Length > 0 || B.githubUrl.Length > 0)) heroLeft.Children.Add(new TextBlock { Text = B.supportText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        Panel ab = glass ? new WrapPanel() : new StackPanel { Orientation = Orientation.Horizontal };
        ab.Margin = new Thickness(0, 4, 0, 4);
        if (B.kofiUrl.Length > 0) ab.Children.Add(Btn("♥ Support on Ko-fi", () => Program.OpenUrl(B.kofiUrl)));
        if (B.githubUrl.Length > 0) ab.Children.Add(Btn("GitHub", () => Program.OpenUrl(B.githubUrl)));
        if (B.websiteUrl.Length > 0) ab.Children.Add(Btn("Website", () => Program.OpenUrl(B.websiteUrl)));
        if (ab.Children.Count > 0) heroLeft.Children.Add(ab);
        hero.Children.Add(heroLeft);
        // The About orb is the App's logo and also the hidden Labs switch: five clicks within about five seconds.
        // Each click gives a gentle pulse and fills a tiny pip. The fifth toggles Labs and persists the choice.
        var logoScale = new ScaleTransform(1, 1); var labPips = new List<System.Windows.Shapes.Ellipse>();
        var logoBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 0, 0, 0) };
        var aboutLogo = new Grid { Width = 116, Height = 116, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Arrow, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = logoScale };
        FrameworkElement logoArt;
        if (UiAssets.AboutArt is ImageSource aboutImg) { var aboutImage = new Image { Source = aboutImg, Stretch = Stretch.Uniform, Effect = new DropShadowEffect { Color = Color.FromRgb(12, 52, 112), BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.24 } }; RenderOptions.SetBitmapScalingMode(aboutImage, BitmapScalingMode.HighQuality); logoArt = aboutImage; }
        else if (UiAssets.Orb is ImageSource orbImg) logoArt = new Image { Source = orbImg, Stretch = Stretch.Uniform };
        else logoArt = new AeroOrb { Width = 116, Height = 116 };
        aboutLogo.Children.Add(logoArt); logoBox.Children.Add(aboutLogo);
        var pipRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
        for (int i = 0; i < 5; i++) { var pip = new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, Margin = new Thickness(2.5, 0, 2.5, 0), Fill = GlassUi.Accent, Opacity = 0 }; pipRow.Children.Add(pip); labPips.Add(pip); }
        var labMsg = new TextBlock { Text = "", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 10.5, Opacity = 0, Margin = new Thickness(0, 3, 0, 0), MaxWidth = 160 };
        logoBox.Children.Add(pipRow); logoBox.Children.Add(labMsg);
        Grid.SetColumn(logoBox, 1); hero.Children.Add(logoBox);
        abtMain.Children.Add(hero);
        var labClicks = new List<DateTime>(); var labMsgUntil = DateTime.MinValue;
        var labTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        void UpdateLabPips() { for (int i = 0; i < labPips.Count; i++) labPips[i].Opacity = i < labClicks.Count ? 0.9 : 0.0; }
        void PulseLogo(double peak) { var an = new DoubleAnimation(1, peak, TimeSpan.FromMilliseconds(95)) { AutoReverse = true, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } }; logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, an); logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, an.Clone()); }
        void OnLogoClick()
        {
            var now = DateTime.UtcNow; labClicks.Add(now);
            while (labClicks.Count > 0 && (now - labClicks[0]).TotalSeconds > 5.0) labClicks.RemoveAt(0);
            if (labClicks.Count >= 5)
            {
                labClicks.Clear();
#pragma warning disable CS0162 // the compile-time developer switch is intentional
                if (EnableLabs) { labMsg.Text = "Labs is always shown in this developer build."; labMsgUntil = now.AddSeconds(2.4); }
                else
                {
                    s.labsUnlocked = !s.labsUnlocked; Program.SaveNow(); RefreshLabsTab();
                    labMsg.Text = s.labsUnlocked ? "Labs unlocked" : "Labs hidden"; labMsgUntil = now.AddSeconds(2.4); PulseLogo(1.07);
                }
#pragma warning restore CS0162
                UpdateLabPips(); labMsg.Opacity = 1; labTimer.Start(); return;
            }
            UpdateLabPips(); PulseLogo(1.035); labTimer.Start();
        }
        aboutLogo.MouseLeftButtonUp += (_, _) => OnLogoClick();
        labTimer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            while (labClicks.Count > 0 && (now - labClicks[0]).TotalSeconds > 5.0) labClicks.RemoveAt(0);
            UpdateLabPips();
            if (labMsgUntil != DateTime.MinValue && now > labMsgUntil) { labMsg.Opacity = 0; labMsgUntil = DateTime.MinValue; }
            if (labClicks.Count == 0 && labMsgUntil == DateTime.MinValue) labTimer.Stop();
        };
        Head(abtMain, "Updates");
        abtMain.Children.Add(new TextBlock { Text = "Installed version: v" + Program.AppVersion, Margin = new Thickness(0, 0, 0, 4) });
        abtMain.Children.Add(Chk("Check GitHub Releases for updates automatically (about once a day)", s.updateAutoCheck, v => s.updateAutoCheck = v));
        var updateStatus = new TextBlock { Text = "Update checks only use the public GitHub Releases API. No account or API key is needed.", TextWrapping = TextWrapping.Wrap, Opacity = 0.72, Margin = new Thickness(0, 4, 0, 4) };
        Button updateBtn = null!; updateBtn = Btn("Check for updates", async () => { updateBtn.IsEnabled = false; var msg = await Program.CheckForUpdatesAsync(true, m => updateStatus.Text = m); updateBtn.IsEnabled = true; updateStatus.Text = msg; });
        updateBtn.HorizontalAlignment = HorizontalAlignment.Left; abtMain.Children.Add(updateBtn); abtMain.Children.Add(updateStatus);
        Head(abtSide, "Welcome tour");
        Note(abtSide, "Want to see the welcome tour again? It walks through opening the picker, searching, skin tones and favorites.");
        var tourBtn = Btn("Show the welcome tour again", () => Program.StartTour(false)); tourBtn.HorizontalAlignment = HorizontalAlignment.Left; abtSide.Children.Add(tourBtn);
        Head(abtSide, "Credits");
        abtSide.Children.Add(new TextBlock
        {
            Text = "Emoji art: Google Noto Emoji (Apache-2.0) and Twemoji (CC-BY 4.0). Emoji data and keyword translations: Unicode CLDR (Unicode License)." + (B.credits.Length > 0 ? "\n" + B.credits : ""),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.65, FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0)
        });
        AddTab("About", Compose(new UIElement[] { abtMain }, new UIElement[] { abtSide })); aboutIndex = tabs.Items.Count - 1;

        // footer preview toggle (always visible; forced on for Theme Editor)
        var foot = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 6, 18, 6) };
        prev.Margin = new Thickness(0);
        prev.Click += (_, _) => { if (editorActive) return; previewWanted = prev.IsChecked == true; if (previewWanted) Program.Preview(this); else Program.EndPreview(); };
        if (glass)
        {
            var footGrid = new Grid(); footGrid.ColumnDefinitions.Add(new ColumnDefinition()); footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footGrid.Children.Add(prev);
            var hint = new TextBlock { Text = "Changes save automatically", FontSize = 10.5, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(hint, 1); footGrid.Children.Add(hint);
            foot.BorderBrush = new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255)); foot.BorderThickness = new Thickness(0, 1, 0, 0); foot.Padding = new Thickness(22, 4, 22, 6); foot.Margin = new Thickness(0, 0, 0, 0); foot.Child = footGrid;
        }
        else foot.Child = prev;
        Grid.SetRow(foot, 1);

        void RefreshTabBar()
        {
            if (glassTabs == null) return;
            glassTabs.SetTabs(tabs.Items.Cast<TabItem>().Select(ti => ti.Header?.ToString() ?? ""), tabs.SelectedIndex);
        }
        void RefreshLabsTab()
        {
            bool show = EnableLabs || s.labsUnlocked;
            if (show && labsTab == null)
            {
                var labScroll = new ScrollViewer { Content = labsContent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
                labsTab = new TabItem { Header = "Labs", Content = labScroll }; tabs.Items.Add(labsTab);
            }
            else if (!show && labsTab != null)
            {
                if (ReferenceEquals(tabs.SelectedItem, labsTab)) tabs.SelectedIndex = Math.Max(0, aboutIndex);
                tabs.Items.Remove(labsTab); labsTab = null;
            }
            RefreshTabBar();
        }
        RefreshLabsTab();

        if (glass)
        {
            // Real DWM blur / acrylic or the internal aurora preview, exactly like the glass onboarding.
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(hwnd)!.CompositionTarget.BackgroundColor = Colors.Transparent;
            bool internalBg = s.obEngine == "aurora";
            void ApplyGlassAccent()
            {
                if (internalBg) N.SetAccent(hwnd, 0, 0);
                else if (s.obEngine == "blur") N.SetAccent(hwnd, 3, 0);
                else { uint al = (uint)Math.Clamp(24 + s.obMilk * 125, 26, 180); N.SetAccent(hwnd, 4, (al << 24) | 0x00FFFFFFu); }   // Clear Acrylic: real blurred desktop, a whisper of white tint
            }
            void RefreshGlassAccent()
            {
                if (internalBg) return;
                N.SetAccent(hwnd, 0, 0);   // drop the possibly stale blur snapshot, then re-arm it after this activation
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ApplyGlassAccent));
            }
            ApplyGlassAccent();
            int cornerPref = s.obCorner > 0 ? 2 : 1; N.DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));

            var backdrop = new LiquidBackdrop(s, internalBg, true);   // same veil + gloss as onboarding; never any stars or animation in Settings
            var layers = new Grid(); layers.Children.Add(backdrop);

            // Slim title bar: smaller orb + wordmark. The Windows 10 style caption group is separate so it can hug the top/right edges.
            var header = new Grid { Margin = new Thickness(22, 5, 122, 0) };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (UiAssets.Orb is ImageSource orbSource) { var orbImage = new Image { Source = orbSource, Width = 26, Height = 26, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Effect = new DropShadowEffect { Color = Color.FromRgb(0, 8, 26), BlurRadius = 10, ShadowDepth = 3, Direction = 270, Opacity = 0.45 } }; RenderOptions.SetBitmapScalingMode(orbImage, BitmapScalingMode.HighQuality); brand.Children.Add(orbImage); }
            brand.Children.Add(new PearlText("Emoji Picker", 22, s, false, true) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-7, 0, -7, 0) });
            brand.Children.Add(new TextBlock { Text = "Settings", FontSize = 11.5, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
            header.Children.Add(brand);
            var captionBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var minBtn = new GlassCaptionButton(CaptionGlyph.Minimize); minBtn.Click += (_, _) => WindowState = WindowState.Minimized;
            var maxBtn = new GlassCaptionButton(CaptionGlyph.Maximize);   // greyed out and not pressable
            var closeBtn = new GlassCaptionButton(CaptionGlyph.Close); closeBtn.Click += (_, _) => Close();
            captionBar.Children.Add(minBtn); captionBar.Children.Add(maxBtn); captionBar.Children.Add(closeBtn);

            glassTabs = new GlassTabStrip(); glassTabs.SetTabs(tabs.Items.Cast<TabItem>().Select(ti => ti.Header?.ToString() ?? ""), tabs.SelectedIndex);
            glassTabs.Selected += i => { if (i >= 0 && i < tabs.Items.Count && tabs.SelectedIndex != i) tabs.SelectedIndex = i; };
            tabs.Template = GlassUi.TabControlTemplate; tabs.Background = Brushes.Transparent; tabs.BorderThickness = new Thickness(0); tabs.Padding = new Thickness(0); tabs.Margin = new Thickness(22, 3, 22, 0);

            var chrome = new Grid { Background = Brushes.Transparent };
            chrome.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // header
            chrome.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // glass tab pills
            chrome.RowDefinitions.Add(new RowDefinition());                              // selected tab
            chrome.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // footer
            Grid.SetRow(header, 0); chrome.Children.Add(header);
            Grid.SetRow(captionBar, 0); chrome.Children.Add(captionBar);
            var tabBar = new Border { Child = glassTabs, Padding = new Thickness(22, 0, 22, 0) }; Grid.SetRow(tabBar, 1); chrome.Children.Add(tabBar);
            Grid.SetRow(tabs, 2); chrome.Children.Add(tabs);
            Grid.SetRow(foot, 3); chrome.Children.Add(foot);
            layers.Children.Add(chrome);

            // Generous move hitbox: the whole top band from the very top edge down through the tab row. Buttons keep their own clicks.
            chrome.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
                double bandBottom = chrome.RowDefinitions[0].ActualHeight + chrome.RowDefinitions[1].ActualHeight;
                if (e.GetPosition(chrome).Y > bandBottom) return;
                var cp = e.GetPosition(captionBar);
                if (cp.X >= 0 && cp.Y >= 0 && cp.X < captionBar.ActualWidth && cp.Y < captionBar.ActualHeight) return;   // includes disabled Maximize: swallow, never drag
                for (DependencyObject? d = e.OriginalSource as DependencyObject; d != null && d != chrome; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                    if (d is System.Windows.Controls.Primitives.ButtonBase) return;
                try { DragMove(); } catch { }
            };

            // Same rounded-window recipe as the onboarding: DWM corner preference + matching native window region, no rim when Rim light is 0.
            Content = new Border { Margin = new Thickness(0), CornerRadius = new CornerRadius(s.obCorner), BorderThickness = new Thickness(s.obRim > 0.001 ? 1.1 : 0), BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.obRim * 235, 0, 255), 255, 255, 255)), Child = layers };
            void UpdateGlassShape()
            {
                double sc = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
                int w = (int)Math.Round(ActualWidth * sc), h = (int)Math.Round(ActualHeight * sc); if (w <= 0 || h <= 0) return;
                if (s.obCorner <= 0) { N.SetWindowRgn(hwnd, IntPtr.Zero, true); return; }
                int d = (int)Math.Round(s.obCorner * 2 * sc); N.SetWindowRgn(hwnd, N.CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d), true);
            }
            SizeChanged += (_, _) => UpdateGlassShape(); Loaded += (_, _) => UpdateGlassShape();
            // Re-arm the real blur on every activation. This replaces a stale blur snapshot left after a folder or other
            // window moved behind Settings while it was inactive, while staying the same DWM blur-behind the onboarding uses.
            Activated += (_, _) => RefreshGlassAccent();
            RefreshTabBar();
        }
        else
        {
            Grid.SetRow(tabs, 0); root.Children.Add(tabs); root.Children.Add(foot); Content = root;
        }

        // editor events
        foreach (var box in new[] { edTop, edBottom, edFg, edAccent }) box.TextChanged += (_, _) => EditorChanged();
        edKind.SelectionChanged += (_, _) => EditorChanged();
        edBase.SelectionChanged += (_, _) => { if (editorLoading || !editorActive || edBase.SelectedIndex < 0) return; LoadEditorFromName((string)edBase.SelectedItem, true); };
        edAlpha.ValueChanged += (_, _) => EditorChanged(); edAngle.ValueChanged += (_, _) => EditorChanged();
        edLight.Click += (_, _) => EditorChanged(); edGloss.Click += (_, _) => EditorChanged();
        RefreshLibraryUI();
        tabs.SelectedIndex = 0; tabs.SelectionChanged += OnTabChanged; glassTabs?.SetSelected(tabs.SelectedIndex);
        Loaded += (_, _) => { previewWanted = prev.IsChecked == true; if (previewWanted) Program.Preview(this); };
        Activated += (_, _) => { if (editorActive || (previewWanted && prev.IsChecked == true)) Program.Preview(this); };
        Deactivated += (_, _) => Program.EndPreview();
        Closed += (_, _) => { CloseColorPicker(); labTimer.Stop(); if (editorActive) LeaveEditor(); Program.P.EndPreview(); Program.SettingsWindow = null; };
        loading = false;
    }
    void FillThemes()
    {
        bool was = loading; loading = true; themeBox.Items.Clear(); foreach (var t in Themes.All) themeBox.Items.Add(t.Name);
        int i = Themes.All.FindIndex(t => t.Name == s.theme); themeBox.SelectedIndex = Math.Max(0, i); loading = was;
    }
    void Changed(bool reload) { if (reload) Program.ReloadData(); Program.Apply(); if (prev.IsChecked == true) Program.Preview(this); }
    Button MiniButton(string text, Action a, bool enabled = true, string? tip = null)
    {
        if (glass) return new GlassButton(text, a, false, true) { Margin = new Thickness(4, 0, 0, 0), MinWidth = 30, VerticalAlignment = VerticalAlignment.Center, IsEnabled = enabled, ToolTip = tip };
        var b = new Button { Content = text, Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(4, 0, 0, 0), MinWidth = 30, VerticalAlignment = VerticalAlignment.Center, IsEnabled = enabled, ToolTip = tip };
        b.Click += (_, _) => a(); return b;
    }
    FrameworkElement RowEmoji(string c) => new Border { Width = 32, Height = 25, VerticalAlignment = VerticalAlignment.Center, Child = new AeroEmoji(c, 22) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    Border RowLine(Grid g, bool pinned = false) => new()
    {
        Child = g, Background = pinned ? new SolidColorBrush(glass ? Color.FromArgb(0x2E, 0xFF, 0xC8, 0x3D) : Color.FromRgb(0xFF, 0xF9, 0xE3)) : Brushes.Transparent,
        BorderBrush = glass ? new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255)) : Brushes.Gainsboro, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, glass ? 2 : 1, 2, glass ? 2 : 1)
    };
    void RefreshLibraryUI() { RefreshFavorites(); RefreshRecents(); }
    void RefreshFavorites()
    {
        favPanel.Children.Clear();
        if (Program.F.Items.Count == 0) { favPanel.Children.Add(new TextBlock { Text = "No favorites yet — right-click an emoji in the picker.", Opacity = 0.65, FontStyle = FontStyles.Italic, Margin = new Thickness(4, 4, 0, 4) }); return; }
        foreach (var it in Program.F.Items.ToList())
        {
            string code = it.c; bool pinned = it.pinned;
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var em = RowEmoji(code); em.ToolTip = Program.P.DisplayName(code);
            var pin = MiniButton(pinned ? "Unpin" : "Pin", () => { Program.F.Pin(code, !pinned); Program.P.RefreshLibrary(); RefreshFavorites(); libStatus.Text = !pinned ? "Pinned to the front of Favorites." : "Unpinned. It stays in Favorites, after the pinned ones."; }, true, "Pinned favorites always appear first and get a small gold bar under them in the picker.");
            var up = MiniButton("↑", () => { Program.F.Move(code, -1); Program.P.RefreshLibrary(); RefreshFavorites(); }, Program.F.CanMove(code, -1), "Move up");
            var down = MiniButton("↓", () => { Program.F.Move(code, 1); Program.P.RefreshLibrary(); RefreshFavorites(); }, Program.F.CanMove(code, 1), "Move down");
            var rm = MiniButton("✕", () => { Program.F.Remove(code); Program.P.RefreshLibrary(); RefreshFavorites(); libStatus.Text = "Removed from favorites."; }, true, "Remove from favorites");
            Grid.SetColumn(pin, 2); Grid.SetColumn(up, 3); Grid.SetColumn(down, 4); Grid.SetColumn(rm, 5);
            g.Children.Add(em); g.Children.Add(pin); g.Children.Add(up); g.Children.Add(down); g.Children.Add(rm);
            favPanel.Children.Add(RowLine(g, pinned));
        }
    }
    void RefreshRecents()
    {
        recentPanel.Children.Clear();
        var ranked = Program.R.Ranked().ToList();
        if (ranked.Count == 0) { recentPanel.Children.Add(new TextBlock { Text = "No recents yet — inserted emojis show up here.", Opacity = 0.65, FontStyle = FontStyles.Italic, Margin = new Thickness(4, 4, 0, 4) }); return; }
        foreach (var code in ranked)
        {
            string c = code; var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var em = RowEmoji(c); em.ToolTip = Program.P.DisplayName(c);
            var count = new TextBlock { Text = "×" + Program.R.CountOf(c), Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0), MinWidth = 34, TextAlignment = TextAlignment.Right, ToolTip = "Used " + Program.R.CountOf(c) + " times" };
            var rm = MiniButton("✕", () => { Program.R.Remove(c); Program.P.RefreshLibrary(); RefreshRecents(); libStatus.Text = "Removed from recent history."; }, true, "Remove from recent history");
            Grid.SetColumn(count, 2); Grid.SetColumn(rm, 3); g.Children.Add(em); g.Children.Add(count); g.Children.Add(rm);
            recentPanel.Children.Add(RowLine(g));
        }
    }

    // ── Theme Editor ──
    static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    public static bool TryHex(string text, out Color c)
    {
        c = default; var t = text.Trim(); if (t.StartsWith("#")) t = t[1..];
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); return true;
    }
    static bool IsUnder(string file, string dir)
    {
        try { return Path.GetFullPath(file).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }
    static string NewThemePath(string name, string dir)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-'); if (safe.Length == 0) safe = "theme"; if (safe.Length > 40) safe = safe[..40];
        string p = Path.Combine(dir, "theme-" + safe + ".json"); int n = 2; while (File.Exists(p)) p = Path.Combine(dir, "theme-" + safe + "-" + n++ + ".json"); return p;
    }
    void RefreshEditorBases(string select)
    {
        bool was = editorLoading; editorLoading = true; edBase.Items.Clear(); foreach (var t in Themes.All) edBase.Items.Add(t.Name);
        int i = Themes.All.FindIndex(t => t.Name == select); edBase.SelectedIndex = i >= 0 ? i : 0; editorLoading = was;
    }
    void SetSwatch(Border sw, Color c) { sw.Background = new SolidColorBrush(c); sw.Opacity = 1; }
    void OpenColorPicker(TextBox box, Border sw, Color initial)
    {
        CloseColorPicker();
        var panel = new HexColorPanel(initial);
        var shell = new Border
        {
            Child = panel, Padding = new Thickness(16), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(96, 255, 255, 255)),
            Background = new LinearGradientBrush(Color.FromArgb(252, 20, 29, 47), Color.FromArgb(252, 8, 13, 25), 100),
            Effect = new DropShadowEffect { Color = Color.FromRgb(0, 4, 14), BlurRadius = 32, ShadowDepth = 10, Direction = 270, Opacity = 0.60 }
        };
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            Child = shell, PlacementTarget = sw, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, HorizontalOffset = 0, VerticalOffset = 6,
            StaysOpen = false, AllowsTransparency = true, PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade
        };
        string original = box.Text;
        panel.ColorChanged += c => { string h = Hex(c); if (!string.Equals(box.Text, h, StringComparison.Ordinal)) box.Text = h; };
        panel.Done += () => popup.IsOpen = false;
        panel.Cancel += () => { if (box.Text != original) box.Text = original; popup.IsOpen = false; };
        popup.Closed += (_, _) => { if (ReferenceEquals(colorPopup, popup)) colorPopup = null; };
        colorPopup = popup; popup.IsOpen = true;
        Dispatcher.BeginInvoke(new Action(() => { if (popup.IsOpen) panel.FocusHex(); }), DispatcherPriority.Input);
    }
    void CloseColorPicker() { if (colorPopup != null) { var p = colorPopup; colorPopup = null; p.IsOpen = false; } }
    bool ReadHex(TextBox box, Border sw, ref Color target)
    {
        if (TryHex(box.Text, out var c)) { target = c; SetSwatch(sw, c); box.BorderBrush = glass ? GlassUi.FieldEdge : Brushes.SlateGray; return true; }
        box.BorderBrush = glass ? GlassUi.Invalid : Brushes.IndianRed; return false;
    }
    void LoadEditorFromName(string name, bool fresh)
    {
        if (fresh) Themes.Reload();
        var t = Themes.Get(name);
        editorLoading = true;
        RefreshEditorBases(t.Name);
        edSource = t.BuiltIn ? "" : t.SourceFile;
        edName.Text = t.BuiltIn ? t.Name + " Custom" : t.Name;
        edKind.SelectedIndex = Math.Max(0, Array.IndexOf(KindKeys, t.Kind.ToString()));
        edTopC = t.Top; edBottomC = t.Bot; edFgC = t.Fg; edAccentC = t.Accent;
        edTop.Text = Hex(t.Top); edBottom.Text = Hex(t.Bot); edFg.Text = Hex(t.Fg); edAccent.Text = Hex(t.Accent);
        SetSwatch(edTopSw, t.Top); SetSwatch(edBottomSw, t.Bot); SetSwatch(edFgSw, t.Fg); SetSwatch(edAccentSw, t.Accent);
        edAlpha.Value = t.A; edAngle.Value = t.Angle; edAlphaVal.Text = ((int)t.A).ToString(); edAngleVal.Text = ((int)Math.Round(t.Angle)) + "°";
        edLight.IsChecked = t.Light; edGloss.IsChecked = t.Gloss;
        edTheme = t; editorLoading = false;
        if (editorActive) { s.theme = t.Name; Program.ApplyPreview(); }
        edStatus.Text = t.BuiltIn ? "Built-in themes are never overwritten: saving creates your own custom copy." : "Editing your custom theme. Changes are live; press Save theme to keep them.";
    }
    void EditorChanged()
    {
        if (editorLoading || !editorActive || edTheme == null) return;
        bool ok = ReadHex(edTop, edTopSw, ref edTopC) & ReadHex(edBottom, edBottomSw, ref edBottomC) & ReadHex(edFg, edFgSw, ref edFgC) & ReadHex(edAccent, edAccentSw, ref edAccentC);
        edAlphaVal.Text = ((int)Math.Round(edAlpha.Value)).ToString(); edAngleVal.Text = ((int)Math.Round(edAngle.Value)) + "°";
        var t = edTheme;
        t.Kind = Enum.Parse<Glass>(KindKeys[Math.Clamp(edKind.SelectedIndex, 0, 3)]);
        t.Top = edTopC; t.Bot = edBottomC; t.Fg = edFgC; t.Accent = edAccentC;
        t.A = (byte)Math.Clamp((int)Math.Round(edAlpha.Value), 0, 255); t.Angle = Math.Clamp(edAngle.Value, 0, 360);
        t.Light = edLight.IsChecked == true; t.Gloss = edGloss.IsChecked == true;
        Program.ApplyPreview();
        edStatus.Text = ok ? "Previewing unsaved changes." : "Colours must look like #RRGGBB — the preview keeps the last valid value for the box you are editing.";
    }
    void SaveEditor()
    {
        if (!editorActive || edTheme == null) return;
        bool ok = ReadHex(edTop, edTopSw, ref edTopC) & ReadHex(edBottom, edBottomSw, ref edBottomC) & ReadHex(edFg, edFgSw, ref edFgC) & ReadHex(edAccent, edAccentSw, ref edAccentC);
        if (!ok) { edStatus.Text = "Please enter valid #RRGGBB colours before saving."; return; }
        string name = edName.Text.Trim();
        if (name.Length == 0) { edStatus.Text = "Give your theme a name first."; return; }
        if (name.Length > 48) { edStatus.Text = "Please keep the name to 48 characters or fewer."; return; }
        if (name.StartsWith("_")) { edStatus.Text = "Names cannot start with an underscore (reserved for the example file)."; return; }
        if (Themes.All.Any(t => t.BuiltIn && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) { edStatus.Text = "That name belongs to a built-in theme. Choose your own name."; return; }
        try
        {
            var t = edTheme; var dir = Path.Combine(Store.Dir, "themes"); Directory.CreateDirectory(dir);
            var tf = new ThemeFile { name = name, kind = KindKeys[Math.Clamp(edKind.SelectedIndex, 0, 3)], top = Hex(edTopC), bottom = Hex(edBottomC), alpha = (int)Math.Round(edAlpha.Value), light = edLight.IsChecked == true, fg = Hex(edFgC), accent = Hex(edAccentC), gloss = edGloss.IsChecked == true, angle = Math.Round(edAngle.Value, 1) };
            var existing = Themes.All.FirstOrDefault(x => !x.BuiltIn && !ReferenceEquals(x, t) && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            string target = existing != null ? existing.SourceFile : (edSource.Length > 0 ? edSource : NewThemePath(name, dir));
            File.WriteAllText(target, JsonSerializer.Serialize(tf, new JsonSerializerOptions { WriteIndented = true }));
            string old = edSource;
            if (old.Length > 0 && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) && File.Exists(old) && IsUnder(old, dir)) File.Delete(old);
            edSource = target; Themes.Reload(); s.theme = name; themeBeforeEditor = name; engineBeforeEditor = "theme"; s.engine = "theme";
            Program.Apply();
            FillThemes();
            LoadEditorFromName(name, false);
            edStatus.Text = "Saved and applied. Your theme is now active and listed under Appearance.";
        }
        catch (Exception ex) { edStatus.Text = "Could not save the theme: " + ex.Message; }
    }
    void RevertEditor()
    {
        if (!editorActive || edTheme == null) return;
        string baseName = edTheme.Name; Themes.Reload(); LoadEditorFromName(baseName, false);
        edStatus.Text = "Changes discarded. Showing the saved version.";
    }
    void DeleteEditor()
    {
        if (!editorActive || edTheme == null) return;
        string name = edTheme.Name;
        if (edTheme.BuiltIn || edSource.Length == 0 || !File.Exists(edSource)) { edStatus.Text = "Built-in themes cannot be deleted. Tweak one and save it under your own name instead."; return; }
        if (MessageBox.Show(this, "Delete your custom theme \"" + name + "\"?", "Theme Editor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var dir = Path.Combine(Store.Dir, "themes");
            if (IsUnder(edSource, dir)) File.Delete(edSource);
            Themes.Reload();
            // Leave the editor and return to a real saved selection. If the deleted theme was active, fall back to Dark Glass.
            bool wasActive = themeBeforeEditor == name || !Themes.All.Any(t => t.Name == themeBeforeEditor);
            if (wasActive) { themeBeforeEditor = "Dark Glass"; engineBeforeEditor = "theme"; }
            editorActive = false; edTheme = null; edSource = ""; s.theme = themeBeforeEditor; s.engine = engineBeforeEditor;
            FillThemes(); SyncEngineBox(); Program.Apply();
            prev.IsEnabled = true; if (!previewBeforeEditor) { prev.IsChecked = false; Program.P.EndPreview(); }
            libStatus.Text = "Custom theme \"" + name + "\" deleted. " + themeBeforeEditor + " is now active.";
            if (tabs.SelectedIndex != 0) tabs.SelectedIndex = 0;
            edStatus.Text = libStatus.Text;
        }
        catch (Exception ex) { edStatus.Text = "Could not delete the theme: " + ex.Message; }
    }
    void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, tabs)) return;
        glassTabs?.SetSelected(tabs.SelectedIndex);
        if (ReferenceEquals(tabs.SelectedItem, editorTab)) EnterEditor(); else if (editorActive) LeaveEditor();
    }
    void EnterEditor()
    {
        if (editorActive) return;
        Program.SaveNow(); Themes.Reload(); themeBeforeEditor = s.theme; engineBeforeEditor = s.engine; s.engine = "theme";   // preview the theme's own glass kind, not the global engine override
        previewBeforeEditor = prev.IsChecked == true; prev.IsEnabled = false; prev.IsChecked = true;
        editorActive = true; LoadEditorFromName(themeBeforeEditor, false); Program.Preview(this);
    }
    void LeaveEditor()
    {
        if (!editorActive) return;
        CloseColorPicker();
        editorActive = false; Themes.Reload(); s.theme = themeBeforeEditor; s.engine = engineBeforeEditor; FillThemes(); SyncEngineBox(); Program.ApplyPreview();
        prev.IsEnabled = true; if (!previewBeforeEditor) { prev.IsChecked = false; Program.P.EndPreview(); }
    }
    void SyncEngineBox()
    {
        bool was = loading; loading = true; engineBox.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "theme", "acrylic", "blur", "fake" }, s.engine)); loading = was;
    }
}

// ───────────────────────── Aero welcome tour (Windows 7 / Live Messenger inspired) ─────────────────────────
sealed class AeroBackdrop : FrameworkElement
{
    readonly Stopwatch clock = Stopwatch.StartNew(); bool hooked;
    struct Bubble { public double X, R, Speed, Phase, Wobble, Alpha; }
    readonly Bubble[] bubbles;
    static readonly Brush BubbleFill = MakeBubble(), Sparkle = Frozen(Color.FromArgb(175, 255, 255, 255));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Brush MakeBubble()
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(10, 224, 248, 255), 0.55));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(44, 212, 244, 255), 0.80));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(155, 255, 255, 255), 0.92));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(62, 194, 242, 255), 0.975));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 220, 248, 255), 1));
        b.Freeze(); return b;
    }
    public AeroBackdrop()
    {
        IsHitTestVisible = false;
        var rng = new Random(7331); var list = new List<Bubble>();
        for (int i = 0; i < 30; i++)
        {
            double r = 5 + rng.NextDouble() * rng.NextDouble() * 40;
            list.Add(new Bubble { X = rng.NextDouble(), R = r, Speed = 0.014 + rng.NextDouble() * 0.03 * (16 / (r + 8)), Phase = rng.NextDouble(), Wobble = 0.35 + rng.NextDouble() * 1.1, Alpha = 0.32 + rng.NextDouble() * 0.55 });
        }
        bubbles = list.ToArray();
        Loaded += (_, _) => { if (!hooked) { CompositionTarget.Rendering += OnFrame; hooked = true; } InvalidateVisual(); };
        Unloaded += (_, _) => { if (hooked) { CompositionTarget.Rendering -= OnFrame; hooked = false; } };
    }
    void OnFrame(object? sender, EventArgs e) => InvalidateVisual();
    static void Glow(DrawingContext dc, Point c, double rx, double ry, byte a, Color col)
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(a, col.R, col.G, col.B), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * 0.38), col.R, col.G, col.B), 0.55));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1));
        b.Freeze(); dc.DrawEllipse(b, null, c, rx, ry);
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return;
        double t = clock.Elapsed.TotalSeconds, sx = Math.Sin(t * 0.23), cx = Math.Cos(t * 0.19);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 22, 22));
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(3, 31, 68), 0));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(6, 74, 137), 0.30));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(12, 133, 188), 0.58));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(8, 101, 157), 0.82));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(4, 39, 84), 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        // slowly drifting Frutiger Aero light blooms: cyan, spring green, azure and a touch of teal
        Glow(dc, new Point(w * (0.17 + 0.025 * sx), h * (0.10 + 0.02 * cx)), w * 0.60, h * 0.82, 135, Color.FromRgb(126, 231, 255));
        Glow(dc, new Point(w * (0.89 + 0.02 * cx), h * (0.12 + 0.03 * sx)), w * 0.46, h * 0.66, 125, Color.FromRgb(160, 249, 176));
        Glow(dc, new Point(w * (0.72 - 0.03 * sx), h * (0.94 + 0.02 * cx)), w * 0.56, h * 0.66, 132, Color.FromRgb(49, 193, 255));
        Glow(dc, new Point(w * 0.06, h * 0.88), w * 0.44, h * 0.55, 100, Color.FromRgb(22, 232, 205));
        // soft diagonal light rays
        var ray = new SolidColorBrush(Color.FromArgb(13, 255, 255, 255)); ray.Freeze();
        var g1 = new StreamGeometry(); using (var g = g1.Open()) { g.BeginFigure(new Point(w * 0.57, -10), true, true); g.LineTo(new Point(w * 0.74, -10), true, false); g.LineTo(new Point(w * 0.38, h + 10), true, false); g.LineTo(new Point(w * 0.21, h + 10), true, false); }
        var g2 = new StreamGeometry(); using (var g = g2.Open()) { g.BeginFigure(new Point(w * 0.80, -10), true, true); g.LineTo(new Point(w * 0.85, -10), true, false); g.LineTo(new Point(w * 0.49, h + 10), true, false); g.LineTo(new Point(w * 0.44, h + 10), true, false); }
        dc.DrawGeometry(ray, null, g1); dc.DrawGeometry(ray, null, g2);
        // rising glass bubbles
        foreach (var b in bubbles)
        {
            double prog = (b.Phase + t * b.Speed) % 1; if (prog < 0) prog += 1;
            double y = h + b.R + 2 - prog * (h + 2 * b.R + 4);
            double x = b.X * w + Math.Sin(t * b.Wobble + b.Phase * 21) * (8 + b.R * 0.35);
            dc.PushOpacity(b.Alpha);
            dc.DrawEllipse(BubbleFill, null, new Point(x, y), b.R, b.R);
            if (b.R > 10) dc.DrawEllipse(Sparkle, null, new Point(x - b.R * 0.38, y - b.R * 0.525), b.R * 0.17, b.R * 0.095);
            dc.Pop();
        }
        // gentle depth tint so white type stays crisp
        var shade = new LinearGradientBrush(Color.FromArgb(22, 1, 16, 42), Color.FromArgb(96, 1, 14, 36), 90);
        dc.DrawRectangle(shade, null, new Rect(0, 0, w, h));
        dc.Pop();
    }
}

sealed class AeroOrb : FrameworkElement   // glossy smiling Aero orb
{
    public AeroOrb() { IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth, ActualHeight); if (s <= 0) return; double r = s * 0.42, cx = ActualWidth / 2, cy = ActualHeight / 2;
        var body = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox, Center = new Point(0.38, 0.32), GradientOrigin = new Point(0.33, 0.26), RadiusX = 0.76, RadiusY = 0.76 };
        body.GradientStops.Add(new GradientStop(Color.FromRgb(244, 253, 255), 0));
        body.GradientStops.Add(new GradientStop(Color.FromRgb(184, 238, 255), 0.16));
        body.GradientStops.Add(new GradientStop(Color.FromRgb(82, 199, 255), 0.38));
        body.GradientStops.Add(new GradientStop(Color.FromRgb(22, 136, 226), 0.65));
        body.GradientStops.Add(new GradientStop(Color.FromRgb(11, 80, 173), 0.88));
        body.GradientStops.Add(new GradientStop(Color.FromRgb(7, 47, 120), 1));
        dc.DrawEllipse(body, null, new Point(cx, cy), r, r);
        var refl = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox, Center = new Point(0.5, 0.9), GradientOrigin = new Point(0.5, 0.9), RadiusX = 0.55, RadiusY = 0.48 };
        refl.GradientStops.Add(new GradientStop(Color.FromArgb(135, 104, 228, 255), 0));
        refl.GradientStops.Add(new GradientStop(Color.FromArgb(0, 104, 228, 255), 1));
        dc.DrawEllipse(refl, null, new Point(cx, cy), r, r);
        var gloss = new LinearGradientBrush(Color.FromArgb(202, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
        dc.DrawEllipse(gloss, null, new Point(cx, cy - r * 0.44), r * 0.68, r * 0.39);
        var rim = new Pen(new SolidColorBrush(Color.FromArgb(185, 220, 247, 255)), Math.Max(1.4, s * 0.016));
        dc.DrawEllipse(null, rim, new Point(cx, cy), r - 1, r - 1);
        var face = new SolidColorBrush(Color.FromArgb(238, 255, 255, 255)); face.Freeze();
        double ey = cy - r * 0.13, ew = r * 0.17, eh = r * 0.27;
        dc.DrawEllipse(face, null, new Point(cx - r * 0.32, ey), ew / 2, eh / 2);
        dc.DrawEllipse(face, null, new Point(cx + r * 0.32, ey), ew / 2, eh / 2);
        var smile = new StreamGeometry(); using (var g = smile.Open()) { g.BeginFigure(new Point(cx - r * 0.38, cy + r * 0.17), false, false); g.QuadraticBezierTo(new Point(cx, cy + r * 0.6), new Point(cx + r * 0.38, cy + r * 0.17), true, true); }
        var sp = new Pen(face, r * 0.095) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; sp.Freeze(); dc.DrawGeometry(null, sp, smile);
    }
}

sealed class GlossButton : Button   // glossy pill button, drawn by hand so it matches the Aero backdrop
{
    public string Label { get; private set; } public bool Primary { get; }
    static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public GlossButton(string label, bool primary = false)
    {
        Label = label; Primary = primary; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        Template = new ControlTemplate(typeof(Button)); FocusVisualStyle = null;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        MouseEnter += (_, _) => InvalidateVisual(); MouseLeave += (_, _) => InvalidateVisual(); IsEnabledChanged += (_, _) => InvalidateVisual();
        GotKeyboardFocus += (_, _) => InvalidateVisual(); LostKeyboardFocus += (_, _) => InvalidateVisual(); Click += (_, _) => InvalidateVisual();
        PreviewMouseLeftButtonDown += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
        PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
    }
    public void SetLabel(string text) { if (text == Label) return; Label = text; InvalidateMeasure(); InvalidateVisual(); }
    protected override Size MeasureOverride(Size constraint)
    {
        var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14, Brushes.White, 1.0);
        return new Size(Math.Max(Primary ? 132 : 98, ft.Width + 50), Primary ? 42 : 36);
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return;
        if (!IsEnabled) dc.PushOpacity(0.42);
        bool pressed = IsPressed, hot = IsMouseOver || IsKeyboardFocused;
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        void Add(double off, byte a, byte r, byte g, byte b) => bg.GradientStops.Add(new GradientStop(Color.FromArgb(a, r, g, b), off));
        if (Primary)
        {
            if (pressed) { Add(0, 245, 86, 181, 240); Add(0.48, 245, 28, 134, 214); Add(0.52, 245, 17, 108, 186); Add(1, 245, 10, 92, 165); }
            else if (hot) { Add(0, 255, 228, 249, 255); Add(0.47, 255, 120, 215, 252); Add(0.5, 255, 43, 164, 235); Add(1, 255, 10, 117, 199); }
            else { Add(0, 255, 206, 243, 255); Add(0.47, 255, 92, 197, 248); Add(0.5, 255, 29, 148, 226); Add(1, 255, 9, 106, 186); }
        }
        else
        {
            if (pressed) { Add(0, 130, 166, 228, 249); Add(0.5, 100, 88, 182, 233); Add(1, 88, 46, 138, 208); }
            else if (hot) { Add(0, 198, 236, 250, 255); Add(0.5, 136, 140, 216, 250); Add(1, 102, 68, 169, 232); }
            else { Add(0, 142, 226, 246, 255); Add(0.5, 82, 150, 215, 248); Add(1, 58, 88, 180, 236); }
        }
        var r = new Rect(0, 0, w, h); double rad = h / 2;
        dc.DrawRoundedRectangle(bg, null, r, rad, rad);
        var gl = new LinearGradientBrush(Color.FromArgb((byte)(Primary ? 96 : 82), 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
        dc.DrawRoundedRectangle(gl, null, new Rect(1.6, 1.3, w - 3.2, h * 0.49), Math.Max(1, rad - 1.5), Math.Max(1, rad - 1.5));
        var edge = new Pen(new SolidColorBrush(Color.FromArgb((byte)(pressed ? 145 : 232), 255, 255, 255)), 1.2);
        dc.DrawRoundedRectangle(null, edge, r, rad, rad);
        if (IsKeyboardFocused)
        {
            var fp = new Pen(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), 1.2) { DashStyle = new DashStyle(new[] { 1.5, 1.5 }, 0) };
            dc.DrawRoundedRectangle(null, fp, new Rect(3, 3, w - 6, h - 6), Math.Max(1, rad - 3), Math.Max(1, rad - 3));
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14, Brushes.White, dpi);
        var sh = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14, new SolidColorBrush(Color.FromArgb((byte)(Primary ? 150 : 125), 0, 25, 60)), dpi);
        var pt = new Point((w - ft.Width) / 2, (h - ft.Height) / 2 + (pressed ? 0.7 : 0));
        dc.DrawText(sh, new Point(pt.X, pt.Y + 1.1)); dc.DrawText(ft, pt);
        if (!IsEnabled) dc.Pop();
    }
}

sealed class StepDots : FrameworkElement
{
    public int Count = 5, Active;
    public StepDots() { Height = 14; IsHitTestVisible = false; }
    public void SetActive(int i) { Active = i; InvalidateVisual(); }
    protected override Size MeasureOverride(Size availableSize) => new(Count * 17, 14);
    protected override void OnRender(DrawingContext dc)
    {
        double gap = 17, start = (ActualWidth - (Count - 1) * gap) / 2, cy = ActualHeight / 2;
        for (int i = 0; i < Count; i++)
        {
            var c = Color.FromArgb((byte)(i == Active ? 255 : 105), 255, 255, 255); var b = new SolidColorBrush(c); b.Freeze();
            if (i == Active)
            {
                var glow = new SolidColorBrush(Color.FromArgb(70, 150, 232, 255)); glow.Freeze();
                dc.DrawRoundedRectangle(glow, null, new Rect(start - 3, cy - 6, 30, 12), 6, 6);
                dc.DrawRoundedRectangle(b, null, new Rect(start, cy - 3.4, 24, 6.8), 3.4, 3.4);
                start += 15;
            }
            else { dc.DrawEllipse(b, null, new Point(start + 3.4, cy), 3.2, 3.2); start += gap; }
        }
    }
}

sealed class AeroEmoji : FrameworkElement   // real colour emoji artwork for the Aero tour and the Library lists
{
    public readonly string Code; readonly double box;
    public AeroEmoji(string code, double size) { Code = code; box = size; Width = size; Height = size; IsHitTestVisible = false; Loaded += (_, _) => { Img.Changed += OnImg; InvalidateVisual(); }; Unloaded += (_, _) => Img.Changed -= OnImg; }
    void OnImg() => InvalidateVisual();
    protected override void OnRender(DrawingContext dc)
    {
        var img = Img.Get(Code);
        if (img != null) { dc.DrawImage(img, new Rect((ActualWidth - box) / 2, (ActualHeight - box) / 2, box, box)); return; }
        if (Img.Failed(Code)) { Outline.Draw(dc, Code, box * 0.75, new Point(0, 0), VisualTreeHelper.GetDpi(this).PixelsPerDip); return; }
        var b = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)); b.Freeze();
        dc.DrawEllipse(b, null, new Point(ActualWidth / 2, ActualHeight / 2), box * 0.28, box * 0.28);   // soft loading placeholder
    }
}

sealed class OnboardingWin : Window
{
    const int Steps = 6; const double WinW = 820, WinH = 590;
    readonly AeroBackdrop backdrop = new(); readonly Grid welcomeLayer = new(), stepLayer = new();
    readonly ScaleTransform welcomeScale = new(0.88, 0.88); readonly TranslateTransform welcomeSlide = new(), mainSlide = new(), orbFloat = new();
    readonly ContentControl stepHost = new(); readonly StepDots dots = new();
    readonly GlossButton backBtn = new("Back", false), nextBtn = new("Next", true), skipBtn = new("Skip tour", false);
    readonly DispatcherTimer welcomeTimer = new();
    int step = -1; bool animating, inSteps;

    public OnboardingWin()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Width = WinW; Height = WinH; WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; Title = "Welcome to Emoji Picker"; Icon = UiAssets.WindowIcon;
        FontFamily = new FontFamily("Segoe UI"); UseLayoutRounding = true; SnapsToDevicePixels = true; ShowInTaskbar = true;
        var frame = new Border { Margin = new Thickness(18), CornerRadius = new CornerRadius(22), Effect = new DropShadowEffect { Color = Color.FromRgb(2, 18, 42), BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = 0.6 } };
        var layers = new Grid(); layers.Children.Add(backdrop); frame.Child = layers; Content = frame;

        // Welcome card: glossy orb, big friendly greeting
        var orb = new AeroOrb { Width = 138, Height = 138, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = orbFloat, RenderTransformOrigin = new Point(0.5, 0.5), Effect = new DropShadowEffect { Color = Color.FromRgb(120, 229, 255), BlurRadius = 40, ShadowDepth = 0, Opacity = 0.7 } };
        var title = new TextBlock { Text = "Welcome", FontSize = 72, FontWeight = FontWeights.Light, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Effect = TextShadow(0.55, 20, 3) };
        var brand = new TextBlock { Text = "E M O J I   P I C K E R", FontSize = 16.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xF4, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Effect = TextShadow(0.4, 8, 1.5) };
        var lead = new TextBlock { Text = "Your emojis, one keystroke away.", FontSize = 18, FontStyle = FontStyles.Italic, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xF9, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0), Effect = TextShadow(0.4, 10, 1.5) };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(orb); stack.Children.Add(title); stack.Children.Add(brand); stack.Children.Add(lead);
        welcomeLayer.Background = Brushes.Transparent; welcomeLayer.RenderTransformOrigin = new Point(0.5, 0.5);
        welcomeLayer.RenderTransform = new TransformGroup { Children = { welcomeScale, welcomeSlide } }; welcomeLayer.Children.Add(stack); welcomeLayer.Opacity = 0;
        welcomeLayer.MouseLeftButtonUp += (_, _) => { if (!inSteps) BeginSteps(); };
        layers.Children.Add(welcomeLayer);

        // Tour steps
        stepLayer.Opacity = 0; stepLayer.Visibility = Visibility.Collapsed; stepLayer.Margin = new Thickness(56, 44, 56, 28);
        var sg = new Grid(); sg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); sg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        stepHost.VerticalAlignment = VerticalAlignment.Center; stepHost.HorizontalAlignment = HorizontalAlignment.Stretch; stepHost.MinHeight = 360; stepHost.RenderTransform = mainSlide;
        Grid.SetRow(stepHost, 0);
        var nav = new Grid { Margin = new Thickness(0, 6, 0, 0) }; nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); nav.ColumnDefinitions.Add(new ColumnDefinition()); nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        backBtn.HorizontalAlignment = HorizontalAlignment.Left; backBtn.VerticalAlignment = VerticalAlignment.Center; backBtn.Click += (_, _) => Back();
        nextBtn.HorizontalAlignment = HorizontalAlignment.Right; nextBtn.VerticalAlignment = VerticalAlignment.Center; nextBtn.Margin = new Thickness(0); nextBtn.Click += (_, _) => Advance();
        dots.VerticalAlignment = VerticalAlignment.Center; dots.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(dots, 1); Grid.SetColumn(nextBtn, 2); nav.Children.Add(backBtn); nav.Children.Add(dots); nav.Children.Add(nextBtn); Grid.SetRow(nav, 1);
        sg.Children.Add(stepHost); sg.Children.Add(nav); stepLayer.Children.Add(sg); layers.Children.Add(stepLayer);

        skipBtn.HorizontalAlignment = HorizontalAlignment.Right; skipBtn.VerticalAlignment = VerticalAlignment.Top; skipBtn.Margin = new Thickness(0, 48, 54, 0); skipBtn.Click += (_, _) => Close(); layers.Children.Add(skipBtn);
        Loaded += (_, _) => BeginWelcome();
        welcomeTimer.Tick += (_, _) => { welcomeTimer.Stop(); if (!inSteps) BeginSteps(); };
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) => welcomeTimer.Stop();
    }
    static DropShadowEffect TextShadow(double opacity, double blur, double depth) => new() { Color = Color.FromRgb(0, 18, 48), BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
    void BeginWelcome()
    {
        welcomeScale.ScaleX = 0.88; welcomeScale.ScaleY = 0.88; welcomeSlide.Y = 20; welcomeLayer.Opacity = 0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        welcomeLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(850)) { EasingFunction = ease });
        var pop = new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(950)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 } };
        welcomeScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop); welcomeScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop.Clone());
        welcomeSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(900)) { EasingFunction = ease });
        orbFloat.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -9, TimeSpan.FromMilliseconds(1800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        welcomeTimer.Interval = TimeSpan.FromMilliseconds(2800); welcomeTimer.Start();
    }
    void BeginSteps()
    {
        if (inSteps) return; inSteps = true; welcomeTimer.Stop();
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn };
        var shrink = new DoubleAnimation(1, 0.92, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn };
        var lift = new DoubleAnimation(0, -16, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn };
        fade.Completed += (_, _) =>
        {
            welcomeLayer.Visibility = Visibility.Collapsed; orbFloat.BeginAnimation(TranslateTransform.YProperty, null);
            stepLayer.Opacity = 1; stepLayer.Visibility = Visibility.Visible; step = 0; SwapStep(0); AnimateIn(true);
        };
        welcomeLayer.BeginAnimation(OpacityProperty, fade); welcomeScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink); welcomeScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink.Clone()); welcomeSlide.BeginAnimation(TranslateTransform.YProperty, lift);
    }
    void SwapStep(int i)
    {
        stepHost.Content = BuildStep(i); nextBtn.SetLabel(i == Steps - 1 ? "Open Settings" : "Next"); backBtn.Visibility = i > 0 ? Visibility.Visible : Visibility.Collapsed; dots.SetActive(i);
    }
    void AnimateIn(bool forward)
    {
        animating = true; mainSlide.X = forward ? 28 : -28;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease };
        fade.Completed += (_, _) => animating = false;
        stepHost.BeginAnimation(OpacityProperty, fade); mainSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 28 : -28, 0, TimeSpan.FromMilliseconds(440)) { EasingFunction = ease });
    }
    void GoTo(int target, bool forward)
    {
        if (animating) return; animating = true;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        fade.Completed += (_, _) => { step = target; SwapStep(target); AnimateIn(forward); };
        stepHost.BeginAnimation(OpacityProperty, fade); mainSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, forward ? -24 : 24, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
    }
    void Advance()
    {
        if (!inSteps) { BeginSteps(); return; }
        if (animating) return;
        if (step >= Steps - 1) { Close(); return; }
        GoTo(step + 1, true);
    }
    void Back()
    {
        if (!inSteps || animating || step <= 0) return;
        GoTo(step - 1, false);
    }
    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (!inSteps)
        {
            if (e.Key == Key.Enter || e.Key == Key.Space || e.Key == Key.Right) { BeginSteps(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Right) { Advance(); e.Handled = true; }
        else if (e.Key == Key.Left) { Back(); e.Handled = true; }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { Advance(); e.Handled = true; }
    }

    FrameworkElement BuildStep(int i)
    {
        (string title, string body)[] copy =
        {
            ("Open it anywhere", "Press " + Hotkey.Label(Program.S.hotkeyMods, Program.S.hotkeyKey) + " in any app to call up your emojis. The picker floats above your work without stealing focus."),
            ("Type. Pick. Press Enter.", "Start typing to search, move with the arrow keys, and press Enter to insert. Esc closes the picker."),
            ("Hold for more", "Long-press an emoji with the mouse, or hold Enter, to reveal its skin tones and variants. Prefer it simple? Set a default tone or switch the popup off in Settings."),
            ("Keep the good ones close", "Right-click an emoji, or press Insert, to add it to Favorites. Pin and reorder them in Settings, and your most-used emojis will rise in Recently Used."),
            ("Make it yours", "Give the picker a look that fits your mood — warm glow or cool glass. Choose a theme, emoji style and size, or design your own in the Theme Editor."),
            ("Keep it simple, or stay fancy.", "Prefer a clean, classic menu? Or want Settings to match this glassy tour? Choose either — you can switch anytime in Settings → Appearance → Settings Theme."),
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var visual = BuildVisual(i); visual.HorizontalAlignment = HorizontalAlignment.Center; visual.Margin = new Thickness(0, 0, 0, 20); stack.Children.Add(visual);
        stack.Children.Add(new TextBlock { Text = copy[i].title, FontSize = 38, FontWeight = FontWeights.Light, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Effect = TextShadow(0.5, 16, 2.5) });
        stack.Children.Add(new TextBlock { Text = copy[i].body, FontSize = 17, Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xF7, 0xFF)), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 620, LineHeight = 26, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Effect = TextShadow(0.42, 10, 1.5) });
        return stack;
    }
    static Border KeyCap(string text, double minWidth)
    {
        var b = new Border { MinWidth = minWidth, Height = 50, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, Effect = new DropShadowEffect { Color = Color.FromRgb(1, 22, 52), BlurRadius = 12, ShadowDepth = 4, Direction = 270, Opacity = 0.45 } };
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 255), 0)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(238, 250, 255), 0.48)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(182, 224, 247), 0.52)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(205, 235, 251), 1));
        b.Background = bg; b.Child = new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(10, 62, 108)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; return b;
    }
    static FrameworkElement BuildVisual(int i)
    {
        if (i == 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var hp = Hotkey.Parts(Program.S.hotkeyMods, Program.S.hotkeyKey);
            for (int j = 0; j < hp.Length; j++) { if (j > 0) row.Children.Add(new TextBlock { Text = "+", FontSize = 30, FontWeight = FontWeights.Light, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 11, 0), Effect = TextShadow(0.45, 8, 1.5) }); row.Children.Add(KeyCap(hp[j], hp[j].Length <= 2 ? 56 : 76)); }
            return row;
        }
        if (i == 1)
        {
            var text = new TextBlock { Text = "heart", FontSize = 21, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var caret = new Border { Width = 2.2, Height = 26, Background = new SolidColorBrush(Color.FromRgb(0x8F, 0xE8, 0xFF)), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(1) };
            caret.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(530)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; content.Children.Add(text); content.Children.Add(caret);
            var field = new Border { Width = 440, Height = 54, CornerRadius = new CornerRadius(27), Padding = new Thickness(24, 0, 24, 0), Child = content, BorderThickness = new Thickness(1.2), BorderBrush = new SolidColorBrush(Color.FromArgb(185, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(158, 255, 255, 255), Color.FromArgb(46, 255, 255, 255), 90), Effect = TextShadow(0.34, 18, 4) };
            var results = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            foreach (var code in new[] { "❤️", "😍", "💖", "💘", "💝" }) results.Children.Add(new AeroEmoji(code, 33) { Margin = new Thickness(6, 0, 6, 0) });
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; stack.Children.Add(field); stack.Children.Add(results); return stack;
        }
        if (i == 2)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            string[] hands = { "👋", "👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿" };
            for (int k = 0; k < hands.Length; k++)
            {
                bool sel = k == 2;
                var cell = new Border { Width = 47, Height = 47, CornerRadius = new CornerRadius(12), Margin = new Thickness(3, 0, 3, 0), BorderThickness = new Thickness(1.5), Background = sel ? new SolidColorBrush(Color.FromArgb(125, 80, 175, 255)) : Brushes.Transparent, BorderBrush = sel ? new SolidColorBrush(Color.FromArgb(225, 195, 237, 255)) : Brushes.Transparent };
                cell.Child = new AeroEmoji(hands[k], 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(cell);
            }
            var box = new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(17), Padding = new Thickness(10), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(135, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(220, 20, 28, 44), Color.FromArgb(205, 8, 13, 27), 90), Effect = TextShadow(0.48, 22, 4) };
            var caption = new TextBlock { Text = "long-press with the mouse   ·   or hold Enter", FontSize = 13.5, Foreground = new SolidColorBrush(Color.FromArgb(215, 223, 245, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 13, 0, 0) };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; stack.Children.Add(box); stack.Children.Add(caption); return stack;
        }
        if (i == 3)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            string[] picks = { "😂", "❤️", "👍", "🔥", "🥳" };
            var gold = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D));
            for (int k = 0; k < picks.Length; k++)
            {
                var cell = new Grid { Width = 60, Height = 60, Margin = new Thickness(5, 0, 5, 0) };
                var tile = new Border { CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(125, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(112, 255, 255, 255), Color.FromArgb(34, 255, 255, 255), 90), Effect = TextShadow(0.32, 14, 3) };
                cell.Children.Add(tile);
                cell.Children.Add(new AeroEmoji(picks[k], 34) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                cell.Children.Add(new TextBlock { Text = "★", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 15, Foreground = gold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 5, 0) });
                if (k == 0) cell.Children.Add(new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Background = gold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) });
                row.Children.Add(cell);
            }
            return row;
        }
        if (i == 4) return TourArt.PickerPair(190);
        return TourArt.SettingsPair(160);
    }
}

// ───────────────────────── Clear-glass onboarding (modern Apple-like frosted glass) ─────────────────────────
static class UiAssets
{
    static readonly Lazy<ImageSource?> orb = new(() => Load("orb-glass.png")), titleArt = new(() => Load("title-wordmark.png")), aboutArt = new(() => Load("about-orb.png"));
    static readonly Lazy<ImageSource?> pickerWarm = new(() => Load("onboarding-picker-warm.png")), pickerCool = new(() => Load("onboarding-picker-cool.png")), settingsGlass = new(() => Load("onboarding-settings-glass.png")), settingsClassic = new(() => Load("onboarding-settings-classic.png"));
    static readonly Lazy<ImageSource?> appIcon = new(() =>
    {
        try { var p = Path.Combine(AppContext.BaseDirectory, "assets", "tray-icon.ico"); if (!File.Exists(p)) return null; using var ico = new System.Drawing.Icon(p, new System.Drawing.Size(32, 32)); var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32)); src.Freeze(); return src; }
        catch { return null; }
    });
    public static ImageSource? Orb => orb.Value; public static ImageSource? TitleArt => titleArt.Value; public static ImageSource? AboutArt => aboutArt.Value; public static ImageSource? WindowIcon => appIcon.Value;
    public static ImageSource? PickerWarm => pickerWarm.Value; public static ImageSource? PickerCool => pickerCool.Value; public static ImageSource? SettingsGlass => settingsGlass.Value; public static ImageSource? SettingsClassic => settingsClassic.Value;
    static ImageSource? Load(string name)
    {
        try { var p = Path.Combine(AppContext.BaseDirectory, "assets", name); if (!File.Exists(p)) return null; var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(p, UriKind.Absolute); bi.EndInit(); bi.Freeze(); return bi; } catch { return null; }
    }
}

// Shared artwork for the last two tour slides: rounded, softly shadowed screenshot cards built from the supplied captures.
static class TourArt
{
    static Border Shot(ImageSource? source, double width, double height, double radius)
    {
        var b = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(88, 255, 255, 255)), SnapsToDevicePixels = true, UseLayoutRounding = true, Effect = new DropShadowEffect { Color = Color.FromRgb(0, 6, 18), BlurRadius = 24, ShadowDepth = 7, Direction = 270, Opacity = 0.45 } };
        if (source != null) b.Background = new ImageBrush(source) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        else b.Background = new SolidColorBrush(Color.FromArgb(50, 0, 0, 0));
        RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
        return b;
    }
    static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(242, 246, 250, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
        Effect = new DropShadowEffect { Color = Color.FromRgb(0, 6, 18), BlurRadius = 8, ShadowDepth = 1.5, Direction = 270, Opacity = 0.8 }
    };
    public static FrameworkElement PickerPair(double height)
    {
        double width = height * 403.0 / 368.0; var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var a = Shot(UiAssets.PickerWarm, width, height, 11); a.Margin = new Thickness(6, 0, 6, 0); row.Children.Add(a);
        var b = Shot(UiAssets.PickerCool, width, height, 11); b.Margin = new Thickness(6, 0, 6, 0); row.Children.Add(b);
        return row;
    }
    public static FrameworkElement SettingsPair(double height)
    {
        double width = height * 490.0 / 332.0; var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var classic = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(7, 0, 7, 0) }; classic.Children.Add(Shot(UiAssets.SettingsClassic, width, height, 9)); classic.Children.Add(Caption("Classic · simple"));
        var glass = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(7, 0, 7, 0) }; glass.Children.Add(Shot(UiAssets.SettingsGlass, width, height, 9)); glass.Children.Add(Caption("Glass · fancy"));
        row.Children.Add(classic); row.Children.Add(glass); return row;
    }
}

// Resolve the first actually installed family from a comma-separated preference list. This prevents WPF from caching a
// typeface that later disappears (e.g. a temporarily activated FontBase font); unknown names safely fall back to Segoe UI.
static class UiFonts
{
    static readonly string[] installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToArray();
    static string fontError = "";
    static readonly Lazy<FontFamily?> bundled = new(() =>
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "assets", "fonts");
            if (!Directory.Exists(dir)) { fontError = "Font folder missing: " + dir; return null; }
            var f = new FontFamily(new Uri(dir + Path.DirectorySeparatorChar, UriKind.Absolute), "./#Inter Display");
            var probe = new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); if (probe.TryGetGlyphTypeface(out _)) return f;
            fontError = "Inter Display faces were not found in " + dir;
        }
        catch (Exception ex) { fontError = ex.GetType().Name + ": " + ex.Message; }
        return null;
    });
    public static string FontDiagnostic => fontError;
    public static FontFamily Display => bundled.Value ?? new FontFamily("Segoe UI");   // Inter Display Regular + SemiBold ship in assets/fonts (SIL OFL)
    public static string Resolve(string? preference, string fallback = "Segoe UI")
    {
        foreach (var raw in (preference ?? "").Split(','))
        {
            var want = raw.Trim(); if (want.Length == 0) continue;
            var hit = installed.FirstOrDefault(n => string.Equals(n, want, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        return fallback;
    }
}

sealed class LiquidBackdrop : FrameworkElement
{
    readonly Settings s; readonly bool internalBg, forSettings; readonly Stopwatch clock = Stopwatch.StartNew(); bool hooked;
    struct Star { public double X, R, Arm, Depth, Phase, TwinkleSpeed, TwinklePhase; public Brush Fill; }
    readonly Star[] stars;
    static readonly Brush GlowBrush = MakeGlow();
    static Brush MakeGlow()
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(170, 255, 255, 255), 0)); b.GradientStops.Add(new GradientStop(Color.FromArgb(60, 214, 240, 255), 0.34)); b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 190, 230, 255), 1)); b.Freeze(); return b;
    }
    static Brush StarBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public LiquidBackdrop(Settings cfg, bool preview, bool forSettings = false)
    {
        s = cfg; internalBg = preview || s.obEngine == "aurora"; this.forSettings = forSettings; IsHitTestVisible = false;
        var rng = new Random(7331); var list = new List<Star>();
        Color[] palette = { Color.FromRgb(255, 255, 255), Color.FromRgb(255, 255, 255), Color.FromRgb(214, 240, 255), Color.FromRgb(180, 235, 255), Color.FromRgb(204, 246, 255), Color.FromRgb(255, 236, 196), Color.FromRgb(255, 214, 233) };
        // Settings gets the same veil and gloss as the onboarding but never any stars and no per-frame animation.
        // The onboarding keeps the stars and its animation exactly as before (forSettings is false there).
        int count = forSettings ? 0 : (int)Math.Clamp(s.obStarAmount, 8, 160);
        for (int i = 0; i < count; i++)
        {
            double depth = 0.25 + Math.Pow(rng.NextDouble(), 1.7) * 0.75;   // mostly small distant stars with a few larger foreground sparkles
            list.Add(new Star { X = rng.NextDouble(), R = rng.NextDouble(), Arm = (0.48 + rng.NextDouble() * 0.9) * depth, Depth = depth, Phase = rng.NextDouble(), TwinkleSpeed = 0.65 + rng.NextDouble() * 1.9, TwinklePhase = rng.NextDouble() * Math.PI * 2, Fill = StarBrush(palette[rng.Next(palette.Length)]) });
        }
        stars = list.ToArray();
        Loaded += (_, _) => { if (!forSettings && !hooked) { CompositionTarget.Rendering += OnFrame; hooked = true; } InvalidateVisual(); };
        Unloaded += (_, _) => { if (hooked) { CompositionTarget.Rendering -= OnFrame; hooked = false; } };
    }
    void OnFrame(object? sender, EventArgs e) => InvalidateVisual();
    static void Glow(DrawingContext dc, Point c, double rx, double ry, byte a, Color col)
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(a, col.R, col.G, col.B), 0)); b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * 0.5), col.R, col.G, col.B), 0.44)); b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * 0.15), col.R, col.G, col.B), 0.76)); b.GradientStops.Add(new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1));
        b.Freeze(); dc.DrawEllipse(b, null, c, rx, ry);
    }
    void DrawAurora(DrawingContext dc, double w, double h, double t)
    {
        double sx = Math.Sin(t * 0.19), cx = Math.Cos(t * 0.16);
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(5, 10, 34), 0)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(20, 20, 76), 0.36)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(8, 45, 84), 0.72)); bg.GradientStops.Add(new GradientStop(Color.FromRgb(5, 12, 36), 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        Glow(dc, new Point(w * (0.20 + 0.03 * sx), h * (0.24 + 0.025 * cx)), w * 0.54, h * 0.72, 228, Color.FromRgb(42, 124, 255));
        Glow(dc, new Point(w * (0.82 + 0.025 * cx), h * (0.20 + 0.035 * sx)), w * 0.48, h * 0.68, 208, Color.FromRgb(189, 72, 255));
        Glow(dc, new Point(w * (0.74 - 0.035 * sx), h * (0.82 + 0.025 * cx)), w * 0.50, h * 0.62, 190, Color.FromRgb(255, 63, 130));
        Glow(dc, new Point(w * (0.18 + 0.025 * cx), h * 0.88), w * 0.44, h * 0.56, 170, Color.FromRgb(26, 224, 189));
        Glow(dc, new Point(w * (0.52 - 0.025 * sx), h * (0.52 + 0.02 * cx)), w * 0.36, h * 0.45, 130, Color.FromRgb(68, 220, 255));
    }
    void DrawVeil(DrawingContext dc, double w, double h)
    {
        double m = Math.Clamp(s.obMilk, 0, 0.8); byte top = (byte)Math.Clamp(m * 255 * (internalBg ? 0.82 : 0.78), 0, 220), bot = (byte)Math.Clamp(m * 255 * (internalBg ? 1.05 : 0.95), 0, 235);
        var milk = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        milk.GradientStops.Add(new GradientStop(Color.FromArgb(top, 255, 255, 255), 0)); milk.GradientStops.Add(new GradientStop(Color.FromArgb((byte)((top + bot) / 2), 248, 252, 255), 0.5)); milk.GradientStops.Add(new GradientStop(Color.FromArgb(bot, 233, 244, 255), 1));
        dc.DrawRectangle(milk, null, new Rect(0, 0, w, h));
        Glow(dc, new Point(w * 0.16, h * 0.10), w * 0.50, h * 0.72, (byte)Math.Clamp(s.obGloss * 58, 0, 150), Color.FromRgb(120, 223, 255));
        Glow(dc, new Point(w * 0.88, h * 0.16), w * 0.44, h * 0.68, (byte)Math.Clamp(s.obGloss * 48, 0, 140), Color.FromRgb(206, 156, 255));
        Glow(dc, new Point(w * 0.78, h * 0.92), w * 0.42, h * 0.55, (byte)Math.Clamp(s.obGloss * 34, 0, 120), Color.FromRgb(255, 173, 195));
        byte sheenA = (byte)Math.Clamp(s.obGloss * 72, 0, 150); if (sheenA > 0) { var sheen = new LinearGradientBrush(Color.FromArgb(sheenA, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90); dc.DrawRectangle(sheen, null, new Rect(0, 0, w, h * 0.20)); }
    }
    void DrawStars(DrawingContext dc, double w, double h, double t)
    {
        if (forSettings || !s.obStarsOn) return; double baseSize = Math.Clamp(s.obStarSize, 2, 24), drift = Math.Clamp(s.obStarSpeed, 0, 3), freq = Math.Clamp(s.obStarTwinkle, 0.1, 3);
        foreach (var star in stars)
        {
            double cycle = (star.Phase + t * drift * 0.022 * (0.45 + star.Depth)) % 1; if (cycle < 0) cycle += 1;
            double y = h + 18 - cycle * (h + 36);
            double turb = Math.Clamp(s.obStarTurbulence, 0, 3);
            double x = star.X * w + turb * (Math.Sin(t * (0.32 + 0.4 * turb) * (0.6 + 0.4 * (1 - star.Depth)) + star.R * 19) * (8 + 26 * star.Depth) + Math.Sin(t * (0.75 + 0.55 * turb) + star.R * 41) * (2 + 3 * star.Depth));
            double wave = 0.5 + 0.5 * Math.Sin(t * star.TwinkleSpeed * freq * 1.7 + star.TwinklePhase);
            double pulse = 0.22 + 0.78 * Math.Pow(wave, 2.4), opacity = Math.Clamp(pulse * (0.42 + 0.58 * star.Depth), 0, 1);
            double arm = Math.Max(0.8, baseSize * star.Arm * (0.82 + 0.24 * pulse));
            dc.PushOpacity(opacity * 0.78); dc.DrawEllipse(GlowBrush, null, new Point(x, y), arm * 2.1, arm * 2.1); dc.Pop();
            // four-point sparkle with softly concave sides — reads as a star, not a bubble
            var geo = new StreamGeometry();
            using (var g = geo.Open()) { g.BeginFigure(new Point(x, y - arm), true, true); g.QuadraticBezierTo(new Point(x + arm * 0.12, y - arm * 0.12), new Point(x + arm, y), true, true); g.QuadraticBezierTo(new Point(x + arm * 0.12, y + arm * 0.12), new Point(x, y + arm), true, true); g.QuadraticBezierTo(new Point(x - arm * 0.12, y + arm * 0.12), new Point(x - arm, y), true, true); g.QuadraticBezierTo(new Point(x - arm * 0.12, y - arm * 0.12), new Point(x, y - arm), true, true); }
            dc.PushOpacity(opacity); dc.DrawGeometry(star.Fill, null, geo); dc.Pop();
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return; double t = clock.Elapsed.TotalSeconds;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), s.obCorner, s.obCorner));
        if (internalBg) DrawAurora(dc, w, h, t);
        DrawVeil(dc, w, h); DrawStars(dc, w, h, t);
        dc.Pop();
    }
}

// Pearlescent or ink glass lettering: gradient fill, inner caustics, gliding specular sweep and a multi-pass outline so it reads on dark or bright backdrops.
sealed class PearlText : FrameworkElement
{
    readonly Settings s; readonly string text; readonly double size; readonly bool animate, pearl; Typeface face; readonly Stopwatch clock = Stopwatch.StartNew(); bool hooked;
    public PearlText(string text, double size, Settings cfg, bool animateShine = false, bool alwaysPearl = false)
    {
        this.text = text; s = cfg; this.size = size; animate = animateShine; pearl = alwaysPearl || s.obTextMode != "ink";
        var fam = UiFonts.Display;   // bundled Inter Display (SIL OFL)
        var weight = s.obWeight == "Light" ? FontWeights.Light : s.obWeight == "Regular" ? FontWeights.Normal : s.obWeight == "Medium" ? FontWeights.Medium : s.obWeight == "Bold" ? FontWeights.Bold : FontWeights.SemiBold;
        face = new Typeface(fam, FontStyles.Normal, weight, FontStretches.Normal); IsHitTestVisible = false; SnapsToDevicePixels = true;
        Effect = new DropShadowEffect { Color = pearl ? Color.FromRgb(0, 6, 20) : Color.FromRgb(255, 255, 255), BlurRadius = Math.Max(8, size * 0.20), ShadowDepth = Math.Max(1.5, size * 0.035), Direction = 270, Opacity = Math.Clamp(0.28 + s.obOutline * 0.52, 0, 0.86) };
        if (animate && s.obGloss > 0.01) { Loaded += (_, _) => { if (!hooked) { CompositionTarget.Rendering += OnFrame; hooked = true; } InvalidateVisual(); }; Unloaded += (_, _) => { if (hooked) { CompositionTarget.Rendering -= OnFrame; hooked = false; } }; }
    }
    void OnFrame(object? sender, EventArgs e) => InvalidateVisual();
    static double Pad(double size) => size * 0.34;
    FormattedText Make(double ppd)
    {
        try { var ft = new FormattedText(text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, ppd); _ = ft.Width; return ft; }
        catch { face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal); return new(text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, ppd); }
    }
    protected override Size MeasureOverride(Size constraint) { var ft = Make(1.0); double pad = Pad(size); return new Size(Math.Ceiling(ft.Width + pad * 2), Math.Ceiling(ft.Height + pad * 2)); }
    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(text)) return; double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip, pad = Pad(size), t = clock.Elapsed.TotalSeconds;
        var ft = Make(ppd); var geo = ft.BuildGeometry(new Point(pad, pad)); double outline = Math.Clamp(s.obOutline, 0, 1);
        if (outline > 0.005)
        {
            Color halo = pearl ? Color.FromRgb(7, 29, 54) : Color.FromRgb(255, 255, 255);
            double[] widths = { size * 0.105 * outline, size * 0.072 * outline, size * 0.042 * outline }; byte[] alphas = pearl ? new byte[] { 42, 78, 128 } : new byte[] { 90, 145, 215 };
            for (int i = 0; i < widths.Length; i++)
            {
                double w = Math.Max(1.2, widths[i]); var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(alphas[i] * (0.45 + outline * 0.55)), halo.R, halo.G, halo.B)), w) { LineJoin = PenLineJoin.Round }; pen.Freeze(); dc.DrawGeometry(null, pen, geo);
            }
        }
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (pearl)
        {
            // semi-transparent icy glass: pearl at the top, cool mist at the bottom, background still shines through
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(250, 251, 253, 255), 0)); fill.GradientStops.Add(new GradientStop(Color.FromArgb(242, 236, 248, 255), 0.34)); fill.GradientStops.Add(new GradientStop(Color.FromArgb(232, 207, 236, 253), 0.68)); fill.GradientStops.Add(new GradientStop(Color.FromArgb(220, 178, 220, 248), 1));
        }
        else
        {
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(252, 36, 71, 112), 0)); fill.GradientStops.Add(new GradientStop(Color.FromArgb(252, 14, 44, 82), 0.48)); fill.GradientStops.Add(new GradientStop(Color.FromArgb(250, 6, 23, 48), 1));
        }
        dc.DrawGeometry(fill, null, geo);
        dc.PushClip(geo);
        // fake refraction: a soft spectral caustic inside the strokes plus light pooling near the lower edge
        if (pearl)
        {
            var spectral = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            spectral.GradientStops.Add(new GradientStop(Color.FromArgb(0, 120, 220, 255), 0)); spectral.GradientStops.Add(new GradientStop(Color.FromArgb(46, 113, 229, 255), 0.28)); spectral.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.47)); spectral.GradientStops.Add(new GradientStop(Color.FromArgb(38, 255, 178, 226), 0.68)); spectral.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.88));
            dc.DrawRectangle(spectral, null, new Rect(pad - size, pad - size, ft.Width + size * 2, ft.Height + size * 2));
        }
        var glowCol = pearl ? Color.FromRgb(225, 248, 255) : Color.FromRgb(170, 230, 255); byte ga = (byte)Math.Clamp(26 + s.obGloss * 110, 0, 150);
        var glow = new RadialGradientBrush(Color.FromArgb(ga, glowCol.R, glowCol.G, glowCol.B), Color.FromArgb(0, glowCol.R, glowCol.G, glowCol.B));
        dc.DrawEllipse(glow, null, new Point(pad + ft.Width * 0.62, pad + ft.Height * 0.92), ft.Width * 0.56, size * 0.50);
        if (animate && s.obGloss > 0.01)
        {
            double period = 6.4, ph = (t % period) / period, x = pad - size * 0.9 + ph * (ft.Width + size * 1.8);
            var band = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            band.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0)); band.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Clamp(s.obGloss * 215, 0, 235), 255, 255, 255), 0.5)); band.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            dc.PushTransform(new RotateTransform(-19, pad + ft.Width / 2, pad + ft.Height / 2)); dc.DrawRectangle(band, null, new Rect(x - size * 0.36, pad - size * 0.5, size * 0.72, ft.Height + size)); dc.Pop();
        }
        dc.Pop();
        // subtle polished edge on the glass letters themselves (independent of the optional outer window rim)
        var rim = new Pen(new SolidColorBrush(Color.FromArgb(pearl ? (byte)118 : (byte)72, 255, 255, 255)), Math.Max(0.8, size * 0.010)) { LineJoin = PenLineJoin.Round }; rim.Freeze(); dc.DrawGeometry(null, rim, geo);
    }
}

// Opaque, crisp supporting copy (tagline) rendered with the bundled open-licensed Inter Display font.
// A dark multi-pass outline plus optional translucent backing keeps it readable on pure white or busy bright backgrounds.
sealed class CrispText : FrameworkElement
{
    readonly Settings s; readonly string text; readonly double size; readonly Typeface face; readonly bool pearl;
    public CrispText(string text, double size, Settings cfg)
    {
        this.text = text; this.size = size; s = cfg; pearl = s.obTextMode != "ink";
        face = new Typeface(UiFonts.Display, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); IsHitTestVisible = false; SnapsToDevicePixels = true;
        Effect = new DropShadowEffect { Color = pearl ? Color.FromRgb(0, 6, 18) : Color.FromRgb(255, 255, 255), BlurRadius = 7, ShadowDepth = 1.6, Direction = 270, Opacity = pearl ? 0.9 : 0.85 };
    }
    static double Pad(double size) => Math.Max(6, size * 0.36);
    FormattedText Make(double ppd) { var ft = new FormattedText(text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, ppd); _ = ft.Width; return ft; }
    protected override Size MeasureOverride(Size constraint) { var ft = Make(1.0); double pad = Pad(size); return new Size(Math.Ceiling(ft.Width + pad * 2), Math.Ceiling(ft.Height + pad * 2)); }
    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrWhiteSpace(text)) return; double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip, pad = Pad(size); var ft = Make(ppd); var geo = ft.BuildGeometry(new Point(pad, pad));
        Color halo = pearl ? Color.FromRgb(2, 10, 24) : Color.FromRgb(255, 255, 255); double k = Math.Max(0.8, s.obOutline);
        double[] widths = { size * 0.135 * k, size * 0.095 * k, size * 0.060 * k }; byte[] alphas = pearl ? new byte[] { 90, 145, 220 } : new byte[] { 110, 170, 230 };
        for (int i = 0; i < widths.Length; i++) { var pen = new Pen(new SolidColorBrush(Color.FromArgb(alphas[i], halo.R, halo.G, halo.B)), Math.Max(1.0, widths[i])) { LineJoin = PenLineJoin.Round }; pen.Freeze(); dc.DrawGeometry(null, pen, geo); }
        // Solid opaque fill: no transparency over the underlying backdrop, so the wording never washes out.
        Color c = pearl ? Color.FromRgb(248, 251, 255) : Color.FromRgb(10, 28, 52); dc.DrawGeometry(new SolidColorBrush(c), null, geo);
    }
}

sealed class GlassPillButton : Button
{
    public string Label { get; private set; } public bool Primary { get; }
    static readonly Typeface Face = new(UiFonts.Display, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public GlassPillButton(string label, bool primary = false)
    {
        Label = label; Primary = primary; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        Template = new ControlTemplate(typeof(Button)); FocusVisualStyle = null;   // no stock WPF chrome / square hover rectangle: everything is drawn by OnRender
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Effect = new DropShadowEffect { Color = Color.FromRgb(0, 6, 16), BlurRadius = primary ? 20 : 16, ShadowDepth = primary ? 5 : 3, Direction = 270, Opacity = primary ? 0.44 : 0.34 };
        MouseEnter += (_, _) => InvalidateVisual(); MouseLeave += (_, _) => InvalidateVisual(); IsEnabledChanged += (_, _) => InvalidateVisual(); Click += (_, _) => InvalidateVisual();
        PreviewMouseLeftButtonDown += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual)); PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
    }
    public void SetLabel(string text) { if (text == Label) return; Label = text; InvalidateMeasure(); InvalidateVisual(); }
    protected override Size MeasureOverride(Size constraint) { var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14.5, Brushes.White, 1.0); return new Size(Math.Max(Primary ? 138 : 98, ft.Width + 58), Primary ? 45 : 38); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return; if (!IsEnabled) dc.PushOpacity(0.42);
        // Flat, colourless frosted-glass pills: one solid translucent fill, a hairline rim, no gradient/gloss layers and no dotted focus rectangle.
        bool pressed = IsPressed, hot = IsMouseOver; byte fa = Primary ? (byte)(pressed ? 72 : hot ? 112 : 84) : (byte)(pressed ? 44 : hot ? 80 : 54);
        var fill = new SolidColorBrush(Color.FromArgb(fa, 24, 29, 38)); var r = new Rect(0, 0, w, h); double rad = h / 2; dc.DrawRoundedRectangle(fill, null, r, rad, rad);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(Primary ? (byte)(pressed ? 125 : hot ? 210 : 168) : (byte)(pressed ? 90 : hot ? 150 : 112), 255, 255, 255)), Primary ? 1.15 : 1.0); dc.DrawRoundedRectangle(null, edge, r, rad, rad);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14.5, Brushes.White, dpi); var sh = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 14.5, new SolidColorBrush(Color.FromArgb(155, 0, 6, 16)), dpi);
        var pt = new Point((w - ft.Width) / 2, (h - ft.Height) / 2 + (pressed ? 0.5 : 0)); dc.DrawText(sh, new Point(pt.X, pt.Y + 1.0)); dc.DrawText(ft, pt); if (!IsEnabled) dc.Pop();
    }
}

// ───────────────────────── Glass Settings controls (v5.1+, refined in v5.2): the onboarding's frosted, pearl-on-glass language ─────────────────────────
// Custom drawn buttons/tabs reuse the onboarding's pale rim, dark translucent fill and Inter Display. The templates below
// restyle the stock WPF inputs (checkbox, combo box, slider, text box) so Settings keeps every existing behaviour.
static class GlassUi
{
    public static readonly SolidColorBrush Text = Solid(0xF2, 0xF7, 0xFF), Soft = Solid(0xD7, 0xE5, 0xFF), Accent = Solid(0x7C, 0xC4, 0xFF), Invalid = Solid(0xFF, 0x8A, 0x9C);
    public static readonly SolidColorBrush FieldEdge = Argb(0x59, 0xFF, 0xFF, 0xFF);
    static SolidColorBrush Solid(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    static SolidColorBrush Argb(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    static ControlTemplate T(string xaml) => (ControlTemplate)XamlReader.Parse(xaml);
    const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    public static readonly ControlTemplate CheckBoxTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type CheckBox}">
  <Grid Background="Transparent">
    <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
    <Border x:Name="Box" Width="17" Height="17" CornerRadius="5" Background="#26FFFFFF" BorderBrush="#66FFFFFF" BorderThickness="1.2" VerticalAlignment="Top" Margin="0,2,0,0">
      <Path x:Name="Mark" Data="M 3.5 8.5 L 6.8 11.6 L 12.4 4.8" Stroke="#FFFFFFFF" StrokeThickness="1.9" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Visibility="Collapsed"/>
    </Border>
    <ContentPresenter Grid.Column="1" Margin="9,0,0,0" VerticalAlignment="Center" RecognizesAccessKey="True"/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="#C8FFFFFF"/></Trigger>
    <Trigger Property="IsChecked" Value="True">
      <Setter TargetName="Box" Property="Background" Value="#D22F7DFF"/>
      <Setter TargetName="Box" Property="BorderBrush" Value="#FF9EC8FF"/>
      <Setter TargetName="Mark" Property="Visibility" Value="Visible"/>
    </Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""".Replace("__NS__", Ns));

    public static readonly ControlTemplate TextBoxTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type TextBox}">
  <Border x:Name="Bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="8" SnapsToDevicePixels="True">
    <ScrollViewer x:Name="PART_ContentHost" Margin="9,4,9,4" VerticalAlignment="Center" Focusable="False" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden" Background="Transparent"/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property="IsKeyboardFocused" Value="True">
      <Setter TargetName="Bd" Property="BorderBrush" Value="#CC7CC4FF"/>
      <Setter TargetName="Bd" Property="Background" Value="#1FFFFFFF"/>
    </Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.5"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""".Replace("__NS__", Ns));

    public static readonly ControlTemplate SliderTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type Slider}">
  <Grid Height="24" Background="Transparent">
    <Border Height="4" CornerRadius="2" Background="#33FFFFFF" VerticalAlignment="Center"/>
    <Track x:Name="PART_Track" VerticalAlignment="Center">
      <Track.DecreaseRepeatButton>
        <RepeatButton Command="{x:Static Slider.DecreaseLarge}" Focusable="False">
          <RepeatButton.Template>
            <ControlTemplate TargetType="{x:Type RepeatButton}">
              <Border Height="4" CornerRadius="2" Background="#D06EBBFF"/>
            </ControlTemplate>
          </RepeatButton.Template>
        </RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command="{x:Static Slider.IncreaseLarge}" Focusable="False">
          <RepeatButton.Template>
            <ControlTemplate TargetType="{x:Type RepeatButton}"><Border Height="4" Background="Transparent"/></ControlTemplate>
          </RepeatButton.Template>
        </RepeatButton>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb Width="14" Height="14">
          <Thumb.Template>
            <ControlTemplate TargetType="{x:Type Thumb}">
              <Ellipse x:Name="El" Fill="#FFF2F8FF" Stroke="#FF4C9BFF" StrokeThickness="1.6"/>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="El" Property="Fill" Value="#FFFFFFFF"/></Trigger>
                <Trigger Property="IsDragging" Value="True"><Setter TargetName="El" Property="Fill" Value="#FFD9ECFF"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>
""".Replace("__NS__", Ns));

    public static readonly ControlTemplate ComboBoxTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type ComboBox}">
  <Grid x:Name="TemplateRoot" SnapsToDevicePixels="True">
    <ToggleButton x:Name="ToggleButton" Focusable="False" ClickMode="Press"
                  IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
      <ToggleButton.Template>
        <ControlTemplate TargetType="{x:Type ToggleButton}">
          <Border x:Name="Bd" Background="#26FFFFFF" BorderBrush="#59FFFFFF" BorderThickness="1" CornerRadius="9">
            <Path HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,12,0" Data="M 0 0 L 4 4 L 8 0" Stroke="#D9FFFFFF" StrokeThickness="1.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background" Value="#38FFFFFF"/></Trigger>
            <Trigger Property="IsChecked" Value="True"><Setter TargetName="Bd" Property="Background" Value="#3DFFFFFF"/><Setter TargetName="Bd" Property="BorderBrush" Value="#997CC4FF"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter x:Name="ContentSite" IsHitTestVisible="False"
                      Content="{TemplateBinding SelectionBoxItem}"
                      ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                      ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}"
                      Margin="12,5,32,5" VerticalAlignment="Center" HorizontalAlignment="Left"/>
    <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade"
           IsOpen="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
      <Border Background="#FA141D2E" BorderBrush="#66FFFFFF" BorderThickness="1" CornerRadius="10" Padding="4"
              MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}">
        <Border.Effect><DropShadowEffect Color="#000810" BlurRadius="22" ShadowDepth="5" Direction="270" Opacity="0.5"/></Border.Effect>
        <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Focusable="False" MaxHeight="250">
          <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained" SnapsToDevicePixels="True"/>
        </ScrollViewer>
      </Border>
    </Popup>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""".Replace("__NS__", Ns));

    public static readonly ControlTemplate ComboBoxItemTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type ComboBoxItem}">
  <Border x:Name="Bd" CornerRadius="7" Padding="{TemplateBinding Padding}" Background="Transparent" SnapsToDevicePixels="True">
    <ContentPresenter VerticalAlignment="Center"/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Bd" Property="Background" Value="#2BFFFFFF"/></Trigger>
    <Trigger Property="IsSelected" Value="True"><Setter TargetName="Bd" Property="Background" Value="#4D3C8FFF"/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>
""".Replace("__NS__", Ns));

    public static readonly ControlTemplate TabControlTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type TabControl}">
  <Grid>
    <ItemsPresenter x:Name="HeaderPanel" Height="0" ClipToBounds="True" IsHitTestVisible="False" Focusable="False"/>
    <ContentPresenter x:Name="PART_SelectedContentHost" ContentSource="SelectedContent" SnapsToDevicePixels="True"/>
  </Grid>
</ControlTemplate>
""".Replace("__NS__", Ns));

    // Slim frosted scrollbar (vertical; horizontal scrolling is disabled throughout Settings).
    public static readonly ControlTemplate ScrollBarTemplate = T("""
<ControlTemplate __NS__ TargetType="{x:Type ScrollBar}">
  <Grid Background="Transparent">
    <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="Vertical">
      <Track.DecreaseRepeatButton>
        <RepeatButton Command="{x:Static ScrollBar.PageUpCommand}" Focusable="False">
          <RepeatButton.Template><ControlTemplate TargetType="{x:Type RepeatButton}"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command="{x:Static ScrollBar.PageDownCommand}" Focusable="False">
          <RepeatButton.Template><ControlTemplate TargetType="{x:Type RepeatButton}"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb MinHeight="28">
          <Thumb.Template>
            <ControlTemplate TargetType="{x:Type Thumb}">
              <Border x:Name="ThumbBd" Margin="3,2" CornerRadius="3" Background="#52FFFFFF"/>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="ThumbBd" Property="Background" Value="#8CFFFFFF"/></Trigger>
                <Trigger Property="IsDragging" Value="True"><Setter TargetName="ThumbBd" Property="Background" Value="#B8FFFFFF"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>
""".Replace("__NS__", Ns));

    static Style? comboItem;
    public static Style ComboItemStyle
    {
        get
        {
            if (comboItem != null) return comboItem;
            var st = new Style(typeof(ComboBoxItem));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, UiFonts.Display));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)));
            st.Setters.Add(new Setter(Control.TemplateProperty, ComboBoxItemTemplate));
            st.Seal(); return comboItem = st;
        }
    }
}

// Compact hand-drawn frosted pill used for every Settings button (the onboarding buttons use GlassPillButton's larger sizing).
sealed class GlassButton : Button
{
    public string Label { get; private set; }
    public bool Primary { get; }
    readonly bool compact;
    static readonly Typeface Face = new(UiFonts.Display, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public GlassButton(string label, Action? click = null, bool primary = false, bool compact = false)
    {
        Label = label; Primary = primary; this.compact = compact; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        System.Windows.Automation.AutomationProperties.SetName(this, label);
        Template = new ControlTemplate(typeof(Button)); FocusVisualStyle = null; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        if (click != null) Click += (_, _) => click();
        MouseEnter += (_, _) => InvalidateVisual(); MouseLeave += (_, _) => InvalidateVisual(); IsEnabledChanged += (_, _) => InvalidateVisual(); Click += (_, _) => InvalidateVisual();
        PreviewMouseLeftButtonDown += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual)); PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
    }
    double TextSize => compact ? 11.5 : 12.5;
    protected override Size MeasureOverride(Size constraint)
    {
        var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, TextSize, Brushes.White, 1.0);
        return new Size(Math.Ceiling(ft.Width + (compact ? 18 : 28)), compact ? 24 : 30);
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return; if (!IsEnabled) dc.PushOpacity(0.4);
        bool pressed = IsPressed, hot = IsMouseOver; var r = new Rect(0, 0, w, h); double rad = h / 2;
        byte fa = Primary ? (byte)(pressed ? 96 : hot ? 132 : 104) : (byte)(pressed ? 58 : hot ? 58 : 32);
        Color fill = Primary ? Color.FromArgb(fa, 54, 132, 255) : Color.FromArgb(fa, 255, 255, 255);
        dc.DrawRoundedRectangle(new SolidColorBrush(fill), null, r, rad, rad);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(Primary ? (byte)(hot ? 230 : 175) : (byte)(hot ? 172 : 92), 255, 255, 255)), Primary ? 1.15 : 1.0);
        dc.DrawRoundedRectangle(null, edge, r, rad, rad);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, TextSize, Brushes.White, dpi);
        var sh = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, TextSize, new SolidColorBrush(Color.FromArgb(140, 0, 6, 16)), dpi);
        var pt = new Point((w - ft.Width) / 2, (h - ft.Height) / 2 + (pressed ? 0.5 : 0)); dc.DrawText(sh, new Point(pt.X, pt.Y + 1)); dc.DrawText(ft, pt);
        if (!IsEnabled) dc.Pop();
    }
}

// HSV colour square + hue slider for the Theme Editor's colour picker (no external dependencies; pure WPF drawing).
sealed class ColorSpectrum : FrameworkElement
{
    enum DragKind { None, SatVal, Hue }
    double hue = 210, sat = 0.7, val = 0.9; DragKind drag;
    const double HueH = 14, Gap = 9;
    public event Action<Color>? ColorChanged;
    public ColorSpectrum() { Width = 252; Height = 178; Cursor = Cursors.Cross; Focusable = false; SnapsToDevicePixels = true; }
    double SqH => Math.Max(1, ActualHeight - HueH - Gap);
    public Color Current => FromHsv(hue, sat, val);
    static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360; s = Math.Clamp(s, 0, 1); v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs((h / 60.0) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
    static void ToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min; h = 0;
        if (d > 1e-9) { if (max == r) h = 60 * (((g - b) / d) % 6); else if (max == g) h = 60 * (((b - r) / d) + 2); else h = 60 * (((r - g) / d) + 4); if (h < 0) h += 360; }
        s = max <= 0 ? 0 : d / max; v = max;
    }
    public void SetColor(Color c) { ToHsv(c, out var h, out var s, out var v); if (s > 0.0001 && v > 0.0001) hue = h; sat = s; val = v; InvalidateVisual(); }
    void UpdatePoint(Point p)
    {
        if (drag == DragKind.Hue) hue = Math.Clamp(p.X / Math.Max(1, ActualWidth), 0, 1) * 360;
        else if (drag == DragKind.SatVal) { sat = Math.Clamp(p.X / Math.Max(1, ActualWidth), 0, 1); val = Math.Clamp(1 - p.Y / SqH, 0, 1); }
        else return;
        InvalidateVisual(); ColorChanged?.Invoke(Current);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); var p = e.GetPosition(this);
        if (p.Y > ActualHeight - HueH - 2) drag = DragKind.Hue; else if (p.Y <= SqH + 1) drag = DragKind.SatVal; else return;
        CaptureMouse(); UpdatePoint(p); e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag != DragKind.None && e.LeftButton == MouseButtonState.Pressed) { UpdatePoint(e.GetPosition(this)); e.Handled = true; } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); if (drag != DragKind.None) { drag = DragKind.None; ReleaseMouseCapture(); e.Handled = true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { drag = DragKind.None; base.OnLostMouseCapture(e); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return; double sh = SqH; var sq = new Rect(0, 0, w, sh);
        var sqClip = new RectangleGeometry(sq, 7, 7); dc.PushClip(sqClip);
        dc.DrawRectangle(new SolidColorBrush(FromHsv(hue, 1, 1)), null, sq);
        var satBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) }; satBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0)); satBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        dc.DrawRectangle(satBrush, null, sq);
        var valBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) }; valBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0)); valBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1));
        dc.DrawRectangle(valBrush, null, sq);
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(76, 255, 255, 255)), 1), new Rect(0.5, 0.5, w - 1, sh - 1), 7, 7);
        var hr = new Rect(0, sh + Gap, w, HueH); var hueBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        Color[] hc = { Color.FromRgb(255, 0, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(0, 255, 0), Color.FromRgb(0, 255, 255), Color.FromRgb(0, 0, 255), Color.FromRgb(255, 0, 255), Color.FromRgb(255, 0, 0) };
        for (int i = 0; i < hc.Length; i++) hueBrush.GradientStops.Add(new GradientStop(hc[i], i / 6.0));
        dc.PushClip(new RectangleGeometry(hr, 7, 7)); dc.DrawRectangle(hueBrush, null, hr); dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(76, 255, 255, 255)), 1), new Rect(0.5, hr.Y + 0.5, w - 1, HueH - 1), 7, 7);
        var pt = new Point(Math.Clamp(sat * w, 0, w), Math.Clamp((1 - val) * sh, 0, sh));
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(210, 0, 0, 0)), 3.0), pt, 6.4, 6.4); dc.DrawEllipse(null, new Pen(Brushes.White, 1.6), pt, 6.4, 6.4);
        double hx = Math.Clamp(hue / 360.0 * w, 0, w); var knob = new Rect(Math.Clamp(hx - 3, 0, w - 6), hr.Y - 2, 6, HueH + 4);
        dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(175, 0, 0, 0)), 1), knob, 2, 2);
    }
}

// Small floating colour-picker panel: spectrum, live preview + editable HEX. It uses the glass controls so it blends
// into both Settings designs; changes are sent live to the Theme Editor's HEX field / preview.
sealed class HexColorPanel : StackPanel
{
    readonly ColorSpectrum spectrum = new(); readonly TextBox hexBox; readonly Border preview; bool sync;
    public event Action<Color>? ColorChanged; public event Action? Done, Cancel;
    static string HexOf(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    public HexColorPanel(Color initial)
    {
        Orientation = Orientation.Vertical; Width = 252;
        Children.Add(new TextBlock { Text = "Pick a colour", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = GlassUi.Text });
        spectrum.Margin = new Thickness(0, 8, 0, 0); Children.Add(spectrum);
        var row = new Grid { Margin = new Thickness(0, 10, 0, 0) }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
        preview = new Border { Width = 46, Height = 32, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), Background = new SolidColorBrush(initial) }; row.Children.Add(preview);
        hexBox = new TextBox { Width = 112, Height = 32, Text = HexOf(initial), CharacterCasing = CharacterCasing.Upper, FontFamily = UiFonts.Display, FontSize = 13, Foreground = GlassUi.Text, CaretBrush = Brushes.White, SelectionBrush = GlassUi.Accent, Background = Brushes.Transparent, BorderBrush = GlassUi.FieldEdge, BorderThickness = new Thickness(1), Template = GlassUi.TextBoxTemplate, Padding = new Thickness(0), Margin = new Thickness(9, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hexBox, 1); row.Children.Add(hexBox);
        var hexLabel = new TextBlock { Text = "HEX", FontSize = 10.5, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; Grid.SetColumn(hexLabel, 2); row.Children.Add(hexLabel);
        Children.Add(row);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new GlassButton("Cancel", () => Cancel?.Invoke()) { Margin = new Thickness(0, 0, 6, 0) };
        var done = new GlassButton("Done", () => Done?.Invoke(), true);
        buttons.Children.Add(cancel); buttons.Children.Add(done); Children.Add(buttons);
        spectrum.SetColor(initial);
        spectrum.ColorChanged += c => { if (sync) return; sync = true; hexBox.Text = HexOf(c); hexBox.BorderBrush = GlassUi.FieldEdge; preview.Background = new SolidColorBrush(c); sync = false; ColorChanged?.Invoke(c); };
        hexBox.TextChanged += (_, _) =>
        {
            if (sync) return;
            if (SettingsWin.TryHex(hexBox.Text, out var c)) { sync = true; spectrum.SetColor(c); hexBox.BorderBrush = GlassUi.FieldEdge; preview.Background = new SolidColorBrush(c); sync = false; ColorChanged?.Invoke(c); }
            else hexBox.BorderBrush = GlassUi.Invalid;
        };
    }
    public void FocusHex() { hexBox.Focus(); Keyboard.Focus(hexBox); hexBox.SelectAll(); }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Cancel?.Invoke(); e.Handled = true; return; }
        if (e.Key == Key.Enter) { Done?.Invoke(); e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }
}

// One frosted glass pill in the Settings tab bar. The active pill gets a brighter rim, frosted fill and a soft cyan underline.
sealed class GlassTabButton : Button
{
    public readonly string Label; bool active;
    static readonly Typeface Face = new(UiFonts.Display, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public GlassTabButton(string label, bool active)
    {
        Label = label; this.active = active; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        System.Windows.Automation.AutomationProperties.SetName(this, label);
        Template = new ControlTemplate(typeof(Button)); FocusVisualStyle = null; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        MouseEnter += (_, _) => InvalidateVisual(); MouseLeave += (_, _) => InvalidateVisual(); IsEnabledChanged += (_, _) => InvalidateVisual(); Click += (_, _) => InvalidateVisual();
        PreviewMouseLeftButtonDown += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual)); PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
    }
    public void SetActive(bool on) { if (active == on) return; active = on; InvalidateVisual(); }
    protected override Size MeasureOverride(Size constraint) { var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, Brushes.White, 1.0); return new Size(Math.Ceiling(ft.Width + 28), 34); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return; var r = new Rect(0, 0, w, h); bool hot = IsMouseOver, pressed = IsPressed;
        // Always paint the full pill as a hit-test surface, even when it is neither active nor hovered. Otherwise only
        // the text glyphs (or an already-hovered pill) are hit-testable, making the hitbox feel one-directional/broken.
        dc.DrawRoundedRectangle(Brushes.Transparent, null, r, 7, 7);
        if (active || hot || pressed)
        {
            byte fa = active ? (byte)52 : (byte)(pressed ? 46 : 26);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(fa, 255, 255, 255)), null, r, 7, 7);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(active ? (byte)150 : (byte)72, 255, 255, 255)), active ? 1.0 : 0.9), r, 7, 7);
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, new SolidColorBrush(Color.FromArgb(active ? (byte)255 : (byte)205, 0xF2, 0xF7, 0xFF)), dpi);
        var pt = new Point((w - ft.Width) / 2, (h - ft.Height) / 2 - (active ? 1.5 : 0));
        if (active) { var sh = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, new SolidColorBrush(Color.FromArgb(140, 0, 6, 16)), dpi); dc.DrawText(sh, new Point(pt.X, pt.Y + 1)); }
        dc.DrawText(ft, pt);
        if (active)
        {
            double uw = Math.Min(30, ft.Width * 0.62); var ua = Color.FromRgb(158, 220, 255);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(205, ua.R, ua.G, ua.B)), null, new Rect((w - uw) / 2, h - 5.5, uw, 2.4), 1.2, 1.2);
        }
    }
}

sealed class GlassTabStrip : StackPanel
{
    readonly List<GlassTabButton> buttons = new();
    public event Action<int>? Selected;
    public GlassTabStrip() { Orientation = Orientation.Horizontal; }
    public void SetTabs(IEnumerable<string> labels, int selected)
    {
        Children.Clear(); buttons.Clear(); int i = 0;
        foreach (var label in labels)
        {
            int index = i++; var b = new GlassTabButton(label, index == selected) { Margin = new Thickness(0, 0, 4, 0) };
            b.Click += (_, _) => Selected?.Invoke(index); Children.Add(b); buttons.Add(b);
        }
    }
    public void SetSelected(int index) { for (int i = 0; i < buttons.Count; i++) buttons[i].SetActive(i == index); }
}

// Windows 10 style caption group with the app's glass language kept: minimal white line glyphs on transparent
// cells at rest. Hover/press gives Minimize a light frosted-glass backdrop and Close a red glass backdrop; Maximize
// is permanently greyed out, disabled and never highlights. Buttons touch and hug the top-right window edge.
enum CaptionGlyph { Minimize, Maximize, Close }

sealed class GlassCaptionButton : Button
{
    readonly CaptionGlyph glyph; readonly DropShadowEffect glow;
    public GlassCaptionButton(CaptionGlyph glyph)
    {
        this.glyph = glyph; Width = 38; Height = 28; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        Template = new ControlTemplate(typeof(Button)); FocusVisualStyle = null; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        System.Windows.Automation.AutomationProperties.SetName(this, glyph == CaptionGlyph.Close ? "Close" : glyph == CaptionGlyph.Maximize ? "Maximize" : "Minimize");
        ToolTip = glyph == CaptionGlyph.Close ? "Close" : glyph == CaptionGlyph.Maximize ? "Maximize (not available)" : "Minimize";
        glow = new DropShadowEffect { Color = glyph == CaptionGlyph.Close ? Color.FromRgb(255, 68, 74) : Color.FromRgb(168, 210, 255), BlurRadius = 10, ShadowDepth = 0, Direction = 0, Opacity = 0 };
        Effect = glow;
        if (glyph == CaptionGlyph.Maximize) { IsEnabled = false; Focusable = false; Cursor = Cursors.Arrow; }
        MouseEnter += (_, _) => { SetGlow(glyph == CaptionGlyph.Close ? 0.50 : glyph == CaptionGlyph.Minimize ? 0.24 : 0); InvalidateVisual(); };
        MouseLeave += (_, _) => { SetGlow(0); InvalidateVisual(); };
        IsEnabledChanged += (_, _) => { glow.BeginAnimation(DropShadowEffect.OpacityProperty, null); glow.Opacity = 0; InvalidateVisual(); };
        PreviewMouseLeftButtonDown += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
        PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
    }
    void SetGlow(double to) { if (!IsEnabled) return; glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(130)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } }); }
    protected override Size MeasureOverride(Size constraint) => new Size(38, 28);
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return;
        bool enabled = IsEnabled, isClose = glyph == CaptionGlyph.Close, hot = IsMouseOver && enabled, pressed = IsPressed && enabled;
        // Full-cell hit surface in every state: without it only the drawn icon glyph would register hover.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (hot || pressed)
        {
            Geometry shape = new RectangleGeometry(new Rect(0, 0, w, h), 3, 3);
            if (isClose)
            {
                // Windows 10 style red hover backdrop, rendered as glossy red glass with a faint top sheen.
                Color top = pressed ? Color.FromArgb(250, 242, 78, 88) : Color.FromArgb(250, 235, 43, 58);
                Color bot = pressed ? Color.FromArgb(250, 228, 44, 59) : Color.FromArgb(250, 200, 15, 35);
                dc.DrawGeometry(new LinearGradientBrush(top, bot, 90), null, shape);
                dc.PushClip(shape);
                dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90), null, new Rect(0, 0, w, h * 0.50));
                dc.Pop();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(125, 255, 205, 205)), 0.9), shape);
            }
            else
            {
                // Light frosted-glass backdrop for Minimize (and only Minimize — Maximize is disabled).
                Color top = pressed ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(92, 255, 255, 255);
                Color bot = pressed ? Color.FromArgb(82, 255, 255, 255) : Color.FromArgb(48, 255, 255, 255);
                dc.DrawGeometry(new LinearGradientBrush(top, bot, 90), null, shape);
                dc.PushClip(shape);
                dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(pressed ? (byte)60 : (byte)36, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90), null, new Rect(0, 0, w, h * 0.50));
                dc.Pop();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(pressed ? (byte)160 : (byte)100, 255, 255, 255)), 0.9), shape);
            }
        }
        double cx = w / 2, cy = h / 2;
        Color icon = enabled ? Color.FromArgb(246, 255, 255, 255) : Color.FromArgb(92, 255, 255, 255);   // Maximize is noticeably greyed out
        Color shadow = Color.FromArgb(enabled ? (byte)80 : (byte)0, 0, 0, 0);
        if (isClose)
        {
            double k = 4.4;
            var shPen = new Pen(new SolidColorBrush(shadow), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var pen = new Pen(new SolidColorBrush(icon), 1.25) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(shPen, new Point(cx - k + 0.4, cy - k + 0.5), new Point(cx + k + 0.4, cy + k + 0.5)); dc.DrawLine(shPen, new Point(cx + k + 0.4, cy - k + 0.5), new Point(cx - k + 0.4, cy + k + 0.5));
            dc.DrawLine(pen, new Point(cx - k, cy - k), new Point(cx + k, cy + k)); dc.DrawLine(pen, new Point(cx + k, cy - k), new Point(cx - k, cy + k));
        }
        else if (glyph == CaptionGlyph.Minimize)
        {
            var bar = new Rect(cx - 5.5, cy + 2.2, 11, 1.25);
            dc.DrawRoundedRectangle(new SolidColorBrush(shadow), null, new Rect(bar.X + 0.4, bar.Y + 0.6, bar.Width, bar.Height), 0.6, 0.6);
            dc.DrawRoundedRectangle(new SolidColorBrush(icon), null, bar, 0.6, 0.6);
        }
        else
        {
            var sq = new Rect(cx - 4.7, cy - 4.6, 9.4, 9.2);
            var shPen = new Pen(new SolidColorBrush(shadow), 1.65) { LineJoin = PenLineJoin.Miter };
            var pen = new Pen(new SolidColorBrush(icon), 1.15) { LineJoin = PenLineJoin.Miter };
            dc.DrawRectangle(null, shPen, new Rect(sq.X + 0.3, sq.Y + 0.4, sq.Width, sq.Height)); dc.DrawRectangle(null, pen, sq);
        }
    }
}

sealed class LiquidOnboardingWin : Window
{
    const int Steps = 6; readonly Settings s; readonly bool internalBg, pearl; readonly IntPtr hwnd; readonly LiquidBackdrop backdrop;
    readonly Grid welcomeLayer = new(), stepLayer = new(); readonly ScaleTransform welcomeScale = new(0.88, 0.88); readonly TranslateTransform welcomeSlide = new(), mainSlide = new(), orbFloat = new();
    readonly ContentControl stepHost = new(); readonly StepDots dots = new(); readonly GlassPillButton backBtn, nextBtn, skipBtn; readonly DispatcherTimer welcomeTimer = new();
    int step = -1; bool animating, inSteps, justDragged;
    FontFamily FontName => UiFonts.Display;
    FontWeight Weight => s.obWeight == "Light" ? FontWeights.Light : s.obWeight == "Regular" ? FontWeights.Normal : s.obWeight == "Medium" ? FontWeights.Medium : s.obWeight == "Bold" ? FontWeights.Bold : FontWeights.SemiBold;

    public LiquidOnboardingWin(Settings cfg, bool preview = false)
    {
        s = cfg; internalBg = preview || s.obEngine == "aurora"; pearl = s.obTextMode != "ink"; backdrop = new LiquidBackdrop(s, preview);
        backBtn = new GlassPillButton("Back"); nextBtn = new GlassPillButton("Next", true); skipBtn = new GlassPillButton("Skip tour");
        WindowStyle = WindowStyle.None; AllowsTransparency = false; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        var work = SystemParameters.WorkArea; Width = Math.Min(Math.Clamp(s.obWidth, 600, 1400), work.Width * 0.94); Height = Math.Min(Math.Clamp(s.obHeight, 320, 860), work.Height * 0.92);
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; Title = "Welcome to Emoji Picker"; FontFamily = FontName; Icon = UiAssets.WindowIcon; UseLayoutRounding = true; SnapsToDevicePixels = true; ShowInTaskbar = true;
        hwnd = new WindowInteropHelper(this).EnsureHandle(); var src = HwndSource.FromHwnd(hwnd); src.CompositionTarget.BackgroundColor = Colors.Transparent;
        if (internalBg) N.SetAccent(hwnd, 0, 0);
        else if (s.obEngine == "blur") N.SetAccent(hwnd, 3, 0);
        else { uint al = (uint)Math.Clamp(24 + s.obMilk * 125, 26, 180); N.SetAccent(hwnd, 4, (al << 24) | 0x00FFFFFFu); }   // Clear Acrylic: real blurred desktop, only a whisper of white tint
        int cornerPref = s.obCorner > 0 ? 2 : 1; N.DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));   // let DWM round the real blur backdrop too, not just our painted content
        SizeChanged += (_, _) => UpdateShape(); Loaded += (_, _) => UpdateShape();
        var frame = new Border { Margin = new Thickness(0), CornerRadius = new CornerRadius(s.obCorner), BorderThickness = new Thickness(s.obRim > 0.001 ? 1.1 : 0), BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.obRim * 235, 0, 255), 255, 255, 255)) };
        var layers = new Grid(); layers.Children.Add(backdrop); frame.Child = layers; Content = frame;

        // Welcome: supplied high-quality glass orb + glass wordmark artwork, gently floating together
        FrameworkElement orb;
        double logoSize = Math.Clamp(s.obLogoSize, 80, 220);
        if (UiAssets.Orb is ImageSource orbSrc) orb = new Image { Source = orbSrc, Width = logoSize, Height = logoSize, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = orbFloat, RenderTransformOrigin = new Point(0.5, 0.5), Effect = new DropShadowEffect { Color = Color.FromRgb(0, 12, 42), BlurRadius = 34, ShadowDepth = 9, Direction = 270, Opacity = 0.42 } };
        else orb = new AeroOrb { Width = logoSize, Height = logoSize, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = orbFloat, RenderTransformOrigin = new Point(0.5, 0.5), Effect = new DropShadowEffect { Color = Color.FromRgb(0, 10, 30), BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = 0.42 } };
        var eyebrow = new PearlText("W E L C O M E", 13.5, s); eyebrow.HorizontalAlignment = HorizontalAlignment.Center; eyebrow.Margin = new Thickness(2, Math.Clamp(s.obLogoGap, 0, 60), 0, 0);
        FrameworkElement title;
        if (UiAssets.TitleArt is ImageSource art)
        {
            // Smaller wordmark relative to a larger orb. Two passes: a dark-halo underlay boosts legibility on bright backdrops, the top pass keeps the glass crisp.
            double artW = Math.Min(Math.Clamp(s.obSize * 7.1, 280, 660), Width - 120), artH = artW * 220.0 / 1122.0;   // title-only artwork; tagline is now crisp live text
            var under = new Image { Source = art, Width = artW, Height = artH, Stretch = Stretch.Uniform, Opacity = 0.95, Effect = new DropShadowEffect { Color = Color.FromRgb(1, 8, 22), BlurRadius = 22, ShadowDepth = 3.5, Direction = 270, Opacity = 0.94 } };
            var img = new Image { Source = art, Width = artW, Height = artH, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(under, BitmapScalingMode.HighQuality); RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var artLayer = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, Math.Clamp(s.obTitleGap, 0, 60), 0, 0) }; artLayer.Children.Add(under); artLayer.Children.Add(img); title = artLayer;
        }
        else title = new PearlText("Emoji Picker", s.obSize, s, true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, Math.Clamp(s.obTitleGap, 0, 60), 0, 0) };
        // Tagline: crisp opaque Inter Display Regular with a dark outline and an optional translucent dark backing pill for guaranteed contrast.
        byte backA = (byte)Math.Clamp(s.obTaglineBacking * 235, 0, 235); Color backC = pearl ? Color.FromRgb(4, 10, 22) : Color.FromRgb(245, 249, 255);
        var tagWrap = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(Math.Max(12, s.obTaglineSize)), Padding = new Thickness(20, 3, 20, 5), Margin = new Thickness(0, Math.Clamp(s.obTaglineGap, 0, 60), 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(backA, backC.R, backC.G, backC.B)), BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.obRim * 190, 0, 220), 255, 255, 255)), BorderThickness = new Thickness(s.obRim > 0.001 ? 0.9 : 0),
            Effect = new DropShadowEffect { Color = Color.FromRgb(0, 5, 16), BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.28 }, Child = new CrispText("Your emojis, one keystroke away.", Math.Clamp(s.obTaglineSize, 10, 48), s)
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(orb); stack.Children.Add(eyebrow); stack.Children.Add(title); stack.Children.Add(tagWrap);
        welcomeLayer.Background = Brushes.Transparent; welcomeLayer.RenderTransformOrigin = new Point(0.5, 0.5); welcomeLayer.RenderTransform = new TransformGroup { Children = { welcomeScale, welcomeSlide } }; welcomeLayer.Children.Add(stack); welcomeLayer.Opacity = 0;
        welcomeLayer.MouseLeftButtonUp += (_, _) => { if (!inSteps && !justDragged) BeginSteps(); }; layers.Children.Add(welcomeLayer);

        // Tour
        stepLayer.Opacity = 0; stepLayer.Visibility = Visibility.Collapsed; stepLayer.Margin = new Thickness(62, 38, 62, 26);
        var sg = new Grid(); sg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); sg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        stepHost.VerticalAlignment = VerticalAlignment.Center; stepHost.HorizontalAlignment = HorizontalAlignment.Stretch; stepHost.MinHeight = 340; stepHost.RenderTransform = mainSlide; Grid.SetRow(stepHost, 0);
        var nav = new Grid { Margin = new Thickness(2, 4, 2, 0) }; nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); nav.ColumnDefinitions.Add(new ColumnDefinition()); nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        backBtn.HorizontalAlignment = HorizontalAlignment.Left; backBtn.VerticalAlignment = VerticalAlignment.Center; backBtn.Click += (_, _) => Back();
        nextBtn.HorizontalAlignment = HorizontalAlignment.Right; nextBtn.VerticalAlignment = VerticalAlignment.Center; nextBtn.Margin = new Thickness(0); nextBtn.Click += (_, _) => Advance();
        dots.VerticalAlignment = VerticalAlignment.Center; dots.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumn(dots, 1); Grid.SetColumn(nextBtn, 2); nav.Children.Add(backBtn); nav.Children.Add(dots); nav.Children.Add(nextBtn); Grid.SetRow(nav, 1);
        sg.Children.Add(stepHost); sg.Children.Add(nav); stepLayer.Children.Add(sg); layers.Children.Add(stepLayer);
        skipBtn.HorizontalAlignment = HorizontalAlignment.Right; skipBtn.VerticalAlignment = VerticalAlignment.Top; skipBtn.Margin = new Thickness(0, 34, 44, 0); skipBtn.Click += (_, _) => Close(); layers.Children.Add(skipBtn);
        PreviewMouseLeftButtonDown += OnDragDown;
        Loaded += (_, _) => BeginWelcome(); welcomeTimer.Tick += (_, _) => { welcomeTimer.Stop(); if (!inSteps) BeginSteps(); }; PreviewKeyDown += OnPreviewKeyDown; Closed += (_, _) => welcomeTimer.Stop();
    }
    void OnDragDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        for (DependencyObject? d = e.OriginalSource as DependencyObject; d != null && d != this; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;   // buttons keep their own clicks
        double oldL = Left, oldT = Top; try { DragMove(); } catch { return; }
        justDragged = Math.Abs(Left - oldL) > 0.01 || Math.Abs(Top - oldT) > 0.01;
        if (justDragged) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => justDragged = false));
    }
    void UpdateShape()
    {
        if (hwnd == IntPtr.Zero) return; double sc = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1; int w = (int)Math.Round(ActualWidth * sc), h = (int)Math.Round(ActualHeight * sc); if (w <= 0 || h <= 0) return;
        if (s.obCorner <= 0) { N.SetWindowRgn(hwnd, IntPtr.Zero, true); return; } int d = (int)Math.Round(s.obCorner * 2 * sc); N.SetWindowRgn(hwnd, N.CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d), true);
    }
    void BeginWelcome()
    {
        welcomeScale.ScaleX = 0.88; welcomeScale.ScaleY = 0.88; welcomeSlide.Y = 20; welcomeLayer.Opacity = 0; var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        welcomeLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(850)) { EasingFunction = ease });
        var pop = new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(950)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 } }; welcomeScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop); welcomeScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop.Clone());
        welcomeSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(900)) { EasingFunction = ease });
        orbFloat.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -9, TimeSpan.FromMilliseconds(1800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        welcomeTimer.Interval = TimeSpan.FromMilliseconds(2800); welcomeTimer.Start();
    }
    void BeginSteps()
    {
        if (inSteps) return; inSteps = true; welcomeTimer.Stop(); var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn }; var shrink = new DoubleAnimation(1, 0.92, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn }; var lift = new DoubleAnimation(0, -16, TimeSpan.FromMilliseconds(480)) { EasingFunction = easeIn };
        fade.Completed += (_, _) => { welcomeLayer.Visibility = Visibility.Collapsed; orbFloat.BeginAnimation(TranslateTransform.YProperty, null); stepLayer.Opacity = 1; stepLayer.Visibility = Visibility.Visible; step = 0; SwapStep(0); AnimateIn(true); };
        welcomeLayer.BeginAnimation(OpacityProperty, fade); welcomeScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink); welcomeScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink.Clone()); welcomeSlide.BeginAnimation(TranslateTransform.YProperty, lift);
    }
    void SwapStep(int i) { stepHost.Content = BuildStep(i); nextBtn.SetLabel(i == Steps - 1 ? "Open Settings" : "Next"); backBtn.Visibility = i > 0 ? Visibility.Visible : Visibility.Collapsed; dots.SetActive(i); }
    void AnimateIn(bool forward)
    {
        animating = true; mainSlide.X = forward ? 28 : -28; var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease }; fade.Completed += (_, _) => animating = false;
        stepHost.BeginAnimation(OpacityProperty, fade); mainSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 28 : -28, 0, TimeSpan.FromMilliseconds(440)) { EasingFunction = ease });
    }
    void GoTo(int target, bool forward)
    {
        if (animating) return; animating = true; var ease = new CubicEase { EasingMode = EasingMode.EaseIn }; var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        fade.Completed += (_, _) => { step = target; SwapStep(target); AnimateIn(forward); }; stepHost.BeginAnimation(OpacityProperty, fade); mainSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, forward ? -24 : 24, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
    }
    void Advance() { if (!inSteps) { BeginSteps(); return; } if (animating) return; if (step >= Steps - 1) { Close(); return; } GoTo(step + 1, true); }
    void Back() { if (!inSteps || animating || step <= 0) return; GoTo(step - 1, false); }
    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (!inSteps) { if (e.Key == Key.Enter || e.Key == Key.Space || e.Key == Key.Right) { BeginSteps(); e.Handled = true; } return; }
        if (e.Key == Key.Right) { Advance(); e.Handled = true; } else if (e.Key == Key.Left) { Back(); e.Handled = true; } else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { Advance(); e.Handled = true; }
    }
    TextBlock Body(string text, double size, FontWeight weight) => new() { Text = text, FontSize = size, FontWeight = FontWeights.Normal, FontFamily = FontName, Foreground = new SolidColorBrush(pearl ? Color.FromArgb(255, 248, 251, 255) : Color.FromArgb(255, 12, 30, 54)), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 610, LineHeight = size * 1.55, HorizontalAlignment = HorizontalAlignment.Center, Effect = new DropShadowEffect { Color = pearl ? Color.FromRgb(0, 6, 18) : Color.FromRgb(228, 242, 255), BlurRadius = pearl ? 9 : 4, ShadowDepth = pearl ? 1.8 : 0, Direction = 270, Opacity = pearl ? 0.92 : 0.95 } };
    FrameworkElement BuildStep(int i)
    {
        (string head, string body)[] copy =
        {
            ("Open it anywhere", "Press " + Hotkey.Label(Program.S.hotkeyMods, Program.S.hotkeyKey) + " in any app to call up your emojis. The picker floats above your work without stealing focus."),
            ("Type. Pick. Press Enter.", "Start typing to search, move with the arrow keys, and press Enter to insert. Esc closes the picker."),
            ("Hold for more", "Long-press an emoji with the mouse — or hold Enter — to reveal its skin tones and variants. Prefer it simple? Set a default tone or switch the popup off in Settings."),
            ("Keep the good ones close", "Right-click an emoji, or press Insert, to add it to Favorites. Pin and reorder them in Settings, and your most-used emojis rise in Recently Used."),
                ("Make it yours", "Give the picker a look that fits your mood — warm glow or cool glass. Choose a theme, emoji style and size, or design your own in the Theme Editor."),
                ("Keep it simple, or stay fancy.", "Prefer a clean, classic menu? Or want Settings to match this glassy tour? Choose either — you can switch anytime in Settings → Appearance → Settings Theme."),
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var visual = BuildVisual(i); visual.HorizontalAlignment = HorizontalAlignment.Center; visual.Margin = new Thickness(0, 0, 0, 17); stack.Children.Add(visual);
        var head = new PearlText(copy[i].head, 37, s) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -7, 0, -1) }; stack.Children.Add(head);
        stack.Children.Add(Body(copy[i].body, 17, FontWeights.Medium));
        byte ta = pearl ? (byte)Math.Clamp(48 + s.obMilk * 70, 0, 110) : (byte)Math.Clamp(112 + s.obMilk * 80, 0, 220), tb = pearl ? (byte)Math.Clamp(28 + s.obMilk * 45, 0, 80) : (byte)Math.Clamp(72 + s.obMilk * 60, 0, 200);
        Color tc = pearl ? Color.FromRgb(9, 16, 34) : Color.FromRgb(248, 252, 255);
        var card = new Border
        {
            Child = stack, MaxWidth = 790, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(58, 30, 58, 36), CornerRadius = new CornerRadius(Math.Max(18, s.obCorner * 0.78)),
            Background = new LinearGradientBrush(Color.FromArgb(ta, tc.R, tc.G, tc.B), Color.FromArgb(tb, tc.R, tc.G, tc.B), 105), BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.obRim * 225, 0, 240), 255, 255, 255)), BorderThickness = new Thickness(s.obRim > 0.001 ? 1.15 : 0),
            Effect = new DropShadowEffect { Color = pearl ? Color.FromRgb(0, 5, 20) : Color.FromRgb(10, 42, 90), BlurRadius = 38, ShadowDepth = 12, Direction = 270, Opacity = 0.18 + s.obShadow * 0.44 }
        };
        return card;
    }
    static Border KeyCap(string text, double minWidth)
    {
        var b = new Border { MinWidth = minWidth, Height = 52, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.2), BorderBrush = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, Effect = new DropShadowEffect { Color = Color.FromRgb(0, 8, 26), BlurRadius = 16, ShadowDepth = 5, Direction = 270, Opacity = 0.38 } };
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) }; bg.GradientStops.Add(new GradientStop(Color.FromArgb(244, 255, 255, 255), 0)); bg.GradientStops.Add(new GradientStop(Color.FromArgb(224, 242, 249, 255), 0.5)); bg.GradientStops.Add(new GradientStop(Color.FromArgb(198, 214, 233, 252), 1));
        b.Background = bg; b.Child = new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(10, 37, 72)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; return b;
    }
    static DropShadowEffect Shade(double opacity, double blur, double depth) => new() { Color = Color.FromRgb(0, 8, 24), BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
    FrameworkElement BuildVisual(int i)
    {
        if (i == 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var hp = Hotkey.Parts(s.hotkeyMods, s.hotkeyKey);
            for (int j = 0; j < hp.Length; j++) { if (j > 0) row.Children.Add(new PearlText("+", 31, s) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-3, 0, -3, 0) }); row.Children.Add(KeyCap(hp[j], hp[j].Length <= 2 ? 58 : 76)); }
            return row;
        }
        if (i == 1)
        {
            var text = new TextBlock { Text = "heart", FontSize = 21, FontWeight = FontWeights.Medium, Foreground = new SolidColorBrush(Color.FromRgb(13, 42, 80)), VerticalAlignment = VerticalAlignment.Center };
            var caret = new Border { Width = 2.2, Height = 26, Background = new SolidColorBrush(Color.FromRgb(17, 119, 214)), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(1) }; caret.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(530)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; content.Children.Add(text); content.Children.Add(caret);
            var field = new Border { Width = 440, Height = 56, CornerRadius = new CornerRadius(28), Padding = new Thickness(26, 0, 26, 0), Child = content, BorderThickness = new Thickness(1.3), BorderBrush = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(192, 255, 255, 255), Color.FromArgb(92, 228, 242, 255), 90), Effect = Shade(0.34, 22, 6) };
            var results = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            foreach (var code in new[] { "❤️", "😍", "💖", "💘", "💝" }) results.Children.Add(new AeroEmoji(code, 34) { Margin = new Thickness(6, 0, 6, 0), Effect = Shade(0.35, 10, 2) });
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; stack.Children.Add(field); stack.Children.Add(results); return stack;
        }
        if (i == 2)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; string[] hands = { "👋", "👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿" };
            for (int k = 0; k < hands.Length; k++)
            {
                bool sel = k == 2; var cell = new Border { Width = 47, Height = 47, CornerRadius = new CornerRadius(13), Margin = new Thickness(3, 0, 3, 0), BorderThickness = new Thickness(1.5), Background = sel ? new SolidColorBrush(Color.FromArgb(150, 62, 160, 255)) : Brushes.Transparent, BorderBrush = sel ? new SolidColorBrush(Color.FromArgb(235, 205, 240, 255)) : Brushes.Transparent };
                cell.Child = new AeroEmoji(hands[k], 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(cell);
            }
            var box = new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(19), Padding = new Thickness(10), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(56, 255, 255, 255), Color.FromArgb(22, 255, 255, 255), 90), Effect = Shade(0.32, 22, 6) };
            var caption = new PearlText("long-press with the mouse   ·   or hold Enter", 15, s) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, -5) };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; stack.Children.Add(box); stack.Children.Add(caption); return stack;
        }
        if (i == 3)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; string[] picks = { "😂", "❤️", "👍", "🔥", "🥳" }; var gold = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D));
            for (int k = 0; k < picks.Length; k++)
            {
                var cell = new Grid { Width = 62, Height = 62, Margin = new Thickness(5, 0, 5, 0) }; var tile = new Border { CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1.2), BorderBrush = new SolidColorBrush(Color.FromArgb(175, 255, 255, 255)), Background = new LinearGradientBrush(Color.FromArgb(69, 255, 255, 255), Color.FromArgb(25, 255, 255, 255), 90), Effect = Shade(0.30, 16, 5) };
                cell.Children.Add(tile); cell.Children.Add(new AeroEmoji(picks[k], 35) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); cell.Children.Add(new TextBlock { Text = "★", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 15, Foreground = gold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 5, 0) });
                if (k == 0) cell.Children.Add(new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Background = gold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) }); row.Children.Add(cell);
            }
            return row;
        }
        if (i == 4) return TourArt.PickerPair(184);
        return TourArt.SettingsPair(156);
    }
}
// ───────────────────────── Entry point + tray ─────────────────────────
sealed class UpdateInfo
{
    public string Version = "", Tag = "", Notes = "", HtmlUrl = "", AssetName = "", AssetUrl = "", ChecksumUrl = "", ExpectedSha256 = "";
    public long Size;
}
sealed class UpdateCheck
{
    public bool Ok; public UpdateInfo? Update; public string Message = "";
}
static class UpdateService
{
    public const string Owner = "yahyasdraven", Repo = "emoji-picker";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    static Version Current => Version.Parse(Program.AppVersion);
    static Version? TagVersion(string tag)
    {
        try { var t = (tag ?? "").Trim().TrimStart('v', 'V'); int cut = t.IndexOfAny(new[] { '-', '+' }); if (cut >= 0) t = t[..cut]; if (!Version.TryParse(t, out var v)) return null; return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); } catch { return null; }
    }
    static HttpRequestMessage Request(string url) { var r = new HttpRequestMessage(HttpMethod.Get, url); r.Headers.UserAgent.ParseAdd("EmojiPicker/" + Program.AppVersion); r.Headers.Accept.ParseAdd("application/vnd.github+json"); return r; }
    public static async Task<UpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = Request("https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest"); using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return new UpdateCheck { Message = "No published updates were found yet." };
            if ((int)resp.StatusCode == 403) return new UpdateCheck { Message = "GitHub's update service is busy right now. Please try again later." };
            if (!resp.IsSuccessStatusCode) return new UpdateCheck { Message = "GitHub returned error " + (int)resp.StatusCode + ". Please try again later." };
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct)); var root = doc.RootElement;
            bool draft = root.TryGetProperty("draft", out var dr) && dr.GetBoolean(), pre = root.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();
            string tag = root.TryGetProperty("tag_name", out var tg) ? tg.GetString() ?? "" : "", url = root.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? "" : "", notes = root.TryGetProperty("body", out var bo) ? bo.GetString() ?? "" : "";
            if (draft || pre) return new UpdateCheck { Message = "The latest release is not a stable public release." };
            var found = TagVersion(tag); if (found == null) return new UpdateCheck { Message = "The latest release has an unrecognized version tag." };
            if (found <= Current) return new UpdateCheck { Ok = true, Message = "You're up to date — v" + Program.AppVersion + " is the latest version." };
            var info = new UpdateInfo { Version = found.ToString(3), Tag = tag, Notes = notes.Length > 8000 ? notes[..8000] : notes, HtmlUrl = url };
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    string n = a.TryGetProperty("name", out var nn) ? nn.GetString() ?? "" : "";
                    if (n.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) info.ChecksumUrl = a.TryGetProperty("browser_download_url", out var su) ? su.GetString() ?? "" : "";
                    if (n.StartsWith("EmojiPicker-Setup", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        info.AssetName = n; info.AssetUrl = a.TryGetProperty("browser_download_url", out var au) ? au.GetString() ?? "" : ""; info.Size = a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long size) ? size : 0;
                        string dig = a.TryGetProperty("digest", out var dg) ? dg.GetString() ?? "" : ""; if (dig.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) info.ExpectedSha256 = dig[7..];
                    }
                }
            if (info.AssetUrl.Length == 0) return new UpdateCheck { Ok = true, Message = "v" + info.Version + " is marked latest but its installer has not been uploaded yet." };
            if (info.ExpectedSha256.Length == 0 && info.ChecksumUrl.Length == 0) return new UpdateCheck { Message = "The v" + info.Version + " release has no SHA-256 checksum, so it was not offered." };
            return new UpdateCheck { Ok = true, Update = info, Message = "Version " + info.Version + " is available." };
        }
        catch (OperationCanceledException) { return new UpdateCheck { Message = "The update check was cancelled or timed out." }; }
        catch (Exception ex) { return new UpdateCheck { Message = "Could not check for updates: " + ex.Message }; }
    }
    static string? HashFromSums(string text, string filename)
    {
        foreach (var line in text.Replace("\r", "").Split('\n')) { var t = line.Trim().TrimStart('\uFEFF'); if (t.Length < 66) continue; var hash = t[..64]; bool hex = hash.All(c => Uri.IsHexDigit(c)); if (!hex) continue; var fn = t[64..].Trim().TrimStart('*'); if (fn.Equals(filename, StringComparison.OrdinalIgnoreCase)) return hash.ToLowerInvariant(); }
        return null;
    }
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct)
    {
        string expected = info.ExpectedSha256; string dir = Path.Combine(Store.Dir, "updates"); Directory.CreateDirectory(dir);
        if (expected.Length == 0)
        {
            if (info.ChecksumUrl.Length == 0) throw new InvalidOperationException("This release has no checksum, so it was not installed.");
            using var sumResp = await Http.GetAsync(info.ChecksumUrl, HttpCompletionOption.ResponseHeadersRead, ct); sumResp.EnsureSuccessStatusCode();
            expected = HashFromSums(await sumResp.Content.ReadAsStringAsync(ct), info.AssetName) ?? throw new InvalidOperationException("The release checksum does not include the installer.");
        }
        if (expected.Length != 64 || !expected.All(c => Uri.IsHexDigit(c))) throw new InvalidOperationException("The release checksum is not valid.");
        string final = Path.Combine(dir, info.AssetName), part = final + ".part";
        try
        {
            using var req = Request(info.AssetUrl); using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? info.Size; using var input = await resp.Content.ReadAsStreamAsync(ct); using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true); using var sha = SHA256.Create();
            byte[] buffer = new byte[81920]; long readTotal = 0; int n; while ((n = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0) { await output.WriteAsync(buffer.AsMemory(0, n), ct); sha.TransformBlock(buffer, 0, n, null, 0); readTotal += n; if (total > 0) progress?.Report(Math.Clamp(readTotal / (double)total, 0, 1)); }
            await output.FlushAsync(ct); sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0); string actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The downloaded installer failed its SHA-256 integrity check and was discarded.");
            output.Dispose(); if (File.Exists(final)) File.Delete(final); File.Move(part, final); progress?.Report(1); return final;
        }
        catch { try { if (File.Exists(part)) File.Delete(part); } catch { } throw; }
    }
    public static void LaunchInstaller(string path)
    {
        var p = new ProcessStartInfo { FileName = path, Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RelaunchAfterUpdate=1", UseShellExecute = true };
        if (Process.Start(p) == null) throw new InvalidOperationException("The installer could not be started.");
    }
}

sealed class UpdateWin : Window
{
    readonly UpdateInfo info; readonly CheckBox remind = new() { Content = "Don't remind me about this version", Margin = new Thickness(0, 10, 0, 8) };
    readonly Button later = new(), install = new(), release = new(); readonly ProgressBar progress = new() { Height = 6, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 8), Minimum = 0, Maximum = 1 }; readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 4, 0, 0) };
    CancellationTokenSource? cancel; bool downloading, installed;
    public UpdateWin(UpdateInfo update, bool manual)
    {
        info = update; Title = "Emoji Picker update"; Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.Manual; ShowInTaskbar = false; Topmost = true; ShowActivated = manual; FontFamily = new FontFamily("Segoe UI"); Icon = UiAssets.WindowIcon; Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC));
        var p = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        p.Children.Add(new TextBlock { Text = "Update available — v" + info.Version, FontSize = 21, FontWeight = FontWeights.SemiBold });
        p.Children.Add(new TextBlock { Text = "You have v" + Program.AppVersion + ". The newer release includes changes worth updating for.", TextWrapping = TextWrapping.Wrap, Opacity = 0.76, Margin = new Thickness(0, 6, 0, 12) });
        var notes = new TextBlock { Text = string.IsNullOrWhiteSpace(info.Notes) ? "No release notes were provided." : info.Notes, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Opacity = 0.88 };
        p.Children.Add(new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(221, 228, 238)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Child = new ScrollViewer { Content = notes, MaxHeight = 115, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        p.Children.Add(remind); remind.IsChecked = Program.S.updateSkippedVersion == info.Version; p.Children.Add(progress); p.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        release.Content = "Release notes on GitHub"; release.Padding = new Thickness(11, 4, 11, 4); release.Margin = new Thickness(0, 0, 8, 0); release.Click += (_, _) => Program.OpenUrl(info.HtmlUrl); buttons.Children.Add(release);
        later.Content = "Later"; later.Padding = new Thickness(15, 4, 15, 4); later.Margin = new Thickness(0, 0, 8, 0); later.Click += (_, _) => { if (downloading) { cancel?.Cancel(); return; } Close(); }; buttons.Children.Add(later);
        install.Content = "Download & update"; install.Padding = new Thickness(16, 5, 16, 5); install.IsDefault = true; install.Click += async (_, _) => await DownloadClick(); buttons.Children.Add(install); p.Children.Add(buttons); Content = p;
        Loaded += (_, _) => { if (Owner == null) { var wa = SystemParameters.WorkArea; Left = wa.Right - ActualWidth - 18; Top = wa.Bottom - ActualHeight - 18; } else { Left = Owner.Left + (Owner.ActualWidth - ActualWidth) / 2; Top = Owner.Top + (Owner.ActualHeight - ActualHeight) / 2; } };
        Closing += (_, _) => { cancel?.Cancel(); if (remind.IsChecked == true && !installed) { Program.S.updateSkippedVersion = info.Version; Program.SaveNow(); } Program.UpdateWindow = null; };
    }
    async Task DownloadClick()
    {
        if (downloading) return; downloading = true; cancel = new CancellationTokenSource(); install.IsEnabled = false; release.IsEnabled = false; later.Content = "Cancel"; progress.Visibility = Visibility.Visible; progress.Value = 0; status.Text = "Downloading and checking the installer…"; remind.IsEnabled = false;
        try
        {
            var pr = new Progress<double>(v => { progress.Value = v; status.Text = v >= 1 ? "Downloaded. Verifying checksum…" : "Downloading… " + (int)Math.Round(v * 100) + "%"; });
            string path = await UpdateService.DownloadAsync(info, pr, cancel.Token); status.Text = "Checksum verified. Starting the installer…"; progress.Value = 1; installed = true;
            try { UpdateService.LaunchInstaller(path); } catch { installed = false; throw; }
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException) { status.Text = "Download cancelled."; Reset(); }
        catch (Exception ex) { status.Text = "Update was not installed: " + ex.Message; Reset(); }
    }
    void Reset() { downloading = false; cancel?.Dispose(); cancel = null; install.IsEnabled = true; release.IsEnabled = true; later.Content = "Later"; remind.IsEnabled = true; progress.Visibility = Visibility.Collapsed; }
}

static class Program
{
    public static Settings S = new(); public static Db D = new(); public static Recents R = new(24); public static Favs F = new(); public static Branding B = new();
    public static Popup P = null!; public static SettingsWin? SettingsWindow; public static Window? Tour;
    public static System.Windows.Forms.NotifyIcon? Tray; public const string AppVersion = "5.4.0";
    public static UpdateWin? UpdateWindow; static DispatcherTimer? updateTimer; static bool updateChecking;
    static DispatcherTimer? saveT; const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static void Log(object? o) { try { Directory.CreateDirectory(Store.Dir); File.AppendAllText(Path.Combine(Store.Dir, "crash.log"), DateTime.Now + "\n" + o + "\n\n"); } catch { } }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--import") { Store.ImportFile(args[1]); return 0; }
        using var mutex = new Mutex(true, @"Local\EmojiPickerTray", out bool first); if (!first) return 0;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject);
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log(e.Exception); e.Handled = true; };

        B = Branding.Load(); S = Settings.Load(); Themes.WriteExample(); Themes.Reload(); D = Store.Load(); R = new Recents(S.maxRecent); F = new Favs();
        P = new Popup(S, D, R, F, Popup.NeedLayered(S));
        Tray = BuildTray(app); var tray = Tray;
        StartUpdateScheduler(app);

        if (Store.FirstRun) _ = Store.DownloadAsync().ContinueWith(t => { if (t.Result) app.Dispatcher.BeginInvoke(new Action(() => { D = Store.Load(); P.Reload(D); StartPrefetch(); })); });
        else StartPrefetch();
        bool openSettings = args.Contains("--settings"), replayTour = args.Contains("--onboarding");   // optional test / replay switches
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Popup.Trim();
            if (replayTour) StartTour(false);
            else if (!S.onboarded) StartTour(true);   // brand-new installation: welcome tour, then Settings
            else if (openSettings) OpenSettings();
        }));
        app.Run();
        tray.Visible = false; tray.Dispose(); return 0;
    }

    static void StartPrefetch()
    {
        if (!S.prefetch) return;
        var emojis = D.categories.SelectMany(c => c.emoji).ToList(); var all = emojis.Select(e => e.c).ToList(); var baseCount = all.Count;
        // Tone variants are shown in place of the base artwork, so warm the chosen default tone's variants too (and any remembered ones).
        if (S.skinTone >= 1 && S.skinTone <= 5) foreach (var e in emojis) { var v = Store.ToneVariant(e, S.skinTone); if (v != e.c) all.Add(v); }
        if (S.rememberTone) foreach (var v in ToneMemory.Values) if (!string.IsNullOrEmpty(v)) all.Add(v);
        var pk = S.pack;
        _ = Task.Run(async () => { await Task.Delay(15000); try { await Img.PrefetchAsync(all.Distinct().ToList(), pk, all.Count > baseCount); } catch (Exception ex) { Log(ex); } });
    }
    // Called when the default skin tone changes: warm that tone's artwork so tone-capable emoji appear without a loading placeholder.
    public static void PrefetchTone(int tone)
    {
        if (!S.prefetch || tone < 1 || tone > 5) return;
        var codes = D.categories.SelectMany(c => c.emoji).Where(e => e.a.Count > 0).Select(e => Store.ToneVariant(e, tone)).Where(v => !string.IsNullOrEmpty(v)).Distinct().ToList();
        if (codes.Count == 0) return; var pk = S.pack;
        _ = Task.Run(async () => { try { await Img.PrefetchAsync(codes, pk, true); } catch (Exception ex) { Log(ex); } });
    }

    public static void ReloadData() => P.Reload(D);
    static void ApplyVisual()
    {
        bool lay = Popup.NeedLayered(S);
        if (lay != P.Layered) { bool pv = P.Previewing; P.Shutdown(); P = new Popup(S, D, R, F, lay); if (pv && SettingsWindow != null) Preview(SettingsWindow); }
        else P.ApplyAll();
    }
    public static void ApplyPreview() => ApplyVisual();   // live preview of an unsaved theme draft: never writes settings
    public static void Apply()
    {
        ApplyVisual();
        saveT ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        saveT.Tick -= SaveTick; saveT.Tick += SaveTick; saveT.Stop(); saveT.Start();
    }
    static void SaveTick(object? o, EventArgs e) { saveT?.Stop(); S.Save(); }
    public static void SaveNow() { saveT?.Stop(); S.Save(); }
    public static void RefreshHotkeyPresentation() { if (Tray == null) return; var t = B.appName + " (" + Hotkey.Label(S.hotkeyMods, S.hotkeyKey) + ")"; Tray.Text = t.Length > 63 ? t.Substring(0, 63) : t; }
    public static void RefreshTrayVisibility() { if (Tray != null) Tray.Visible = S.showTrayIcon; }
    static void StartUpdateScheduler(System.Windows.Application app)
    {
        updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) }; updateTimer.Tick += async (_, _) => await AutoCheck();
        updateTimer.Start(); _ = Task.Run(async () => { await Task.Delay(18000); _ = app.Dispatcher.BeginInvoke(new Action(async () => await AutoCheck())); });
    }
    static async Task AutoCheck()
    {
        if (!S.updateAutoCheck || updateChecking || UpdateWindow != null || Tour != null) return;
        if (DateTime.TryParse(S.updateLastCheckUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last) && DateTime.UtcNow - last < TimeSpan.FromHours(24)) return;
        await CheckForUpdatesAsync(false);
    }
    public static async Task<string> CheckForUpdatesAsync(bool manual, Action<string>? report = null)
    {
        if (updateChecking) return "An update check is already running.";
        updateChecking = true;
        try
        {
            report?.Invoke("Checking GitHub Releases…"); var r = await UpdateService.CheckAsync(); S.updateLastCheckUtc = DateTime.UtcNow.ToString("O"); SaveNow();
            if (!r.Ok) { report?.Invoke(r.Message); return r.Message; }
            if (r.Update == null) { report?.Invoke(r.Message); return r.Message; }
            var info = r.Update;
            if (!manual)
            {
                if (S.updateSkippedVersion == info.Version) return "Update skipped for this version.";
                if (S.updateLastPromptVersion == info.Version && DateTime.TryParse(S.updateLastPromptUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var lastPrompt) && DateTime.UtcNow - lastPrompt < TimeSpan.FromDays(7)) return "Update reminder snoozed.";
            }
            if (UpdateWindow != null) { UpdateWindow.Activate(); return r.Message; }
            S.updateLastPromptVersion = info.Version; S.updateLastPromptUtc = DateTime.UtcNow.ToString("O"); SaveNow();
            updateChecking = false; UpdateWindow = new UpdateWin(info, manual); if (SettingsWindow != null && SettingsWindow.IsVisible) UpdateWindow.Owner = SettingsWindow; UpdateWindow.Show(); report?.Invoke("Version " + info.Version + " is available.");
            return r.Message;
        }
        catch (Exception ex) { var msg = "Could not check for updates: " + ex.Message; report?.Invoke(msg); return msg; }
        finally { updateChecking = false; }
    }

    public static void StartTour(bool firstRun)
    {
        if (Tour != null) { Tour.Activate(); return; }
        Window w = S.obStyle == "classic" ? new OnboardingWin() : new LiquidOnboardingWin(S); Tour = w;
        w.Closed += (_, _) =>
        {
            Tour = null;
            if (!firstRun) return;
            if (!S.onboarded) { S.onboarded = true; SaveNow(); }   // finish or skip: never show the first-run tour twice
            OpenSettings();                                        // closing Settings later leaves the app in the tray
        };
        w.Show();
    }

    public static bool PreviewVisible => P != null && P.Previewing;
    public static void EndPreview() => P?.EndPreview();
    public static void Preview(Window w) { var h = new WindowInteropHelper(w).Handle; N.GetWindowRect(h, out var r); P.ShowPreview(r.r + 8, r.t); }
    public static void OpenSettings()
    {
        if (SettingsWindow != null) { SettingsWindow.Activate(); return; }
        P.HidePopup(); SettingsWindow = new SettingsWin(S); SettingsWindow.Show(); SettingsWindow.Activate();
    }
    public static void OpenUrl(string u)
    {
        if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    static System.Windows.Forms.NotifyIcon BuildTray(System.Windows.Application app)
    {
        System.Drawing.Icon? appIcon = null;
        try { var ip = Path.Combine(AppContext.BaseDirectory, "assets", "tray-icon.ico"); if (File.Exists(ip)) appIcon = new System.Drawing.Icon(ip, 32, 32); } catch { }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        if (B.kofiUrl.Length > 0) menu.Items.Add("♥ Support on Ko-fi", null, (_, _) => OpenUrl(B.kofiUrl));
        if (B.githubUrl.Length > 0) menu.Items.Add("GitHub", null, (_, _) => OpenUrl(B.githubUrl));
        menu.Items.Add("-");
        menu.Items.Add("Reload emoji.json", null, (_, _) => { D = Store.Load(); P.Reload(D); });
        menu.Items.Add("Re-download emoji list", null, async (_, _) => { if (await Store.DownloadAsync()) { D = Store.Load(); P.Reload(D); } });
        menu.Items.Add("Open data folder", null, (_, _) => { Directory.CreateDirectory(Store.Dir); Process.Start(new ProcessStartInfo(Store.Dir) { UseShellExecute = true }); });
        menu.Items.Add("Exit", null, (_, _) => app.Shutdown());
        var tip = B.appName + " (" + Hotkey.Label(S.hotkeyMods, S.hotkeyKey) + ")";
        return new System.Windows.Forms.NotifyIcon { Icon = appIcon ?? System.Drawing.SystemIcons.Application, Text = tip.Length > 63 ? tip.Substring(0, 63) : tip, ContextMenuStrip = menu, Visible = S.showTrayIcon };
    }

    public static bool Autostart() { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("EmojiPicker") != null; }
    public static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true); if (k == null) return;
        if (on) k.SetValue("EmojiPicker", "\"" + Environment.ProcessPath + "\""); else k.DeleteValue("EmojiPicker", false);
    }
}
