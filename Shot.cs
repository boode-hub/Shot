// Shot: the app itself. Shot.ps1 compiles this with the .NET Framework that comes with
// Windows (C# 5) the first time it starts, and keeps the result in data\ for next time.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Shot
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
        [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

        public static float ScaleAt(Point p)
        {
            try
            {
                var pt = new POINT { X = p.X, Y = p.Y };
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(pt, 2), 0, out x, out y) == 0) return Math.Max(0.5f, x / 96f);
            }
            catch { }
            return 1f;
        }

        /// Windows 11 dark title bar and rounded corners; ignored elsewhere.
        public static void Dark(IntPtr h, bool round)
        {
            try
            {
                int on = 1, corner = 2;
                DwmSetWindowAttribute(h, 20, ref on, 4);
                if (round) DwmSetWindowAttribute(h, 33, ref corner, 4);
            }
            catch { }
        }
    }

    // ----- look ----------------------------------------------------------------

    static class Ui
    {
        public static Color Hex(int rgb, int a = 255) { return Color.FromArgb(a, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static readonly Color[] Palette = {
            Hex(0xFF3B30), Hex(0xFF9500), Hex(0xFFD60A), Hex(0x34C759),
            Hex(0x0A84FF), Hex(0xBF5AF2), Hex(0xFFFFFF), Hex(0x1C1C1E) };
        public static readonly Color Accent = Hex(0x0A84FF), BarBg = Hex(0x1F1F23, 0xF2), BarHover = Hex(0xFFFFFF, 0x1F),
            Icon = Hex(0xF2F2F7), IconOff = Hex(0xF2F2F7, 0x55), Danger = Hex(0xFF453A);
        /// How much the unselected screen is darkened (0 = none, 1 = black).
        public const float Dim = 0.45f;

        public static Color Contrast(Color c) { return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 160 ? Color.Black : Color.White; }
        /// Fully saturated colour at `deg` degrees around the colour wheel.
        public static Color Hue(int deg)
        {
            int f = (int)(255 * (deg % 60) / 60f), q = 255 - f;
            switch (deg / 60 % 6)
            {
                case 0: return Color.FromArgb(255, f, 0);
                case 1: return Color.FromArgb(q, 255, 0);
                case 2: return Color.FromArgb(0, 255, f);
                case 3: return Color.FromArgb(0, q, 255);
                case 4: return Color.FromArgb(f, 0, 255);
                default: return Color.FromArgb(255, 0, q);
            }
        }
        public static string ToHex(Color c) { return string.Format("#{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B); }
        public static bool TryHex(string s, out Color c)
        {
            c = Color.Empty;
            s = s.Trim().TrimStart('#');
            int v;
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = Hex(v);
            return true;
        }

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font Font(float px, bool bold = false)
        {
            px = Math.Max(1f, (float)Math.Round(px * 2) / 2);
            string key = px.ToString(CultureInfo.InvariantCulture) + (bold ? "b" : "");
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }

        public static readonly StringFormat Fmt = MakeFmt();
        static StringFormat MakeFmt()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            return f;
        }
        static readonly Graphics measurer = Graphics.FromImage(new Bitmap(1, 1));

        public static float LineHeight(Font f) { return f.GetHeight(96f); }
        public static SizeF Measure(string t, Font f)
        {
            if (string.IsNullOrEmpty(t)) return new SizeF(0, LineHeight(f));
            lock (measurer) return measurer.MeasureString(t, f, PointF.Empty, Fmt);
        }
        public static void Text(Graphics g, string t, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(t, f, b, x, y, Fmt);
        }

        // Window text (Settings, messages, the editor's labels) is drawn the way Windows draws its own
        // windows: native ClearType, sharper than GDI+ smoothing. Text that goes into a screenshot
        // keeps Text and Measure above, so no ClearType colour fringes end up in the picture.
        const TextFormatFlags LabelFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
            | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;

        public static void Label(Graphics g, string t, Font f, Color c, float x, float y)
        {
            // TextRenderer takes its smoothing from the Graphics: the system's own (ClearType, as the
            // person has tuned it), not the grayscale that shape drawing here sets.
            var hint = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.SystemDefault;
            TextRenderer.DrawText(g, t, f, new Point((int)Math.Round(x), (int)Math.Round(y)), c, LabelFlags);
            g.TextRenderingHint = hint;
        }

        public static SizeF LabelSize(string t, Font f)
        {
            var s = TextRenderer.MeasureText(string.IsNullOrEmpty(t) ? " " : t, f, new Size(int.MaxValue, int.MaxValue), LabelFlags);
            return new SizeF(string.IsNullOrEmpty(t) ? 0 : s.Width, s.Height);
        }

        public static float LabelHeight(Font f) { return LabelSize("Ag", f).Height; }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2);
            if (rad < 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void Outline(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }
        /// Dark rounded panel with a hairline border, the backdrop of all chrome.
        public static void Panel(Graphics g, Rectangle r, float rad)
        {
            Fill(g, r, rad, BarBg);
            Outline(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), rad, Hex(0xFFFFFF, 28), 1);
        }
        public static Pen RoundPen(Color c, float w)
        {
            var p = new Pen(c, w);
            p.StartCap = p.EndCap = LineCap.Round;
            p.LineJoin = LineJoin.Round;
            return p;
        }
        public static Rectangle Inset(Rectangle r, int d) { return new Rectangle(r.X + d, r.Y + d, r.Width - 2 * d, r.Height - 2 * d); }
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        public static Rectangle Union(Rectangle a, Rectangle b) { return a.IsEmpty ? b : b.IsEmpty ? a : Rectangle.Union(a, b); }

        // The Sharingan logo, the same artwork as Sharingan Monitor's stage-3 eye,
        // on a 128-unit canvas (viewBox 2 2 124 124).
        const string TomoeTail = "54.7 27.3 54.7 26.8 54.8 26.3 54.9 25.8 55 25.3 55.1 24.8 55.2 24.2 55.4 23.7 55.6 23.2 55.8 22.7 56 22.2 56.3 21.7 56.6 21.2 56.9 20.7 57.3 20.3 57.7 19.8 58.1 19.3 58.5 18.8 58.9 18.3 59.4 17.9 59.9 17.4 60.4 17 61 16.5 61.6 16.2 62.3 15.8 62.9 15.6 63.6 15.3 64.4 15 65.1 14.8 65.9 14.6 66.7 14.6 67.5 14.6 68.3 14.6 69.1 14.5 70 14.6 70.8 14.7 71.7 14.9 72.5 15.1 73.3 15.4 74.2 15.7 75 16.1 75.8 16.6 76.5 17.1 77.4 17.6 78.2 18.1 79 18.7 79.7 19.4 80.5 20.1 81 20.9 81 20.9 79.5 20.6 78.3 20.2 77.2 20 76 19.8 75 19.6 73.9 19.6 72.9 19.6 71.9 19.7 70.9 20 69.9 20.4 69.1 20.7 68.4 21 67.9 20.8 67.5 20.6 67 20.4 66.6 20.2 66.1 20.1 65.7 20 65.2 19.9 64.7 19.9 64.2 19.9 63.8 19.9 63.3 19.9 62.8 19.9 62.3 20 61.9 20.1 61.4 20.2 61 20.4 60.5 20.6 60.1 20.8 59.6 21 59.2 21.2 58.8 21.5 58.4 21.8 58.1 22.1 57.7 22.4 57.4 22.7 57 23.1 56.8 23.4 56.5 23.8 56.2 24.2 56 24.6 55.8 25.1 55.6 25.5 55.4 25.9 55.2 26.4 55.1 26.9 55 27.3";

        public static Bitmap Logo(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            string[] n = TomoeTail.Split(' ');
            var tail = new PointF[n.Length / 2];
            for (int i = 0; i < tail.Length; i++)
                tail[i] = new PointF(float.Parse(n[2 * i], CultureInfo.InvariantCulture), float.Parse(n[2 * i + 1], CultureInfo.InvariantCulture));
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 124f, size / 124f);
                g.TranslateTransform(-2, -2);
                using (var iris = new SolidBrush(Color.FromArgb(195, 0, 0))) g.FillEllipse(iris, 6, 6, 116, 116);
                using (var rim = new Pen(Color.Black, 4.5f)) g.DrawEllipse(rim, 6, 6, 116, 116);
                using (var ring = new Pen(Color.Black, 3.2f)) g.DrawEllipse(ring, 29, 29, 70, 70);
                for (int i = 0; i < 3; i++)
                {
                    var st = g.Save();
                    g.TranslateTransform(64, 64);
                    g.RotateTransform(120 * i);
                    g.TranslateTransform(-64, -64);
                    g.FillEllipse(Brushes.Black, 64 - 9.14f, 29 - 9.14f, 18.28f, 18.28f);
                    g.FillPolygon(Brushes.Black, tail);
                    g.Restore(st);
                }
                g.FillEllipse(Brushes.Black, 50, 50, 28, 28);
            }
            return bmp;
        }
    }

    // ----- shortcuts -------------------------------------------------------------

    /// Capture shortcuts as text, e.g. "Shift+Space" or "Ctrl+Alt+KeyS". Key names
    /// are the W3C KeyboardEvent.code names, as Shot has always stored them.
    static class Shortcut
    {
        public const string Default = "Shift+Space";
        static readonly Dictionary<string, Keys> codes = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase);

        static Shortcut()
        {
            for (char c = 'A'; c <= 'Z'; c++) codes["Key" + c] = (Keys)c;
            for (int i = 0; i <= 9; i++) { codes["Digit" + i] = Keys.D0 + i; codes["Numpad" + i] = Keys.NumPad0 + i; }
            for (int i = 1; i <= 24; i++) codes["F" + i] = Keys.F1 + i - 1;
            string[] names = { "Space", "Enter", "Tab", "Backspace", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
                "ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "PrintScreen", "Pause", "ScrollLock", "Backquote", "Minus",
                "Equal", "BracketLeft", "BracketRight", "Backslash", "Semicolon", "Quote", "Comma", "Period", "Slash",
                "NumpadAdd", "NumpadSubtract", "NumpadMultiply", "NumpadDivide", "NumpadDecimal" };
            Keys[] keys = { Keys.Space, Keys.Enter, Keys.Tab, Keys.Back, Keys.Insert, Keys.Delete, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown,
                Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.PrintScreen, Keys.Pause, Keys.Scroll, Keys.Oem3, Keys.OemMinus,
                Keys.Oemplus, Keys.OemOpenBrackets, Keys.Oem6, Keys.Oem5, Keys.Oem1, Keys.Oem7, Keys.Oemcomma, Keys.OemPeriod, Keys.Oem2,
                Keys.Add, Keys.Subtract, Keys.Multiply, Keys.Divide, Keys.Decimal };
            for (int i = 0; i < names.Length; i++) codes[names[i]] = keys[i];
        }

        public static string CodeOf(Keys k)
        {
            foreach (var kv in codes) if (kv.Value == k) return kv.Key;
            return null;
        }

        public static bool IsModifier(Keys k)
        {
            return k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin
                || k == Keys.LShiftKey || k == Keys.RShiftKey || k == Keys.LControlKey || k == Keys.RControlKey || k == Keys.LMenu || k == Keys.RMenu;
        }

        /// RegisterHotKey's modifier flags and virtual key for a shortcut.
        public static bool Parse(string hk, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (string raw in hk.Split('+'))
            {
                string t = raw.Trim().ToLowerInvariant();
                if (t == "ctrl" || t == "control") mods |= 2;
                else if (t == "alt") mods |= 1;
                else if (t == "shift") mods |= 4;
                else if (t == "super" || t == "win" || t == "meta") mods |= 8;
                else
                {
                    Keys k;
                    if (vk != 0 || !codes.TryGetValue(raw.Trim(), out k)) return false;
                    vk = (uint)k;
                }
            }
            return vk != 0;
        }

        static bool StandaloneOk(string code)
        {
            if (code == "PrintScreen" || code == "Pause" || code == "ScrollLock" || code == "Insert") return true;
            int n;
            return code.Length > 1 && code[0] == 'F' && int.TryParse(code.Substring(1), out n);
        }

        /// Turn a key press into a shortcut, or explain why it can't be one.
        public static string FromPress(bool ctrl, bool alt, bool shift, bool win, string code, out string error)
        {
            error = null;
            if (!(ctrl || alt || shift || win) && !StandaloneOk(code))
                error = PrettyKey(code) + " alone would block typing. Add Ctrl, Alt, Shift or Win.";
            else if (shift && !ctrl && !alt && !win && code.StartsWith("Key"))
                error = "Shift + a letter would block capital letters. Add Ctrl or Alt.";
            if (error != null) return null;
            var parts = new List<string>();
            if (ctrl) parts.Add("Ctrl");
            if (alt) parts.Add("Alt");
            if (shift) parts.Add("Shift");
            if (win) parts.Add("Super");
            parts.Add(code);
            return string.Join("+", parts.ToArray());
        }

        /// The shortcut as separate key labels for display: ["Shift", "Space"].
        public static List<string> Keycaps(string hk)
        {
            var caps = new List<string>();
            foreach (string raw in hk.Split('+'))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                string l = t.ToLowerInvariant();
                caps.Add(l == "ctrl" || l == "control" ? "Ctrl" : l == "alt" ? "Alt" : l == "shift" ? "Shift"
                    : l == "super" || l == "win" || l == "meta" ? "Win" : PrettyKey(t));
            }
            return caps;
        }

        public static string Pretty(string hk) { return string.Join(" + ", Keycaps(hk).ToArray()); }

        public static string PrettyKey(string code)
        {
            if (code.StartsWith("Key") && code.Length == 4) return code.Substring(3);
            if (code.StartsWith("Digit") && code.Length == 6) return code.Substring(5);
            if (code.StartsWith("Numpad")) return "Num " + code.Substring(6);
            if (code.StartsWith("Arrow")) return code.Substring(5);
            switch (code)
            {
                case "PrintScreen": return "Print Screen";
                case "PageUp": return "Page Up";
                case "PageDown": return "Page Down";
                case "ScrollLock": return "Scroll Lock";
                case "Backquote": return "`";
                case "Minus": return "-";
                case "Equal": return "=";
                case "BracketLeft": return "[";
                case "BracketRight": return "]";
                case "Backslash": return "\\";
                case "Semicolon": return ";";
                case "Quote": return "'";
                case "Comma": return ",";
                case "Period": return ".";
                case "Slash": return "/";
                default: return code;
            }
        }
    }

    // ----- settings file -----------------------------------------------------------

    /// A tiny key = value file in the data folder beside Shot.ps1. People change it
    /// in the Settings window; unknown keys are ignored, bad values fall back.
    class Config
    {
        public string Hotkey = Shortcut.Default;
        public string SaveDir = DefaultSaveDir;
        internal static string DefaultSaveDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Shot"); } }
        /// Save button shows a dialog (true) or saves straight into SaveDir.
        public bool AskWhere = true;
        public bool CopyOnSave;
        /// Pins stay on screen during a capture (true), or step aside so they are not in it.
        public bool PinsInShots;
        public Color Color = Ui.Palette[0];
        /// The highlighter keeps its own colour so it stays yellow by default.
        public Color Marker = Ui.Palette[2];
        public int Size = 2;
        /// The colour panel's 16 custom slots, as ColorDialog keeps them (0x00BBGGRR).
        public int[] CustomColors = new int[0];
        public const int MaxSize = 10;

        public static Config Parse(string text)
        {
            var c = new Config();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq < 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim().Trim('"');
                Color col;
                int n;
                switch (k)
                {
                    case "hotkey": if (v.Length > 0) c.Hotkey = v; break;
                    case "save_dir": if (v.Length > 0) c.SaveDir = Local(v); break;
                    case "save_mode": c.AskWhere = !v.Equals("folder", StringComparison.OrdinalIgnoreCase); break;
                    case "copy_on_save": c.CopyOnSave = v == "true" || v == "yes" || v == "1"; break;
                    case "pins_in_shots": c.PinsInShots = v == "true" || v == "yes" || v == "1"; break;
                    case "color": if (Ui.TryHex(v, out col)) c.Color = col; break;
                    case "highlighter": if (Ui.TryHex(v, out col)) c.Marker = col; break;
                    case "size": if (int.TryParse(v, out n)) c.Size = Ui.Clamp(n, 1, MaxSize); break;
                    case "custom_colors":
                        var list = new List<int>();
                        foreach (string h in v.Split(',')) if (list.Count < 16 && Ui.TryHex(h, out col)) list.Add(col.R | col.G << 8 | col.B << 16);
                        c.CustomColors = list.ToArray();
                        break;
                }
            }
            return c;
        }

        public string Render()
        {
            return "# Shot settings, managed by Shot's Settings window (tray icon -> Settings).\r\nversion = 2\r\n\r\n" +
                "# Capture shortcut, e.g. Shift+Space, PrintScreen, Ctrl+Alt+KeyS\r\nhotkey = " + Hotkey + "\r\n\r\n" +
                "# Where screenshots are saved. <Pictures> and %USERPROFILE% are whoever uses this copy.\r\nsave_dir = " + Portable(SaveDir) + "\r\n" +
                "# ask = show a Save dialog; folder = save straight into save_dir\r\nsave_mode = " + (AskWhere ? "ask" : "folder") + "\r\n" +
                "# Also copy the image to the clipboard when saving (true/false)\r\ncopy_on_save = " + (CopyOnSave ? "true" : "false") + "\r\n" +
                "# Keep pins on screen, and in the picture, when capturing (true/false)\r\npins_in_shots = " + (PinsInShots ? "true" : "false") + "\r\n\r\n" +
                "# Last used drawing style (updated automatically).\r\ncolor = " + Ui.ToHex(Color) + "\r\nhighlighter = " + Ui.ToHex(Marker) +
                "\r\nsize = " + Size + "\r\ncustom_colors = " + string.Join(",", Array.ConvertAll(CustomColors,
                    v => Ui.ToHex(Color.FromArgb(v & 255, (v >> 8) & 255, (v >> 16) & 255)))) + "\r\n";
        }

        // The folder is written for whoever uses this copy, so a copy passed to a friend saves
        // into their Pictures: <Pictures>\Shot, %USERPROFILE%\..., or a path outside any profile.
        static string Profile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        static bool Under(string path, string dir)
        {
            return dir.Length > 0 && (path.Equals(dir, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }

        internal static string Portable(string dir)
        {
            string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (Under(dir, pics)) return "<Pictures>" + dir.Substring(pics.TrimEnd('\\').Length);
            if (Under(dir, Profile)) return "%USERPROFILE%" + dir.Substring(Profile.TrimEnd('\\').Length);
            return dir;
        }

        internal static string Local(string v)
        {
            if (v.StartsWith("<Pictures>", StringComparison.OrdinalIgnoreCase))
                v = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures).TrimEnd('\\') + v.Substring("<Pictures>".Length);
            v = Environment.ExpandEnvironmentVariables(v);
            // Written on someone else's PC, inside their profile (C:\Users\them\...): that is not
            // this person's folder, so use their own Pictures instead. C:\Users\Public is shared.
            string users = Path.GetDirectoryName(Profile.TrimEnd('\\')) ?? "";
            if (Under(v, users) && !Under(v, Profile) && !Under(v, Path.Combine(users, "Public"))) return DefaultSaveDir;
            return v;
        }

        public static Config Load(string path, out bool first)
        {
            first = !File.Exists(path);
            if (!first) return Parse(File.ReadAllText(path));
            var c = new Config();
            try { c.Save(path); } catch { }
            return c;
        }

        /// Written to a new file that then takes the old one's place, so a crash or a full disk
        /// mid-write never leaves half a settings file.
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".new";
            File.WriteAllText(tmp, Render());
            try { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); }
            catch (IOException) { File.Copy(tmp, path, true); File.Delete(tmp); }
        }
    }

    // ----- annotations -------------------------------------------------------------

    enum Tool { Select, Pen, Marker, Line, Arrow, Rect, Ellipse, Text, Blur, Step }

    enum Cmd { None, Copy, Save, QuickSave, Pin, Ocr, Cancel }

    /// One thing drawn on a capture. Width is the stroke width for lines and
    /// shapes, font size for text, radius for steps, blur radius for blur.
    class Annot
    {
        public Tool Kind;
        public List<PointF> Pts = new List<PointF>();
        public PointF A, B;
        public Color Color;
        public float Width;
        public string Text = "";
        public int N;

        public bool IsEffect { get { return Kind == Tool.Marker || Kind == Tool.Blur; } }
        public RectangleF R { get { return RectangleF.FromLTRB(Math.Min(A.X, B.X), Math.Min(A.Y, B.Y), Math.Max(A.X, B.X), Math.Max(A.Y, B.Y)); } }

        /// Draw onto g. Blur and highlighter change what is underneath, so they
        /// read the picture's current pixels from `pic`.
        public void Draw(Graphics g, Bitmap pic)
        {
            float w = Math.Max(1f, Width);
            if (IsEffect)
            {
                Rectangle at;
                using (var patch = Effect(pic, out at))
                    if (patch != null) g.DrawImage(patch, at, 0, 0, at.Width, at.Height, GraphicsUnit.Pixel);
                return;
            }
            using (var pen = Ui.RoundPen(Color, w))
            {
                switch (Kind)
                {
                    case Tool.Pen: Stroke(g, pen); break;
                    case Tool.Line: g.DrawLine(pen, A, A == B ? new PointF(B.X + 0.01f, B.Y) : B); break;
                    case Tool.Arrow: DrawArrow(g, w); break;
                    case Tool.Rect: var r = R; g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); break;
                    case Tool.Ellipse: g.DrawEllipse(pen, R); break;
                    case Tool.Text: using (var b = new SolidBrush(Color)) g.DrawString(Text, Ui.Font(w), b, A, Ui.Fmt); break;
                    case Tool.Step: DrawStep(g, w); break;
                }
            }
        }

        void Stroke(Graphics g, Pen pen)
        {
            if (Pts.Count == 1)
                using (var b = new SolidBrush(pen.Color)) g.FillEllipse(b, Pts[0].X - pen.Width / 2, Pts[0].Y - pen.Width / 2, pen.Width, pen.Width);
            else if (Pts.Count > 1) g.DrawLines(pen, Pts.ToArray());
        }

        void DrawArrow(Graphics g, float w)
        {
            float dx = B.X - A.X, dy = B.Y - A.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) return;
            float ux = dx / len, uy = dy / len, head = Math.Min(w * 3 + 10, len), half = head * 0.5f;
            var bas = new PointF(B.X - ux * head, B.Y - uy * head);
            using (var pen = Ui.RoundPen(Color, w)) g.DrawLine(pen, A, new PointF(bas.X + ux, bas.Y + uy));
            var tri = new[] { B, new PointF(bas.X - uy * half, bas.Y + ux * half), new PointF(bas.X + uy * half, bas.Y - ux * half) };
            using (var b = new SolidBrush(Color)) g.FillPolygon(b, tri);
            // Soften the tip so it matches the round shaft.
            using (var pen = Ui.RoundPen(Color, Math.Max(1, w * 0.5f))) g.DrawPolygon(pen, tri);
        }

        void DrawStep(Graphics g, float r)
        {
            using (var b = new SolidBrush(Color)) g.FillEllipse(b, A.X - r, A.Y - r, 2 * r, 2 * r);
            using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1.5f, r * 0.12f))) g.DrawEllipse(pen, A.X - r, A.Y - r, 2 * r, 2 * r);
            using (var b = new SolidBrush(Ui.Contrast(Color)))
            using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(N.ToString(), Ui.Font(r * 1.15f, true), b, new RectangleF(A.X - r, A.Y - r, 2 * r, 2 * r), f);
        }

        /// Pixel bounds touched by this annotation, generously.
        public Rectangle Bounds()
        {
            float pad = Width + 2, x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            var pts = new List<PointF>(Pts);
            if (Kind != Tool.Pen && Kind != Tool.Marker) pts.Add(A);
            if (Kind != Tool.Pen && Kind != Tool.Marker && Kind != Tool.Step && Kind != Tool.Text) pts.Add(B);
            if (Kind == Tool.Text) { var s = Ui.Measure(Text, Ui.Font(Width)); pts.Add(new PointF(A.X + s.Width, A.Y + s.Height)); }
            foreach (var p in pts) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
            if (x0 > x1) return Rectangle.Empty;
            return Rectangle.FromLTRB((int)Math.Floor(x0 - pad), (int)Math.Floor(y0 - pad), (int)Math.Ceiling(x1 + pad), (int)Math.Ceiling(y1 + pad));
        }

        /// Blur or highlighter: the changed pixels as a patch to draw at `at`.
        public Bitmap Effect(Bitmap pic, out Rectangle at)
        {
            var area = new Rectangle(0, 0, pic.Width, pic.Height);
            if (Kind == Tool.Blur)
            {
                var r = R;
                at = Rectangle.Intersect(Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom)), area);
                return at.Width < 1 || at.Height < 1 ? null : Blur(pic, at, Math.Max(2, (int)Math.Round(Width)));
            }
            at = Rectangle.Intersect(Bounds(), area);
            return at.Width < 1 || at.Height < 1 ? null : Highlight(pic, at);
        }

        // Shrink and grow back smoothly: text underneath becomes unreadable, and
        // it is cheap enough to preview live.
        static Bitmap Blur(Bitmap pic, Rectangle at, int f)
        {
            var patch = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppPArgb);
            using (var small = new Bitmap(Math.Max(1, at.Width / f), Math.Max(1, at.Height / f), PixelFormat.Format32bppPArgb))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(pic, new Rectangle(0, 0, small.Width, small.Height), at.X, at.Y, at.Width, at.Height, GraphicsUnit.Pixel, ia);
                }
                using (var g = Graphics.FromImage(patch))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(small, new Rectangle(0, 0, at.Width, at.Height), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return patch;
        }

        // A real highlighter multiplies: dark text stays readable under the ink.
        Bitmap Highlight(Bitmap pic, Rectangle at)
        {
            var patch = pic.Clone(at, PixelFormat.Format32bppArgb);
            using (var mask = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(mask))
                using (var pen = Ui.RoundPen(Color.White, Math.Max(1f, Width)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TranslateTransform(-at.X, -at.Y);
                    Stroke(g, pen);
                }
                var full = new Rectangle(0, 0, at.Width, at.Height);
                var pd = patch.LockBits(full, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                var md = mask.LockBits(full, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var px = new byte[pd.Stride * at.Height];
                var mk = new byte[md.Stride * at.Height];
                Marshal.Copy(pd.Scan0, px, 0, px.Length);
                Marshal.Copy(md.Scan0, mk, 0, mk.Length);
                float cb = Color.B / 255f, cg = Color.G / 255f, cr = Color.R / 255f;
                for (int i = 0; i < px.Length; i += 4)
                {
                    float k = mk[i + 3] / 255f * (200f / 255f);
                    if (k <= 0) continue;
                    px[i] = (byte)(px[i] * (1 - k + k * cb));
                    px[i + 1] = (byte)(px[i + 1] * (1 - k + k * cg));
                    px[i + 2] = (byte)(px[i + 2] * (1 - k + k * cr));
                }
                Marshal.Copy(px, 0, pd.Scan0, px.Length);
                patch.UnlockBits(pd);
                mask.UnlockBits(md);
            }
            return patch;
        }
    }

    // ----- the toolbar ---------------------------------------------------------------

    /// Items: 0-9 tools, 10 colour, 20-27 swatches, 30 undo, 31 redo, 32 OCR,
    /// 33 pin, 34 save, 35 copy, 36 close.
    class Bar
    {
        public Rectangle Rect, Pal;
        public bool HasPal;
        public int Btn;
        public List<int> Items = new List<int>();
        public List<Rectangle> Rects = new List<Rectangle>();
        static readonly int[][] Groups = { new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 10 }, new[] { 30, 31 }, new[] { 32, 33, 34, 35, 36 } };
        public const string ToolKeys = "vphlaretbn";

        public static Bar Layout(Rectangle sel, Rectangle scr, float sc, bool palette)
        {
            Func<float, int> s = v => (int)Math.Round(v * sc);
            int btn = s(34), pad = s(4), sep = s(9), gap = s(8), n = 0;
            foreach (var grp in Groups) n += grp.Length;
            int w = n * btn + (Groups.Length - 1) * sep + pad * 2, h = btn + pad * 2;
            int x = Ui.Clamp(sel.Right - w, scr.X, Math.Max(scr.X, scr.Right - w));
            int below = sel.Bottom + gap, above = sel.Y - gap - h;
            int y = below + h <= scr.Bottom ? below : above >= scr.Y ? above : Math.Max(sel.Bottom - gap - h, scr.Y);
            var b = new Bar { Rect = new Rectangle(x, y, w, h), Btn = btn };
            int bx = x + pad;
            for (int gi = 0; gi < Groups.Length; gi++)
            {
                if (gi > 0) bx += sep;
                foreach (int it in Groups[gi]) { b.Items.Add(it); b.Rects.Add(new Rectangle(bx, y + pad, btn, btn)); bx += btn; }
            }
            if (palette)
            {
                int pw = 9 * btn + pad * 2, under = b.Rect.Bottom + s(4);
                int px = Ui.Clamp(b.RectOf(10).X - pad, scr.X, Math.Max(scr.X, scr.Right - pw));
                int py = b.Rect.Y > sel.Y && under + h <= scr.Bottom ? under : Math.Max(b.Rect.Y - s(4) - h, scr.Y);
                b.HasPal = true;
                b.Pal = new Rectangle(px, py, pw, h);
                // Swatches 20-27, then 28: any colour, from the full colour panel.
                for (int i = 0; i < 9; i++) { b.Items.Add(20 + i); b.Rects.Add(new Rectangle(px + pad + i * btn, py + pad, btn, btn)); }
            }
            return b;
        }

        public bool Contains(Point p) { return Rect.Contains(p) || (HasPal && Pal.Contains(p)); }
        public int Hit(Point p)
        {
            for (int i = Rects.Count - 1; i >= 0; i--) if (Rects[i].Contains(p)) return Items[i];
            return -1;
        }
        public Rectangle RectOf(int item) { int i = Items.IndexOf(item); return i < 0 ? Rectangle.Empty : Rects[i]; }

        public static string Label(int it)
        {
            string[] names = { "Move / resize", "Pen", "Highlighter", "Line", "Arrow", "Rectangle", "Ellipse", "Text", "Blur", "Numbered step" };
            if (it < 10) return names[it] + "  (" + char.ToUpper(ToolKeys[it]) + ")";
            if (it == 10) return "Colour  (1-8, 0 = any)  \u00b7  size: wheel or [ ]";
            if (it == 28) return "Any colour\u2026  (0)";
            if (it < 30) return "Colour " + (it - 19);
            string[] actions = { "Undo  (Ctrl+Z)", "Redo  (Ctrl+Y)", "Copy text (OCR)  (Ctrl+T)", "Pin to screen  (Ctrl+P)", "Save  (Ctrl+S)", "Copy  (Ctrl+C / Enter)", "Close  (Esc)" };
            return actions[it - 30];
        }

        /// Tiny SVG-like path language for icons: M x y, L x y, C x1 y1 x2 y2 x y, Z.
        public static GraphicsPath IconPath(string d)
        {
            var p = new GraphicsPath();
            string[] t = d.Split(' ');
            Func<int, float> f = i => float.Parse(t[i], CultureInfo.InvariantCulture);
            PointF cur = PointF.Empty;
            for (int i = 0; i < t.Length; )
            {
                string c = t[i++];
                if (c == "M") { cur = new PointF(f(i), f(i + 1)); i += 2; p.StartFigure(); }
                else if (c == "L") { var n = new PointF(f(i), f(i + 1)); i += 2; p.AddLine(cur, n); cur = n; }
                else if (c == "C") { var n = new PointF(f(i + 4), f(i + 5)); p.AddBezier(cur, new PointF(f(i), f(i + 1)), new PointF(f(i + 2), f(i + 3)), n); i += 6; cur = n; }
                else if (c == "Z") p.CloseFigure();
            }
            return p;
        }
    }

    // ----- the capture editor ------------------------------------------------------------

    enum Drag { None, Selecting, Moving, Resizing, Drawing }

    /// One borderless window over every monitor: pick a region, annotate it, then
    /// hand a command to App. Coordinates are physical pixels of the capture.
    class Overlay : Form
    {
        Bitmap baseImg, dimmed, composite;
        readonly Rectangle screen;
        readonly List<Rectangle> windows = new List<Rectangle>(), monitors;
        readonly List<float> scales;
        readonly bool ocr;

        internal bool HasSel;
        internal Rectangle Sel;
        internal readonly List<Annot> Annots = new List<Annot>();
        readonly List<Annot> redo = new List<Annot>();
        Drag drag;
        Point dragStart;
        bool moved;
        Rectangle orig;
        int handle;
        Annot cur;
        bool editing;
        PointF textAt;
        string text = "";

        internal Tool Tool;
        internal Color StyleColor, StyleMarker;
        internal int StyleSize;
        bool paletteOpen;
        bool hasCursor;
        Point cursor;
        int hover = -1;
        Rectangle lastChrome;
        Point lastCursor;

        public Overlay(Bitmap shot, Rectangle virt, List<Rectangle> wins, List<Rectangle> mons, List<float> monScales, Config style, bool ocrAvailable)
        {
            baseImg = shot;
            screen = new Rectangle(0, 0, shot.Width, shot.Height);
            foreach (var w in wins)
            {
                var r = Rectangle.Intersect(w, screen);
                if (r.Width > 8 && r.Height > 8) windows.Add(r);
            }
            monitors = mons;
            scales = monScales;
            ocr = ocrAvailable;
            StyleColor = style.Color;
            StyleMarker = style.Marker;
            StyleSize = Ui.Clamp(style.Size, 1, Config.MaxSize);
            dimmed = Darker(shot, 1 - Ui.Dim);

            Text = "Shot";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = virt;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        /// A copy with every colour times k, done on the pixels a row at a time: several times
        /// faster than a GDI+ colour matrix, and the capture shows that much sooner.
        static Bitmap Darker(Bitmap shot, float k)
        {
            var r = new Rectangle(0, 0, shot.Width, shot.Height);
            var dark = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            var lut = new byte[256];
            for (int i = 0; i < 256; i++) lut[i] = (byte)(i * k + 0.5f);
            var from = shot.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            var to = dark.LockBits(r, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var row = new byte[from.Stride];
                for (int y = 0; y < shot.Height; y++)
                {
                    Marshal.Copy(new IntPtr(from.Scan0.ToInt64() + (long)y * from.Stride), row, 0, row.Length);
                    for (int x = 0; x < row.Length; x += 4) { row[x] = lut[row[x]]; row[x + 1] = lut[row[x + 1]]; row[x + 2] = lut[row[x + 2]]; }
                    Marshal.Copy(row, 0, new IntPtr(to.Scan0.ToInt64() + (long)y * to.Stride), row.Length);
                }
            }
            finally { shot.UnlockBits(from); dark.UnlockBits(to); }
            return dark;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                baseImg.Dispose();
                dimmed.Dispose();
                if (composite != null) composite.Dispose();
            }
            base.Dispose(disposing);
        }

        // ----- sizes, scaled for the monitor in use ---------------------------------

        Rectangle Mon(Point p)
        {
            for (int i = 0; i < monitors.Count; i++) if (monitors[i].Contains(p)) return monitors[i];
            return monitors.Count > 0 ? monitors[0] : screen;
        }

        Point FocusPt() { return HasSel ? new Point(Sel.X + Sel.Width / 2, Sel.Y + Sel.Height / 2) : hasCursor ? cursor : Point.Empty; }

        float Sc()
        {
            var p = FocusPt();
            for (int i = 0; i < monitors.Count; i++) if (monitors[i].Contains(p)) return scales[i];
            return scales.Count > 0 ? scales[0] : 1f;
        }

        float WidthFor(Tool t)
        {
            float s = StyleSize, k = Sc();
            switch (t)
            {
                case Tool.Marker: return (8 + s * 4) * k;
                case Tool.Text: return (12 + s * 4) * k;
                case Tool.Blur: return (4 + s * 2) * k;
                case Tool.Step: return (9 + s * 2) * k;
                default: return (1 + s * 1.5f) * k;
            }
        }

        Color CurColor() { return Tool == Tool.Marker ? StyleMarker : StyleColor; }
        void SetColor(Color c) { if (Tool == Tool.Marker) StyleMarker = c; else StyleColor = c; }

        Bar GetBar()
        {
            if (!HasSel || drag == Drag.Selecting) return null;
            return Bar.Layout(Sel, Mon(FocusPt()), Sc(), paletteOpen);
        }

        /// The full Windows colour panel: a spectrum, any RGB or HSL value, and 16
        /// custom slots that Shot remembers.
        void PickColor()
        {
            paletteOpen = false;
            using (var d = new ColorDialog { FullOpen = true, AnyColor = true, Color = CurColor(), CustomColors = App.Cfg.CustomColors })
            {
                if (d.ShowDialog(this) == DialogResult.OK) SetColor(Color.FromArgb(255, d.Color));
                App.Cfg.CustomColors = d.CustomColors;
                App.SaveConfig();
            }
            Activate();
            Invalidate();
        }

        static Point ClampTo(Rectangle r, Point p) { return new Point(Ui.Clamp(p.X, r.X, r.Right), Ui.Clamp(p.Y, r.Y, r.Bottom)); }
        static Rectangle FromPoints(Point a, Point b) { return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)); }
        static double Dist(Point a, Point b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
        static PointF Snap45(Point a, Point b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            double ang = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
            return new PointF((float)(a.X + len * Math.Cos(ang)), (float)(a.Y + len * Math.Sin(ang)));
        }
        static PointF SnapSquare(Point a, Point b)
        {
            int dx = b.X - a.X, dy = b.Y - a.Y, s = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new PointF(a.X + s * Math.Sign(dx), a.Y + s * Math.Sign(dy));
        }

        // ----- input ----------------------------------------------------------------

        internal void MouseMoveAt(Point p)
        {
            int oldHover = hover;
            cursor = p;
            hasCursor = true;
            var bar = GetBar();
            hover = bar != null ? bar.Hit(p) : -1;
            bool shift = (ModifierKeys & Keys.Shift) != 0;
            switch (drag)
            {
                case Drag.Selecting:
                    if (!moved && Dist(dragStart, p) >= 3) moved = true;
                    if (moved) { Sel = FromPoints(ClampTo(screen, dragStart), ClampTo(screen, p)); HasSel = true; }
                    break;
                case Drag.Moving:
                    Sel = new Rectangle(Ui.Clamp(orig.X + p.X - dragStart.X, 0, screen.Width - orig.Width),
                        Ui.Clamp(orig.Y + p.Y - dragStart.Y, 0, screen.Height - orig.Height), orig.Width, orig.Height);
                    break;
                case Drag.Resizing:
                    {
                        int dx = p.X - dragStart.X, dy = p.Y - dragStart.Y, x0 = orig.X, y0 = orig.Y, x1 = orig.Right, y1 = orig.Bottom;
                        if (handle <= 2) y0 += dy;
                        if (handle >= 4 && handle <= 6) y1 += dy;
                        if (handle == 0 || handle >= 6) x0 += dx;
                        if (handle >= 2 && handle <= 4) x1 += dx;
                        var r = FromPoints(ClampTo(screen, new Point(x0, y0)), ClampTo(screen, new Point(x1, y1)));
                        Sel = new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height));
                        break;
                    }
                case Drag.Drawing:
                    {
                        var q = ClampTo(HasSel ? Sel : screen, p);
                        switch (cur.Kind)
                        {
                            case Tool.Pen:
                            case Tool.Marker:
                                if (shift) { if (cur.Pts.Count > 1) cur.Pts.RemoveRange(1, cur.Pts.Count - 1); cur.Pts.Add(q); }
                                else
                                {
                                    var l = cur.Pts[cur.Pts.Count - 1];
                                    if (Math.Abs(l.X - q.X) + Math.Abs(l.Y - q.Y) >= 1.5f) cur.Pts.Add(q);
                                }
                                break;
                            case Tool.Line:
                            case Tool.Arrow: cur.B = shift ? Snap45(dragStart, q) : q; break;
                            case Tool.Rect:
                            case Tool.Ellipse: cur.B = shift ? SnapSquare(dragStart, q) : q; break;
                            case Tool.Blur: cur.B = q; break;
                        }
                        break;
                    }
            }
            // Only redraw when something on screen follows the mouse.
            if (drag != Drag.None || hover != oldHover || !HasSel || Tool == Tool.Pen || Tool == Tool.Marker) Changed();
            UpdateCursor();
        }

        internal Cmd MouseDownAt(MouseButtons b, Point p)
        {
            cursor = p;
            hasCursor = true;
            Cmd c = b == MouseButtons.Left ? LeftDown(p) : b == MouseButtons.Right ? RightDown() : Cmd.None;
            Changed();
            return c;
        }

        Cmd LeftDown(Point p)
        {
            if (!HasSel) { StartSelecting(p); return Cmd.None; }
            var bar = GetBar();
            if (bar != null)
            {
                int item = bar.Hit(p);
                if (item >= 0) return ClickItem(item);
                if (bar.Contains(p)) return Cmd.None;
            }
            paletteOpen = false;
            int h = HandleAt(p);
            if (h >= 0)
            {
                CommitText();
                drag = Drag.Resizing; handle = h; orig = Sel; dragStart = p;
                return Cmd.None;
            }
            if (!Sel.Contains(p))
            {
                CommitText();
                // Start over with a fresh region; annotations stay where they are.
                if (Tool == Tool.Select) { HasSel = false; StartSelecting(p); }
                return Cmd.None;
            }
            switch (Tool)
            {
                case Tool.Select: drag = Drag.Moving; dragStart = p; orig = Sel; break;
                case Tool.Text:
                    CommitText();
                    editing = true;
                    text = "";
                    textAt = new PointF(p.X, p.Y - Ui.LineHeight(Ui.Font(WidthFor(Tool.Text))) / 2);
                    break;
                case Tool.Step:
                    {
                        CommitText();
                        int n = 0;
                        foreach (var a in Annots) if (a.Kind == Tool.Step) n = Math.Max(n, a.N);
                        Push(new Annot { Kind = Tool.Step, A = p, N = n + 1, Color = CurColor(), Width = WidthFor(Tool.Step) });
                        break;
                    }
                default:
                    CommitText();
                    cur = new Annot { Kind = Tool, A = p, B = p, Color = CurColor(), Width = WidthFor(Tool) };
                    if (Tool == Tool.Pen || Tool == Tool.Marker) cur.Pts.Add(p);
                    drag = Drag.Drawing;
                    dragStart = p;
                    break;
            }
            return Cmd.None;
        }

        void StartSelecting(Point p) { drag = Drag.Selecting; dragStart = p; moved = false; }

        Cmd RightDown()
        {
            if (drag == Drag.Drawing) drag = Drag.None;
            else if (editing) CommitText();
            else if (paletteOpen) paletteOpen = false;
            else if (HasSel) Reset();
            else return Cmd.Cancel;
            return Cmd.None;
        }

        void Reset()
        {
            CommitText();
            HasSel = false;
            Annots.Clear();
            redo.Clear();
            if (composite != null) { composite.Dispose(); composite = null; }
            drag = Drag.None;
            Tool = Tool.Select;
            paletteOpen = false;
        }

        internal Cmd MouseUpAt(MouseButtons b, Point p)
        {
            if (b != MouseButtons.Left) return Cmd.None;
            MouseMoveAt(p);
            var d = drag;
            drag = Drag.None;
            if (d == Drag.Selecting && !moved)
            {
                // A click: take the window under the cursor, else the whole monitor.
                Sel = WindowAt(p);
                if (Sel.IsEmpty) Sel = Mon(p);
                HasSel = true;
            }
            else if (d == Drag.Selecting && HasSel && (Sel.Width < 2 || Sel.Height < 2)) HasSel = false;
            else if (d == Drag.Drawing)
            {
                var r = cur.R;
                bool keep = cur.Kind == Tool.Pen || cur.Kind == Tool.Marker
                    || (cur.Kind == Tool.Blur ? r.Width >= 1 && r.Height >= 1 : Math.Sqrt(r.Width * r.Width + r.Height * r.Height) >= 2);
                if (keep) Push(cur);
                cur = null;
            }
            Changed();
            UpdateCursor();
            return Cmd.None;
        }

        internal Cmd DoubleClickAt(Point p)
        {
            var bar = GetBar();
            return HasSel && Sel.Contains(p) && (bar == null || !bar.Contains(p)) && Tool == Tool.Select ? Cmd.Copy : Cmd.None;
        }

        internal void Wheel(int lines)
        {
            if (!HasSel || lines == 0) return;
            StyleSize = Ui.Clamp(StyleSize + Math.Sign(lines), 1, Config.MaxSize);
            Changed();
        }

        static char CharOf(Keys k)
        {
            if (k >= Keys.A && k <= Keys.Z) return (char)('a' + (k - Keys.A));
            if (k >= Keys.D0 && k <= Keys.D9) return (char)('0' + (k - Keys.D0));
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return (char)('0' + (k - Keys.NumPad0));
            if (k == Keys.OemOpenBrackets) return '[';
            if (k == Keys.Oem6) return ']';
            return '\0';
        }

        internal Cmd KeyAt(Keys k, bool ctrl, bool shift)
        {
            char c = CharOf(k);
            Cmd result = Cmd.None;
            if (editing && !ctrl)
            {
                if (k == Keys.Escape) CommitText();
                else if (k == Keys.Enter) text += "\n";
                else if (k == Keys.Back && text.Length > 0) text = text.Substring(0, text.Length - 1);
            }
            else if (ctrl)
            {
                if (c == 'c' || k == Keys.Enter) result = Cmd.Copy;
                else if (c == 's') result = shift ? Cmd.QuickSave : Cmd.Save;
                else if (c == 'p') result = Cmd.Pin;
                else if (c == 't') result = ocr ? Cmd.Ocr : Cmd.None;
                else if (c == 'z') { if (shift) Redo(); else Undo(); }
                else if (c == 'y') Redo();
                else if (c == 'a') { CommitText(); Sel = Mon(hasCursor ? cursor : Point.Empty); HasSel = true; }
            }
            else if (k == Keys.Escape)
            {
                if (drag == Drag.Drawing || drag == Drag.Selecting) drag = Drag.None;
                else if (paletteOpen) paletteOpen = false;
                else result = Cmd.Cancel;
            }
            else if (k == Keys.Enter) result = Cmd.Copy;
            else if (k == Keys.F3) result = Cmd.Pin;
            else if (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down)
            {
                int d = shift ? 10 : 1;
                if (HasSel)
                {
                    int dx = k == Keys.Left ? -d : k == Keys.Right ? d : 0, dy = k == Keys.Up ? -d : k == Keys.Down ? d : 0;
                    Sel = new Rectangle(Ui.Clamp(Sel.X + dx, 0, screen.Width - Sel.Width), Ui.Clamp(Sel.Y + dy, 0, screen.Height - Sel.Height), Sel.Width, Sel.Height);
                }
            }
            else if (c != '\0' && HasSel)
            {
                int t = Bar.ToolKeys.IndexOf(c);
                if (t >= 0) SetTool((Tool)t);
                else if (c >= '1' && c <= '8') SetColor(Ui.Palette[c - '1']);
                else if (c == '0') PickColor();
                else if (c == '[') Wheel(-1);
                else if (c == ']') Wheel(1);
            }
            Changed();
            UpdateCursor();
            return result;
        }

        /// Text typed by the user, already composed by the keyboard layout.
        internal void TextInput(char ch)
        {
            if (!editing || char.IsControl(ch)) return;
            text += ch;
            Changed();
        }

        void SetTool(Tool t) { CommitText(); Tool = t; paletteOpen = false; }

        Cmd ClickItem(int item)
        {
            if (item < 10) SetTool((Tool)item);
            else if (item == 10) paletteOpen = !paletteOpen;
            else if (item == 28) PickColor();
            else if (item < 30) { SetColor(Ui.Palette[item - 20]); paletteOpen = false; }
            else
            {
                paletteOpen = false;
                switch (item)
                {
                    case 30: Undo(); break;
                    case 31: Redo(); break;
                    case 32: return ocr ? Cmd.Ocr : Cmd.None;
                    case 33: return Cmd.Pin;
                    case 34: return Cmd.Save;
                    case 35: return Cmd.Copy;
                    case 36: return Cmd.Cancel;
                }
            }
            return Cmd.None;
        }

        // ----- annotation stack ------------------------------------------------------

        /// What the selection shows: the capture plus annotations.
        Bitmap Picture() { return composite ?? baseImg; }

        void BurnIn(Annot a)
        {
            if (composite == null) composite = baseImg.Clone(screen, PixelFormat.Format32bppPArgb);
            Rectangle at = Rectangle.Empty;
            Bitmap patch = a.IsEffect ? a.Effect(composite, out at) : null;
            using (var g = Graphics.FromImage(composite))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (patch != null) { g.DrawImage(patch, at, 0, 0, at.Width, at.Height, GraphicsUnit.Pixel); patch.Dispose(); }
                else if (!a.IsEffect) a.Draw(g, composite);
            }
        }

        void Push(Annot a) { BurnIn(a); Annots.Add(a); redo.Clear(); }

        void CommitText()
        {
            if (!editing) return;
            editing = false;
            if (text.Trim().Length > 0) Push(new Annot { Kind = Tool.Text, A = textAt, Text = text, Color = CurColor(), Width = WidthFor(Tool.Text) });
            text = "";
        }

        internal void Undo()
        {
            if (editing) { editing = false; text = ""; return; }
            if (Annots.Count == 0) return;
            redo.Add(Annots[Annots.Count - 1]);
            Annots.RemoveAt(Annots.Count - 1);
            if (composite != null) { composite.Dispose(); composite = null; }
            foreach (var a in Annots) BurnIn(a);
        }

        internal void Redo()
        {
            if (redo.Count == 0) return;
            var a = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            BurnIn(a);
            Annots.Add(a);
        }

        // ----- queries ---------------------------------------------------------------

        Rectangle WindowAt(Point p)
        {
            foreach (var w in windows) if (w.Contains(p)) return w;
            return Rectangle.Empty;
        }

        Point[] Handles(Rectangle s)
        {
            int mx = s.X + s.Width / 2, my = s.Y + s.Height / 2;
            return new[] { new Point(s.X, s.Y), new Point(mx, s.Y), new Point(s.Right, s.Y), new Point(s.Right, my),
                new Point(s.Right, s.Bottom), new Point(mx, s.Bottom), new Point(s.X, s.Bottom), new Point(s.X, my) };
        }

        /// 0 NW, 1 N, 2 NE, 3 E, 4 SE, 5 S, 6 SW, 7 W, or -1.
        int HandleAt(Point p)
        {
            if (!HasSel) return -1;
            float tol = 7 * Sc();
            var hs = Handles(Sel);
            for (int i = 0; i < 8; i++) if (Math.Abs(hs[i].X - p.X) <= tol && Math.Abs(hs[i].Y - p.Y) <= tol) return i;
            // Edges are grabbable too, but only with the move tool so drawing near an edge still draws.
            if (Tool != Tool.Select) return -1;
            tol = 4 * Sc();
            bool inX = p.X > Sel.X && p.X < Sel.Right, inY = p.Y > Sel.Y && p.Y < Sel.Bottom;
            if (inX && Math.Abs(p.Y - Sel.Y) <= tol) return 1;
            if (inX && Math.Abs(p.Y - Sel.Bottom) <= tol) return 5;
            if (inY && Math.Abs(p.X - Sel.X) <= tol) return 7;
            if (inY && Math.Abs(p.X - Sel.Right) <= tol) return 3;
            return -1;
        }

        static Cursor HandleCursor(int h) { return h == 0 || h == 4 ? Cursors.SizeNWSE : h == 2 || h == 6 ? Cursors.SizeNESW : h == 3 || h == 7 ? Cursors.SizeWE : Cursors.SizeNS; }

        void UpdateCursor()
        {
            Cursor c;
            if (!hasCursor) c = Cursors.Default;
            else if (drag == Drag.Moving) c = Cursors.SizeAll;
            else if (drag == Drag.Resizing) c = HandleCursor(handle);
            else if (drag != Drag.None || !HasSel) c = Cursors.Cross;
            else
            {
                var bar = GetBar();
                int h = HandleAt(cursor);
                bool inside = Sel.Contains(cursor);
                if (bar != null && bar.Contains(cursor)) c = Cursors.Default;
                else if (h >= 0) c = HandleCursor(h);
                else if (Tool == Tool.Select) c = inside ? Cursors.SizeAll : Cursors.Cross;
                else if (!inside) c = Cursors.Default;
                else c = Tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
            }
            if (Cursor != c) Cursor = c;
        }

        // ----- output ------------------------------------------------------------------

        /// What Copy / Save / Pin act on: the selection; before one is made, the
        /// window under the cursor, else the monitor.
        internal Rectangle Target()
        {
            if (HasSel) return Sel;
            var w = hasCursor ? WindowAt(cursor) : Rectangle.Empty;
            return w.IsEmpty ? Mon(hasCursor ? cursor : Point.Empty) : w;
        }

        /// The target with all annotations burned in.
        internal Bitmap Export()
        {
            CommitText();
            var t = Rectangle.Intersect(Target(), screen);
            return t.Width < 1 || t.Height < 1 ? null : Picture().Clone(t, PixelFormat.Format32bppArgb);
        }

        // ----- drawing -------------------------------------------------------------------

        /// Everything that can change between frames, so only that is repainted.
        Rectangle Chrome()
        {
            float k = Sc();
            int pad = (int)(48 * k);
            var r = Rectangle.Empty;
            if (HasSel)
            {
                r = Rectangle.Inflate(Sel, pad, pad);
                var bar = GetBar();
                if (bar != null)
                {
                    r = Ui.Union(r, Rectangle.Inflate(bar.Rect, (int)(160 * k), pad));
                    if (bar.HasPal) r = Ui.Union(r, Rectangle.Inflate(bar.Pal, pad, pad));
                }
            }
            else
            {
                var w = hasCursor && drag == Drag.None ? WindowAt(cursor) : Rectangle.Empty;
                if (!w.IsEmpty) r = Rectangle.Inflate(w, 4, 4);
                r = Ui.Union(r, Rectangle.Inflate(HintRect(), 2, 2));
            }
            if (editing) r = Ui.Union(r, Rectangle.Inflate(TextBox(), pad, pad));
            return r;
        }

        void Changed()
        {
            if (!IsHandleCreated) return;
            var now = Chrome();
            if (!lastChrome.IsEmpty) Invalidate(lastChrome);
            if (!now.IsEmpty) Invalidate(now);
            // Crosshair lines span the whole screen: repaint just those strips.
            Invalidate(new Rectangle(0, lastCursor.Y - 1, screen.Width, 3));
            Invalidate(new Rectangle(lastCursor.X - 1, 0, 3, screen.Height));
            if (hasCursor && !HasSel)
            {
                Invalidate(new Rectangle(0, cursor.Y - 1, screen.Width, 3));
                Invalidate(new Rectangle(cursor.X - 1, 0, 3, screen.Height));
            }
            lastChrome = now;
            lastCursor = hasCursor && !HasSel ? cursor : new Point(-10, -10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(dimmed, clip, clip, GraphicsUnit.Pixel);
            var bright = HasSel ? Sel : drag == Drag.None && hasCursor ? WindowAt(cursor) : Rectangle.Empty;
            var lit = Rectangle.Intersect(bright, clip);
            if (lit.Width > 0 && lit.Height > 0) g.DrawImage(Picture(), lit, lit, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            if (drag == Drag.Drawing)
            {
                g.SetClip(Sel);
                cur.Draw(g, Picture());
                g.ResetClip();
            }
            if (editing) RenderTextEdit(g);
            if (HasSel) RenderSelection(g);
            else
            {
                if (!bright.IsEmpty) Frame(g, bright, 2 * Sc());
                if (hasCursor)
                    using (var b = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                    {
                        g.FillRectangle(b, 0, cursor.Y, screen.Width, 1);
                        g.FillRectangle(b, cursor.X, 0, 1, screen.Height);
                    }
                Pill(g, Hint, HintRect().X, HintRect().Y, 14 * Sc());
            }
        }

        const string Hint = "Drag to select  \u00b7  Click a window  \u00b7  Ctrl+C copy now  \u00b7  Esc to cancel";

        Rectangle HintRect()
        {
            float k = Sc();
            var sz = PillSize(Hint, 14 * k);
            var m = Mon(hasCursor ? cursor : Point.Empty);
            return new Rectangle(m.X + (int)((m.Width - sz.Width) / 2), m.Y + (int)(24 * k), (int)Math.Ceiling(sz.Width), (int)Math.Ceiling(sz.Height));
        }

        void Frame(Graphics g, Rectangle r, float w)
        {
            using (var pen = new Pen(Ui.Accent, w)) g.DrawRectangle(pen, r.X + w / 2, r.Y + w / 2, Math.Max(1, r.Width - w), Math.Max(1, r.Height - w));
        }

        SizeF PillSize(string t, float px)
        {
            var s = Ui.LabelSize(t, Ui.Font(px));
            float k = Sc();
            return new SizeF(s.Width + 16 * k, s.Height + 8 * k);
        }

        void Pill(Graphics g, string t, float x, float y, float px)
        {
            float k = Sc();
            var sz = PillSize(t, px);
            Ui.Panel(g, new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Ceiling(sz.Width), (int)Math.Ceiling(sz.Height)), 6 * k);
            Ui.Label(g, t, Ui.Font(px), Ui.Icon, x + 8 * k, y + 4 * k);
        }

        void RenderSelection(Graphics g)
        {
            float k = Sc();
            Frame(g, Sel, Math.Max(1, k));
            float hs = 7 * k;
            foreach (var c in Handles(Sel))
            {
                var r = new Rectangle((int)Math.Round(c.X - hs / 2), (int)Math.Round(c.Y - hs / 2), (int)hs, (int)hs);
                Ui.Fill(g, r, 1.5f * k, Ui.Accent);
                Ui.Fill(g, Ui.Inset(r, Math.Max(1, (int)k)), k, Color.White);
            }

            // Size label above the selection, or inside it at the top of the screen.
            string label = Sel.Width + " \u00d7 " + Sel.Height;
            var ls = PillSize(label, 13 * k);
            float gap = 6 * k;
            bool above = Sel.Y - gap - ls.Height >= Mon(FocusPt()).Y;
            Pill(g, label, above ? Sel.X : Sel.X + gap, above ? Sel.Y - gap - ls.Height : Sel.Y + gap, 13 * k);

            var bar = GetBar();
            // Brush preview for freehand tools.
            if (hasCursor && drag == Drag.None && (Tool == Tool.Pen || Tool == Tool.Marker) && Sel.Contains(cursor) && (bar == null || !bar.Contains(cursor)))
            {
                float r = Math.Max(2, WidthFor(Tool) / 2);
                using (var pen = new Pen(Color.FromArgb(160, 255, 255, 255), 1)) g.DrawEllipse(pen, cursor.X - r, cursor.Y - r, 2 * r, 2 * r);
            }
            if (bar == null) return;
            DrawBar(g, bar);
            if (hover >= 0)
            {
                var br = bar.RectOf(hover);
                string tip = Bar.Label(hover) + (hover == 32 && !ocr ? "  \u00b7  unavailable" : "");
                var ts = PillSize(tip, 13 * k);
                float x = Math.Max(0, Math.Min(br.X + br.Width / 2f - ts.Width / 2, screen.Width - ts.Width));
                float y = bar.Rect.Y - gap - ts.Height;
                if (y < Mon(FocusPt()).Y) y = bar.Rect.Bottom + gap;
                Pill(g, tip, x, y, 13 * k);
            }
        }

        void DrawBar(Graphics g, Bar bar)
        {
            float radius = bar.Btn * 0.28f;
            Ui.Panel(g, bar.Rect, radius);
            if (bar.HasPal) Ui.Panel(g, bar.Pal, radius);
            for (int i = 0; i < bar.Items.Count; i++)
            {
                int item = bar.Items[i];
                var r = bar.Rects[i];
                if (item >= 20 && item < 30)
                {
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, rad = r.Width * 0.28f;
                    bool custom = Array.FindIndex(Ui.Palette, p => p.ToArgb() == CurColor().ToArgb()) < 0;
                    bool selected = item == 28 ? custom : Ui.Palette[item - 20].ToArgb() == CurColor().ToArgb();
                    if (item < 28) using (var b = new SolidBrush(Ui.Palette[item - 20])) g.FillEllipse(b, cx - rad, cy - rad, 2 * rad, 2 * rad);
                    else
                    {
                        // A colour wheel, with the current colour in the middle when it is a custom one.
                        for (int h = 0; h < 360; h += 30)
                            using (var b = new SolidBrush(Ui.Hue(h))) g.FillPie(b, cx - rad, cy - rad, 2 * rad, 2 * rad, h - 90, 31);
                        float inner = rad * 0.5f;
                        using (var b = new SolidBrush(custom ? CurColor() : Ui.BarBg)) g.FillEllipse(b, cx - inner, cy - inner, 2 * inner, 2 * inner);
                    }
                    using (var pen = new Pen(selected || hover == item ? Ui.Icon : Color.FromArgb(70, 255, 255, 255), (selected ? 2.5f : 1f) * r.Width / 34f))
                        g.DrawEllipse(pen, cx - rad, cy - rad, 2 * rad, 2 * rad);
                    continue;
                }
                bool enabled = item == 30 ? Annots.Count > 0 || editing : item == 31 ? redo.Count > 0 : item == 32 ? ocr : true;
                if (item < 10 && item == (int)Tool) Ui.Fill(g, Ui.Inset(r, 2), radius * 0.7f, Ui.Accent);
                else if (enabled && hover == item) Ui.Fill(g, Ui.Inset(r, 2), radius * 0.7f, Ui.BarHover);
                DrawIcon(g, item, r, enabled ? Ui.Icon : Ui.IconOff);
            }
        }

        /// Icons are designed on a 24x24 grid and drawn centred in the button.
        void DrawIcon(Graphics g, int item, Rectangle r, Color c)
        {
            float k = r.Width / 34f;
            var st = g.Save();
            g.TranslateTransform(r.X + 5 * k, r.Y + 5 * k);
            g.ScaleTransform(k, k);
            const float W = 1.8f;
            Action<string, float> line = (d, w) => { using (var pen = Ui.RoundPen(c, w)) using (var p = Bar.IconPath(d)) g.DrawPath(pen, p); };
            Action<string, Color> solid = (d, col) => { using (var b = new SolidBrush(col)) using (var p = Bar.IconPath(d)) g.FillPath(b, p); };
            switch (item)
            {
                case 0: line("M 7 3 L 7 19 L 11 15 L 14 21 L 16.5 20 L 13.5 14 L 19 14 Z", W); break;
                case 1: line("M 4 20 L 5 15 L 16 4 L 20 8 L 9 19 Z", W); line("M 13.5 6.5 L 17.5 10.5", W); break;
                case 2:
                    solid("M 5 15 L 15 5 L 19 9 L 9 19 Z", Color.FromArgb(210, StyleMarker));
                    line("M 5 15 L 15 5 L 19 9 L 9 19 Z", 1.2f);
                    line("M 3 21 L 9 21", W);
                    break;
                case 3: line("M 5 19 L 19 5", W); break;
                case 4: line("M 5 19 L 18 6 M 10 6 L 18 6 L 18 14", W); break;
                case 5: line("M 4 6 L 20 6 L 20 18 L 4 18 Z", W); break;
                case 6: using (var pen = Ui.RoundPen(c, W)) g.DrawEllipse(pen, 3, 6, 18, 12); break;
                case 7: line("M 6 6 L 18 6 M 12 6 L 12 19 M 9.5 19 L 14.5 19", W); break;
                case 8:
                    int[] alpha = { 230, 120, 60, 120, 60, 120, 60, 120, 230 };
                    for (int i = 0; i < 9; i++)
                        using (var b = new SolidBrush(Color.FromArgb(Math.Min(alpha[i], (int)c.A), c))) g.FillRectangle(b, 4 + (i % 3) * 6, 4 + (i / 3) * 6, 4.5f, 4.5f);
                    break;
                case 9:
                    using (var pen = Ui.RoundPen(c, W)) g.DrawEllipse(pen, 3.5f, 3.5f, 17, 17);
                    line("M 10.5 9.5 L 12.8 7.8 L 12.8 16.5", W);
                    break;
                case 10:
                    {
                        float rad = 4 + Math.Min(StyleSize, 10) * 0.55f;
                        using (var b = new SolidBrush(CurColor())) g.FillEllipse(b, 12 - rad, 12 - rad, 2 * rad, 2 * rad);
                        using (var pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1.2f)) g.DrawEllipse(pen, 12 - rad, 12 - rad, 2 * rad, 2 * rad);
                        break;
                    }
                case 30: line("M 8 5 L 4 9 L 8 13 M 4 9 L 14 9 C 17.5 9 20 11.5 20 14.5 C 20 17.5 17.5 20 14.5 20 L 10 20", W); break;
                case 31: line("M 16 5 L 20 9 L 16 13 M 20 9 L 10 9 C 6.5 9 4 11.5 4 14.5 C 4 17.5 6.5 20 9.5 20 L 14 20", W); break;
                case 32:
                    line("M 4 8 L 4 4 L 8 4 M 16 4 L 20 4 L 20 8 M 20 16 L 20 20 L 16 20 M 8 20 L 4 20 L 4 16", W);
                    line("M 8.5 9 L 15.5 9 M 12 9 L 12 16", W);
                    break;
                case 33: line("M 8.5 4 L 15.5 4 M 10 4 L 10 10 L 6.5 14 L 17.5 14 L 14 10 L 14 4 M 12 14 L 12 21", W); break;
                case 34: line("M 12 3.5 L 12 14 M 7.5 9.5 L 12 14 L 16.5 9.5 M 4.5 15 L 4.5 20 L 19.5 20 L 19.5 15", W); break;
                case 35: line("M 9 8 L 20 8 L 20 20 L 9 20 Z", W); line("M 15 8 L 15 4 L 4 4 L 4 16 L 9 16", W); break;
                case 36:
                    using (var pen = Ui.RoundPen(c.ToArgb() == Ui.Icon.ToArgb() ? Ui.Danger : c, 2.2f))
                    using (var p = Bar.IconPath("M 6.5 6.5 L 17.5 17.5 M 17.5 6.5 L 6.5 17.5")) g.DrawPath(pen, p);
                    break;
            }
            g.Restore(st);
        }

        Rectangle TextBox()
        {
            var f = Ui.Font(WidthFor(Tool.Text));
            var s = Ui.Measure(text, f);
            float pad = 4 * Sc(), lh = Ui.LineHeight(f);
            return Rectangle.Round(new RectangleF(textAt.X - pad, textAt.Y - pad, Math.Max(s.Width, f.Size * 0.6f) + pad * 2, Math.Max(s.Height, lh) + pad * 2));
        }

        void RenderTextEdit(Graphics g)
        {
            var f = Ui.Font(WidthFor(Tool.Text));
            Ui.Text(g, text, f, CurColor(), textAt.X, textAt.Y);
            using (var pen = new Pen(Ui.Accent, 1) { DashPattern = new float[] { 4, 3 } })
            {
                var r = TextBox();
                g.DrawRectangle(pen, r);
            }
            string[] lines = text.Split('\n');
            float lh = Ui.LineHeight(f);
            float cx = textAt.X + Ui.Measure(lines[lines.Length - 1], f).Width, cy = textAt.Y + (lines.Length - 1) * lh;
            using (var b = new SolidBrush(CurColor())) g.FillRectangle(b, cx + 1, cy + lh * 0.1f, Math.Max(1, 1.5f * Sc()), lh * 0.85f);
        }

        // ----- window events -------------------------------------------------------------

        protected override bool IsInputKey(Keys k) { return true; }
        protected override void OnMouseMove(MouseEventArgs e) { MouseMoveAt(e.Location); }
        protected override void OnMouseLeave(EventArgs e) { hasCursor = false; hover = -1; Changed(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Activate();
            Cmd c = e.Button == MouseButtons.Left && e.Clicks >= 2 ? DoubleClickAt(e.Location) : Cmd.None;
            if (c == Cmd.None) c = MouseDownAt(e.Button, e.Location);
            App.Run(this, c);
        }
        protected override void OnMouseUp(MouseEventArgs e) { App.Run(this, MouseUpAt(e.Button, e.Location)); }
        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(Math.Sign(e.Delta)); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.Handled = true;
            App.Run(this, KeyAt(e.KeyCode, e.Control && !e.Alt, e.Shift));
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            // AltGr arrives as Ctrl+Alt and must type characters (@, {, ...).
            var m = ModifierKeys;
            if ((m & Keys.Control) == 0 || (m & Keys.Alt) != 0) TextInput(e.KeyChar);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { App.OverlayClosed(this); base.OnFormClosed(e); }
    }

    // ----- pins, toasts, the tray's hidden host ---------------------------------------------------

    /// A pinned screenshot: always on top, drag to move, wheel to zoom.
    class Pin : Form
    {
        internal Bitmap Img { get; private set; }
        float zoom = 1;
        int lastClick;
        Point lastAt;
        bool hovering, minimized;
        int hot = -1;   // the corner button under the mouse: 0 edit, 1 minimize, 2 close

        public Pin(Bitmap img, Point at)
        {
            Img = img;
            Text = "Shot pin";
            Icon = App.AppIcon;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            Location = at;
            ClientSize = img.Size;
            DoubleBuffered = true;
            var m = new ContextMenuStrip();
            Item(m, "Edit (mark up)", "E", () => App.EditPin(this, false));
            Item(m, "Crop", "C", () => App.EditPin(this, true));
            Item(m, "Copy", "Ctrl+C", () => App.CopyImage(Img));
            Item(m, "Save\u2026", "Ctrl+S", () => App.SaveImage(Img, App.Cfg.AskWhere));
            Item(m, "Copy text (OCR)", "Ctrl+T", () => App.ReadText(new Bitmap(Img)));
            Item(m, "Actual size", "0", () => SetZoom(1));
            Item(m, "Minimize", "M", Minimize);
            var see = new ToolStripMenuItem("See-through") { ShortcutKeyDisplayString = "Ctrl+wheel" };
            foreach (int pct in new[] { 100, 80, 60, 40, 20 })
            {
                int v = pct;
                see.DropDownItems.Add(new ToolStripMenuItem(pct + "%", null, (s, e) => SetOpacity(v / 100.0)));
            }
            m.Items.Add(see);
            m.Opening += (s, e) => { foreach (ToolStripMenuItem it in see.DropDownItems) it.Checked = it.Text == (int)Math.Round(Opacity * 100) + "%"; };
            m.Items.Add(new ToolStripSeparator());
            Item(m, "Close", "Esc", Close);
            Item(m, "Close all pins", "", App.CloseAllPins);
            ContextMenuStrip = m;
        }

        /// A marked-up picture in place of the old one, shown at its own size.
        internal void SetImage(Bitmap img)
        {
            var old = Img;
            Img = img;
            old.Dispose();
            zoom = 1;
            ClientSize = img.Size;
            Invalidate();
        }

        static void Item(ContextMenuStrip m, string text, string keys, Action a)
        {
            var it = new ToolStripMenuItem(text, null, (s, e) => a());
            it.ShortcutKeyDisplayString = keys;
            m.Items.Add(it);
        }

        void ZoomBy(float steps) { SetZoom(zoom * (float)Math.Pow(1.1, steps)); }

        // Keep the window between about 40 px and 4x the image.
        float MinZoom { get { return Math.Min(1f, 40f / Math.Min(Img.Width, Img.Height)); } }

        void SetZoom(float z)
        {
            zoom = Math.Max(MinZoom, Math.Min(4f, z));
            ClientSize = new Size(Math.Max(1, (int)Math.Round(Img.Width * zoom)), Math.Max(1, (int)Math.Round(Img.Height * zoom)));
            Invalidate();
        }

        // ----- resize by the edges, minimize to the taskbar ----------------------------------

        float Sc { get { return Native.ScaleAt(new Point(Left + Width / 2, Top + Height / 2)); } }

        protected override CreateParams CreateParams
        {
            // A minimize box and system menu: the taskbar button can then minimize and restore it.
            get { var cp = base.CreateParams; cp.Style |= 0x20000 | 0x80000; return cp; }
        }

        internal void Minimize()
        {
            // Pins have no taskbar button until they are minimized, so they can be found again there.
            // (Adding the button rebuilds the window, so only count as minimized after that.)
            ShowInTaskbar = true;
            WindowState = FormWindowState.Minimized;
            minimized = true;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (WindowState == FormWindowState.Minimized) return;
            if (minimized)
            {
                minimized = false;
                BeginInvoke((Action)(() => { if (IsDisposed) return; ShowInTaskbar = false; TopMost = true; Activate(); }));
            }
            zoom = (float)ClientSize.Width / Img.Width;
            Invalidate();
        }

        // The outer few pixels are edges and corners to resize with: 1 left, 2 right, 4 top, 8 bottom.
        int EdgeAt(Point p)
        {
            int e = Math.Max(5, (int)(7 * Sc)), s = 0;
            if (p.X < e) s |= 1; else if (p.X >= ClientSize.Width - e) s |= 2;
            if (p.Y < e) s |= 4; else if (p.Y >= ClientSize.Height - e) s |= 8;
            return s;
        }

        static Cursor CursorFor(int s)
        {
            if (s == 5 || s == 10) return Cursors.SizeNWSE;
            if (s == 6 || s == 9) return Cursors.SizeNESW;
            if ((s & 3) != 0) return Cursors.SizeWE;
            return (s & 12) != 0 ? Cursors.SizeNS : Cursors.Default;
        }

        int sizing;
        Rectangle sizeFrom;
        Point sizeAt;

        /// Follow the mouse while an edge is dragged; the picture keeps its shape, and the
        /// opposite edge stays put.
        void SizeTo(Point mouse)
        {
            int dx = mouse.X - sizeAt.X, dy = mouse.Y - sizeAt.Y;
            float w = sizeFrom.Width + ((sizing & 1) != 0 ? -dx : (sizing & 2) != 0 ? dx : 0);
            float h = sizeFrom.Height + ((sizing & 4) != 0 ? -dy : (sizing & 8) != 0 ? dy : 0);
            // The edge that moved the most decides; a top or bottom edge alone goes by height.
            bool byHeight = (sizing & 3) == 0 || (sizing & 12) != 0 && Math.Abs(h / sizeFrom.Height - 1) > Math.Abs(w / sizeFrom.Width - 1);
            float z = Math.Max(MinZoom, Math.Min(4f, byHeight ? h / Img.Height : w / Img.Width));
            int nw = Math.Max(1, (int)Math.Round(Img.Width * z)), nh = Math.Max(1, (int)Math.Round(Img.Height * z));
            Bounds = new Rectangle((sizing & 1) != 0 ? sizeFrom.Right - nw : sizeFrom.X, (sizing & 4) != 0 ? sizeFrom.Bottom - nh : sizeFrom.Y, nw, nh);
        }

        // The edit, minimize and close buttons in the top right corner, shown while the mouse is over the pin.
        const int Buttons = 3;
        Rectangle Button(int i)
        {
            int s = (int)(22 * Sc), gap = (int)(6 * Sc);
            return new Rectangle(ClientSize.Width - gap - (Buttons - i) * s - (Buttons - 1 - i) * gap, gap, s, s);
        }
        bool ButtonsFit { get { return ClientSize.Width >= Button(0).Width * 5 && ClientSize.Height >= Button(0).Height * 2; } }
        int ButtonAt(Point p) { if (!ButtonsFit) return -1; for (int i = 0; i < Buttons; i++) if (Button(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (sizing != 0) { SizeTo(Cursor.Position); return; }
            int h = ButtonAt(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : CursorFor(EdgeAt(e.Location));
            if (!hovering || h != hot) { hovering = true; hot = h; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { Unhover(); base.OnMouseLeave(e); }

        /// No minimize and close buttons: before a capture that keeps the pins in the picture.
        internal void Unhover() { if (!hovering) return; hovering = false; hot = -1; Refresh(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = Math.Abs(zoom - 1) < 0.001f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(Img, ClientRectangle, 0, 0, Img.Width, Img.Height, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            // A thin border tells the pin apart from what is underneath.
            using (var pen = new Pen(ContainsFocus ? Ui.Accent : Color.Gray)) g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (!hovering || !ButtonsFit) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = Sc;
            for (int i = 0; i < Buttons; i++)
            {
                var r = Button(i);
                Ui.Fill(g, r, 5 * k, hot == i ? (i == 2 ? Ui.Hex(0xE0182D) : Ui.Hex(0x3A3A40)) : Color.FromArgb(200, 28, 28, 31));
                using (var pen = new Pen(Color.White, Math.Max(1.2f, 1.6f * k)))
                {
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, a = r.Width * 0.22f;
                    if (i == 0)
                    {
                        // A pencil: a slanted shaft and its point.
                        using (var shaft = Ui.RoundPen(Color.White, Math.Max(2f, 2.6f * k))) g.DrawLine(shaft, cx - a * 0.45f, cy + a * 0.45f, cx + a, cy - a);
                        using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(cx - a * 1.1f, cy + a * 1.1f), new PointF(cx - a * 0.75f, cy + a * 0.05f), new PointF(cx - a * 0.05f, cy + a * 0.75f) });
                    }
                    else if (i == 1) g.DrawLine(pen, cx - a, cy, cx + a, cy);
                    else { g.DrawLine(pen, cx - a, cy - a, cx + a, cy + a); g.DrawLine(pen, cx - a, cy + a, cx + a, cy - a); }
                }
            }
        }

        protected override void OnActivated(EventArgs e) { Invalidate(); base.OnActivated(e); }
        protected override void OnDeactivate(EventArgs e) { Invalidate(); base.OnDeactivate(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Middle) { Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            int b = ButtonAt(e.Location);
            if (b == 0) { App.EditPin(this, false); return; }
            if (b == 1) { Minimize(); return; }
            if (b == 2) { Close(); return; }
            int edge = EdgeAt(e.Location);
            if (edge != 0) { sizing = edge; sizeFrom = Bounds; sizeAt = Cursor.Position; Capture = true; return; }
            // Double-click closes; otherwise drag the pin around.
            int now = Environment.TickCount;
            if (now - lastClick < 450 && Math.Abs(Cursor.Position.X - lastAt.X) < 6 && Math.Abs(Cursor.Position.Y - lastAt.Y) < 6) { Close(); return; }
            lastClick = now;
            lastAt = Cursor.Position;
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (sizing != 0) { sizing = 0; Capture = false; }
            base.OnMouseUp(e);
        }

        /// Ctrl + wheel fades the pin, down to a fifth, to lay a screenshot over what it shows now and compare.
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0) SetOpacity(Opacity + Math.Sign(e.Delta) * 0.1);
            else ZoomBy(e.Delta / 120f);
        }

        void SetOpacity(double v) { Opacity = Math.Max(0.2, Math.Min(1, Math.Round(v * 10) / 10)); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            bool ctrl = e.Control && !e.Alt;
            var k = e.KeyCode;
            if (k == Keys.Escape) Close();
            else if (ctrl && k == Keys.C) App.CopyImage(Img);
            else if (ctrl && k == Keys.S) App.SaveImage(Img, App.Cfg.AskWhere);
            else if (ctrl && k == Keys.T) App.ReadText(new Bitmap(Img));
            else if (k == Keys.M && !e.Control) Minimize();
            else if (k == Keys.E && !e.Control) App.EditPin(this, false);
            else if (k == Keys.C && !e.Control) App.EditPin(this, true);
            else if (k == Keys.D0 || k == Keys.NumPad0) SetZoom(1);
            else if (k == Keys.Oemplus || k == Keys.Add) ZoomBy(1);
            else if (k == Keys.OemMinus || k == Keys.Subtract) ZoomBy(-1);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            App.Pins.Remove(this);
            Img.Dispose();
            // A form does not free the menu it was given; once shown, that menu holds a window.
            var menu = ContextMenuStrip;
            ContextMenuStrip = null;
            if (menu != null) menu.Dispose();
            base.OnFormClosed(e);
        }
    }

    /// Short status messages ("Copied to clipboard") near the bottom of the screen.
    class Toast : Form
    {
        readonly string msg;
        readonly float sc;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        public Toast(string text, float secs)
        {
            msg = text;
            var mon = Screen.PrimaryScreen.Bounds;
            sc = Native.ScaleAt(new Point(mon.X + mon.Width / 2, mon.Y + mon.Height / 2));
            var s = Ui.LabelSize(msg, Ui.Font(15 * sc));
            var size = new Size((int)Math.Ceiling(s.Width + 32 * sc), (int)Math.Ceiling(s.Height + 20 * sc));
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            BackColor = Ui.Hex(0x1F1F23);
            Bounds = new Rectangle(mon.X + (mon.Width - size.Width) / 2, mon.Bottom - size.Height - (int)(90 * sc), size.Width, size.Height);
            timer.Interval = Math.Max(100, (int)(secs * 1000));
            timer.Tick += (o, e) => Close();
            timer.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            // Topmost, no taskbar button, never takes the focus.
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000088; return cp; }
        }
        protected override void OnHandleCreated(EventArgs e) { Native.Dark(Handle, true); base.OnHandleCreated(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var pen = new Pen(Ui.Hex(0x3A3A40))) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            Ui.Label(e.Graphics, msg, Ui.Font(15 * sc), Ui.Icon, 16 * sc, 10 * sc);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Close(); }
        protected override void OnFormClosed(FormClosedEventArgs e) { timer.Dispose(); base.OnFormClosed(e); }
    }

    /// Double-tap Ctrl: every screen goes half dark except a circle of light around the cursor.
    /// Clicks go straight through it.
    class Spotlight : Form
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        Point last = new Point(int.MinValue, 0);

        public Spotlight()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.5;
            Bounds = SystemInformation.VirtualScreen;
            timer.Tick += (s, e) => Follow();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            // Topmost, click-through, no taskbar button, never takes the focus.
            get { var cp = base.CreateParams; cp.ExStyle |= 0x080000A8; return cp; }
        }
        protected override void OnShown(EventArgs e) { Follow(); timer.Start(); base.OnShown(e); }

        // The window is a dark sheet with a round hole that follows the cursor.
        void Follow()
        {
            var p = Cursor.Position;
            if (p == last) return;
            last = p;
            float r = 150 * Native.ScaleAt(p);
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(new Rectangle(0, 0, Width, Height));
                path.AddEllipse(p.X - Left - r, p.Y - Top - r, 2 * r, 2 * r);
                var old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { timer.Dispose(); base.OnFormClosed(e); }
    }

    /// Spots a double tap of Ctrl: two presses of Ctrl alone within the double-click time.
    /// Any other key or a click in between (Ctrl+C, Ctrl+click) spoils it.
    class CtrlTaps
    {
        bool down, clean, tapped;
        uint lastTap;

        /// Feed every key event; true on the second tap.
        internal bool Key(int vk, bool isDown, uint time, uint within)
        {
            if (vk != 0x11 && vk != 0xA2 && vk != 0xA3) { Spoil(); return false; }
            if (isDown) { if (!down) { down = true; clean = true; } return false; }
            down = false;
            if (!clean) return false;
            if (tapped && time - lastTap <= within) { tapped = false; return true; }
            tapped = true;
            lastTap = time;
            return false;
        }

        internal void Spoil() { clean = false; tapped = false; }
    }

    /// Never shown: receives the global shortcut and runs work on the UI thread.
    class Host : Form
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) App.StartCapture();
            if (m.Msg == 0x00FF) RawInput(m.LParam);
            base.WndProc(ref m);
        }

        // One buffer for every WM_INPUT: they come with every key, and with the mouse between Ctrl taps.
        static IntPtr buf;
        static uint room;

        // WM_INPUT: a copy of every key and mouse event, for the double tap of Ctrl.
        static void RawInput(IntPtr h)
        {
            uint size = 0, head = (uint)(8 + 2 * IntPtr.Size);
            Native.GetRawInputData(h, 0x10000003, IntPtr.Zero, ref size, head);
            if (size < head + 8) return;
            if (size > room)
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                buf = Marshal.AllocHGlobal((int)size);
                room = size;
            }
            if (Native.GetRawInputData(h, 0x10000003, buf, ref size, head) != size) return;
            int type = Marshal.ReadInt32(buf);
            // RAWKEYBOARD: MakeCode, Flags (1 = released), Reserved, VKey. RAWMOUSE: usFlags, pad, usButtonFlags.
            if (type == 1) App.OnRawKey(Marshal.ReadInt16(buf, (int)head + 6) & 0xFFFF, (Marshal.ReadInt16(buf, (int)head + 2) & 1) == 0);
            else if (type == 0 && (Marshal.ReadInt16(buf, (int)head + 4) & 0xFFFF) != 0) App.OnRawClick();
        }
    }

    // ----- the Settings window ---------------------------------------------------------------

    class SettingsForm : Form
    {
        static readonly Color BG = Ui.Hex(0x111113), CARD = Ui.Hex(0x1C1C1F), DIVIDER = Ui.Hex(0x2A2A2E), TEXT = Ui.Hex(0xF2F2F7),
            MUTED = Ui.Hex(0x8E8E96), CONTROL = Ui.Hex(0x2C2C30), CONTROL_HOVER = Ui.Hex(0x3A3A40), KNOB_OFF = Ui.Hex(0x3A3A3F),
            ACCENT = Ui.Hex(0xE0182D), GOOD = Ui.Hex(0x34C759);
        const float W = 460, H = 662, Pad = 24, Inner = W - Pad * 2;
        internal enum Hit { None = -1, Update, Hotkey, PinsInShots, ChangeFolder, ModeAsk, ModeFolder, CopyOnSave, Autostart, OpenFolder, Quit }

        readonly float sc;
        readonly Bitmap logo;
        Hit hover = Hit.None;

        public SettingsForm()
        {
            var mon = Screen.PrimaryScreen.Bounds;
            sc = Native.ScaleAt(new Point(mon.X + mon.Width / 2, mon.Y + mon.Height / 2));
            logo = Ui.Logo(S(52));
            Text = "Shot settings";
            Icon = App.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BG;
            ClientSize = new Size(S(W), S(H));
            DoubleBuffered = true;
        }

        int S(float v) { return (int)Math.Round(v * sc); }
        float P(float v) { return v * sc; }
        Rectangle R(float x, float y, float w, float h) { return new Rectangle(S(x), S(y), S(w), S(h)); }
        Rectangle RightOf(float y, float h, float w, float rh) { return R(Pad + Inner - 16 - w, y + (h - rh) / 2, w, rh); }

        const float C1 = 120, C2 = 306, C3 = 506;
        internal Rectangle Zone(Hit h)
        {
            switch (h)
            {
                case Hit.Update: return R(W - 24 - 150, 50, 150, 22);
                case Hit.Hotkey: return R(Pad, C1, Inner, 62);
                case Hit.PinsInShots: return R(Pad, C1 + 90, Inner, 56);
                case Hit.ChangeFolder: return RightOf(C2, 56, 84, 30);
                case Hit.ModeAsk: return R(Pad + Inner - 16 - 230, C2 + 69, 115, 30);
                case Hit.ModeFolder: return R(Pad + Inner - 16 - 115, C2 + 69, 115, 30);
                case Hit.CopyOnSave: return R(Pad, C2 + 112, Inner, 56);
                case Hit.Autostart: return R(Pad, C3, Inner, 54);
                case Hit.OpenFolder: return R(Pad, 612, 200, 28);
                case Hit.Quit: return R(Pad + Inner - 92, 612, 92, 28);
            }
            return Rectangle.Empty;
        }

        internal Hit HitAt(Point p)
        {
            for (var h = Hit.Update; h <= Hit.Quit; h++) if (Zone(h).Contains(p)) return h;
            return Hit.None;
        }

        protected override void OnHandleCreated(EventArgs e) { Native.Dark(Handle, false); base.OnHandleCreated(e); }
        protected override bool IsInputKey(Keys k) { return true; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var h = HitAt(e.Location);
            if (h == hover) return;
            hover = h;
            Cursor = h == Hit.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { hover = Hit.None; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            var cfg = App.Cfg;
            if (h == Hit.Hotkey) { if (App.Recording) App.FinishRecording(null, null); else App.StartRecording(); }
            // Any other click ends a recording first.
            else if (App.Recording) App.FinishRecording(null, null);
            else if (h == Hit.ChangeFolder) App.PickFolder(this);
            else if (h == Hit.ModeAsk) { cfg.AskWhere = true; App.SaveConfig(); }
            else if (h == Hit.ModeFolder) { cfg.AskWhere = false; App.SaveConfig(); }
            else if (h == Hit.CopyOnSave) { cfg.CopyOnSave = !cfg.CopyOnSave; App.SaveConfig(); }
            else if (h == Hit.PinsInShots) { cfg.PinsInShots = !cfg.PinsInShots; App.SaveConfig(); }
            else if (h == Hit.Autostart) App.SetAutostart(!App.AutostartOn());
            else if (h == Hit.OpenFolder) App.OpenFolder();
            else if (h == Hit.Quit) App.Quit();
            else if (h == Hit.Update) App.CheckForUpdates();
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.Handled = e.SuppressKeyPress = true;
            // Windows reports Print Screen only when it is released.
            if (e.KeyCode != Keys.PrintScreen) Key(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.PrintScreen) Key(e); }

        void Key(KeyEventArgs e)
        {
            bool win = (Native.GetKeyState(0x5B) & 0x8000) != 0 || (Native.GetKeyState(0x5C) & 0x8000) != 0;
            bool none = !e.Control && !e.Alt && !e.Shift && !win;
            if (!App.Recording) { if (e.KeyCode == Keys.Escape && none) Close(); return; }
            if (e.KeyCode == Keys.Escape && none) App.FinishRecording(null, null);
            else if (!Shortcut.IsModifier(e.KeyCode))
            {
                string code = Shortcut.CodeOf(e.KeyCode), err = null;
                string hk = code == null ? null : Shortcut.FromPress(e.Control, e.Alt, e.Shift, win, code, out err);
                App.FinishRecording(hk, code == null ? "That key can't be used. Try another." : err);
            }
            Invalidate();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (App.Recording) { App.FinishRecording(null, null); Invalidate(); }
            base.OnDeactivate(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            App.FinishRecording(null, null);
            App.SettingsClosed();
            logo.Dispose();
            base.OnFormClosed(e);
        }

        // ----- drawing ---------------------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var cfg = App.Cfg;

            // Header: logo, name, tagline, version.
            g.DrawImage(logo, S(Pad), S(24), logo.Width, logo.Height);
            float tx = P(Pad + 52 + 14);
            Ui.Label(g, "Shot", Ui.Font(P(24), true), TEXT, tx, P(24));
            Ui.Label(g, "Capture, annotate, pin.", Ui.Font(P(13.5f)), MUTED, tx, P(56));
            string ver = "v" + App.Version;
            Ui.Label(g, ver, Ui.Font(P(12)), MUTED, P(W - 24) - Ui.LabelSize(ver, Ui.Font(P(12))).Width, P(30));
            string up = App.UpdateNote ?? "Check for updates  \u203a";
            Ui.Label(g, up, Ui.Font(P(12)), hover == Hit.Update && App.UpdateNote == null ? TEXT : App.UpdateNote != null ? ACCENT : MUTED,
                P(W - 24) - Ui.LabelSize(up, Ui.Font(P(12))).Width, P(52));

            string[] labels = { "CAPTURE", "SAVING", "STARTUP" };
            float[] ys = { C1, C2, C3 }, hs = { 146, 168, 80 };
            for (int i = 0; i < 3; i++)
            {
                Ui.Label(g, labels[i], Ui.Font(P(11)), MUTED, P(30), P(ys[i] - 22));
                Ui.Fill(g, R(Pad, ys[i], Inner, hs[i]), P(12), CARD);
            }

            // Shortcut card.
            var row = Zone(Hit.Hotkey);
            float cy = row.Y + row.Height / 2f;
            if (App.Recording)
            {
                Ui.Outline(g, R(Pad, C1, Inner, 90), P(12), ACCENT, P(1.5f));
                TextMid(g, "Press your new shortcut\u2026", P(40), cy, P(15), ACCENT);
            }
            else Keycaps(g, App.ShownHotkey, P(40), cy);
            Button(g, RightOf(C1, 62, 84, 32), App.Recording ? "Cancel" : "Change", hover == Hit.Hotkey);
            string note = App.Recording ? "Hold the modifier keys, then press a key. Esc cancels." : App.HotkeyNote;
            float ny = P(C1 + 60);
            if (!App.Recording && App.HotkeyError == null && App.ActiveHotkey != null)
            {
                using (var b = new SolidBrush(GOOD)) g.FillEllipse(b, P(44 - 3.5f), ny + P(7.5f - 3.5f), P(7), P(7));
                Ui.Label(g, note, Ui.Font(P(12)), MUTED, P(54), ny);
            }
            else Ui.Label(g, note, Ui.Font(P(12)), App.Recording ? MUTED : ACCENT, P(40), ny);

            Divider(g, S(C1 + 90));
            TextMid(g, "Show pins in screenshots", P(40), P(C1 + 118), P(14), TEXT);
            Toggle(g, RightOf(C1 + 90, 56, 44, 26), cfg.PinsInShots);

            // Saving card.
            Divider(g, S(C2 + 56));
            Divider(g, S(C2 + 112));
            float fy = P(C2 + 28);
            TextMid(g, "Folder", P(40), fy, P(14), TEXT);
            var fb = Zone(Hit.ChangeFolder);
            TextMid(g, Ellipsize(cfg.SaveDir, Ui.Font(P(12.5f)), fb.X - P(12) - P(110)), P(110), fy, P(12.5f), MUTED);
            Button(g, fb, "Change", hover == Hit.ChangeFolder);

            TextMid(g, "Save button", P(40), P(C2 + 84), P(14), TEXT);
            var ask = Zone(Hit.ModeAsk);
            var fold = Zone(Hit.ModeFolder);
            Ui.Fill(g, Rectangle.FromLTRB(ask.X, ask.Y, fold.Right, fold.Bottom), P(8), CONTROL);
            Segment(g, ask, "Ask where", cfg.AskWhere, hover == Hit.ModeAsk);
            Segment(g, fold, "To folder", !cfg.AskWhere, hover == Hit.ModeFolder);

            TextMid(g, "Also copy when saving", P(40), P(C2 + 140), P(14), TEXT);
            Toggle(g, RightOf(C2 + 112, 56, 44, 26), cfg.CopyOnSave);

            // Startup card.
            bool on = App.AutostartOn();
            TextMid(g, "Start Shot when I log in", P(40), P(C3 + 27), P(14), TEXT);
            Toggle(g, RightOf(C3, 54, 44, 26), on);
            string install = on ? "Runs " + App.LauncherPath + " at every login." : "Runs this copy at every login; nothing is installed.";
            Ui.Label(g, Ellipsize(install, Ui.Font(P(11.5f)), P(W - 80)), Ui.Font(P(11.5f)), MUTED, P(40), P(C3 + 50));

            // Footer.
            var of = Zone(Hit.OpenFolder);
            TextMid(g, "Open screenshots folder  \u203a", P(28), of.Y + of.Height / 2f, P(13), hover == Hit.OpenFolder ? TEXT : MUTED);
            var q = Zone(Hit.Quit);
            if (hover == Hit.Quit) Ui.Fill(g, q, P(8), Ui.Hex(0x3A1418));
            TextCenter(g, "Quit Shot", q, P(13), Ui.Hex(0xFF6B75));
        }

        void Keycaps(Graphics g, string hk, float x, float cy)
        {
            float fs = P(14.5f), h = P(32);
            var caps = Shortcut.Keycaps(hk);
            for (int i = 0; i < caps.Count; i++)
            {
                if (i > 0)
                {
                    TextMid(g, "+", x + P(7), cy, fs, MUTED);
                    x += Ui.LabelSize("+", Ui.Font(fs)).Width + P(14);
                }
                float w = Math.Max(Ui.LabelSize(caps[i], Ui.Font(fs)).Width + P(24), h);
                var r = Rectangle.Round(new RectangleF(x, cy - h / 2, w, h));
                // A keyboard key: a darker bottom edge under a lighter face.
                var face = new Rectangle(r.X, r.Y, r.Width, r.Height - S(2));
                Ui.Fill(g, r, P(7), Ui.Hex(0x0E0E10));
                Ui.Fill(g, face, P(7), Ui.Hex(0x3A3A40));
                Ui.Outline(g, face, P(7), Ui.Hex(0x55555C), sc);
                TextCenter(g, caps[i], face, fs, TEXT);
                x += w;
            }
        }

        void Button(Graphics g, Rectangle r, string label, bool hot) { Ui.Fill(g, r, P(8), hot ? CONTROL_HOVER : CONTROL); TextCenter(g, label, r, P(13), TEXT); }

        void Segment(Graphics g, Rectangle r, string label, bool on, bool hot)
        {
            if (on) Ui.Fill(g, Ui.Inset(r, S(2)), P(6.5f), Ui.Hex(0x4A4A52));
            else if (hot) Ui.Fill(g, Ui.Inset(r, S(2)), P(6.5f), CONTROL_HOVER);
            TextCenter(g, label, r, P(13), on ? TEXT : MUTED);
        }

        void Toggle(Graphics g, Rectangle r, bool on)
        {
            Ui.Fill(g, r, r.Height / 2f, on ? ACCENT : KNOB_OFF);
            float kr = r.Height / 2f - P(3), kx = on ? r.Right - r.Height / 2f : r.X + r.Height / 2f, ky = r.Y + r.Height / 2f;
            g.FillEllipse(Brushes.White, kx - kr, ky - kr, 2 * kr, 2 * kr);
        }

        void Divider(Graphics g, int y) { using (var b = new SolidBrush(DIVIDER)) g.FillRectangle(b, S(40), y, S(W - 80), Math.Max(1, S(1))); }

        /// Text vertically centred on cy.
        void TextMid(Graphics g, string t, float x, float cy, float px, Color c)
        {
            var f = Ui.Font(px);
            Ui.Label(g, t, f, c, x, cy - Ui.LabelHeight(f) / 2);
        }

        void TextCenter(Graphics g, string t, Rectangle r, float px, Color c)
        {
            TextMid(g, t, r.X + (r.Width - Ui.LabelSize(t, Ui.Font(px)).Width) / 2, r.Y + r.Height / 2f, px, c);
        }

        /// Shorten with an ellipsis in the middle, keeping the end of a path visible.
        static string Ellipsize(string t, Font f, float maxW)
        {
            if (Ui.LabelSize(t, f).Width <= maxW) return t;
            for (int keep = t.Length - 1; keep > 4; keep--)
            {
                int head = keep / 3;
                string s = t.Substring(0, head) + "\u2026" + t.Substring(t.Length - (keep - head));
                if (Ui.LabelSize(s, f).Width <= maxW) return s;
            }
            return "\u2026";
        }
    }

    // ----- reading text (OCR) ----------------------------------------------------------------------

    /// A line of text and where it was found, in the screenshot's own pixels.
    class OcrLine
    {
        public RectangleF Box;
        public string Text;
        public double Sure;        // how sure Shot's own reader was of it, 0 to 1
        public OcrLine(RectangleF box, string text) { Box = box; Text = text; }
    }

    /// One reading: how the picture was prepared for Windows OCR, and what it saw.
    class OcrPass
    {
        public string Name;
        public bool Own;           // by Shot's own reader, not Windows OCR
        public List<OcrLine> Lines;
    }

    /// Shot's own reader: a small neural network trained on screen fonts, large and small, sharp and
    /// blurred. Windows OCR expects words, so it skips or "corrects" addresses, hashes and paths; this one
    /// reads one letter at a time. Its weights are in Reader.dat, beside Shot.cs.
    class LetterNet
    {
        internal const int Rows = 32;      // it reads a line of text drawn this many pixels tall
        internal int Out { get { return ls[ls.Length - 1].Out; } }   // what each step can be: nothing, or one of Letters
        internal const string Letters = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\u20ac\u00a3\u00b0\u00a9\u2022\u2026\u2013\u2014\u2018\u2019\u201c\u201d\u00d7\u00e0\u00e1\u00e2\u00e3\u00e4\u00e5\u00e6\u00e7\u00e8\u00e9\u00ea\u00eb\u00ec\u00ed\u00ee\u00ef\u00f1\u00f2\u00f3\u00f4\u00f5\u00f6\u00f9\u00fa\u00fb\u00fc\u00fd\u00ff\u00df\u0153\u0161\u017e\u010d\u00c0\u00c1\u00c2\u00c3\u00c4\u00c5\u00c6\u00c7\u00c8\u00c9\u00ca\u00cb\u00cc\u00cd\u00ce\u00cf\u00d1\u00d2\u00d3\u00d4\u00d5\u00d6\u00d9\u00da\u00db\u00dc\u00dd\u0152\u0160\u017d\u010c\u00bf\u00a1\u00ab\u00bb\u00a7\u00b1\u00b5\u00b2\u00b3";

        /// One layer's weights, ordered so that one input value times four outputs is one instruction.
        class Layer { public int Out, In, H, W; public Vector4[] K; public Vector4[] Bias; }
        readonly Layer[] ls;

        internal LetterNet(byte[] file)
        {
            using (var r = new BinaryReader(new MemoryStream(file)))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(8)) != "SHOTNET1") throw new InvalidDataException("Not a reader file.");
                ls = new Layer[r.ReadInt32()];
                for (int n = 0; n < ls.Length; n++)
                {
                    var l = ls[n] = new Layer { Out = r.ReadInt32(), In = r.ReadInt32(), H = r.ReadInt32(), W = r.ReadInt32() };
                    if (l.Out <= 0 || l.Out > 1024 || l.Out % 4 != 0 || l.In <= 0 || l.In > 1024 || l.H <= 0 || l.H > 64 || l.W <= 0 || l.W > 64) throw new InvalidDataException("Not a reader file.");
                    var scale = new float[l.Out];
                    var bias = new float[l.Out];
                    for (int o = 0; o < l.Out; o++) scale[o] = r.ReadSingle();
                    for (int o = 0; o < l.Out; o++) bias[o] = r.ReadSingle();
                    int per = l.In * l.H * l.W;
                    var q = r.ReadBytes(l.Out * per);
                    if (q.Length != l.Out * per) throw new InvalidDataException("The reader file is cut short.");
                    l.Bias = new Vector4[l.Out / 4];
                    l.K = new Vector4[per * l.Out / 4];
                    for (int g = 0; g < l.Out / 4; g++)
                    {
                        l.Bias[g] = new Vector4(bias[g * 4], bias[g * 4 + 1], bias[g * 4 + 2], bias[g * 4 + 3]);
                        for (int h = 0; h < l.H; h++) for (int w = 0; w < l.W; w++) for (int i = 0; i < l.In; i++)
                        {
                            Func<int, float> at = k => (sbyte)q[((g * 4 + k) * l.In + i) * l.H * l.W + h * l.W + w] * scale[g * 4 + k];
                            l.K[((h * l.W + w) * l.In + i) * (l.Out / 4) + g] = new Vector4(at(0), at(1), at(2), at(3));
                        }
                    }
                }
            }
        }

        // A picture of h rows, w columns and l.In values each, to one with l.Out values each; negative becomes 0.
        static float[] Conv(float[] x, int h, int w, Layer l, int sy, int sx, int py, int px, out int oh, out int ow, bool relu)
        {
            oh = (h + 2 * py - l.H) / sy + 1;
            ow = (w + 2 * px - l.W) / sx + 1;
            int g = l.Out / 4, ci = l.In;
            var o = new float[oh * ow * l.Out];
            var acc = new Vector4[g];
            var K = l.K;
            for (int y = 0; y < oh; y++)
                for (int c = 0; c < ow; c++)
                {
                    Array.Copy(l.Bias, acc, g);
                    for (int a = 0; a < l.H; a++)
                    {
                        int iy = y * sy - py + a;
                        if (iy < 0 || iy >= h) continue;
                        for (int b = 0; b < l.W; b++)
                        {
                            int ix = c * sx - px + b;
                            if (ix < 0 || ix >= w) continue;
                            Add(acc, x, (iy * w + ix) * ci, ci, K, (a * l.W + b) * ci * g);
                        }
                    }
                    Store(acc, o, (y * ow + c) * l.Out, relu);
                }
            return o;
        }

        // acc += each input value times its weights. Most values are 0 (no ink), so those are passed over.
        static void Add(Vector4[] acc, float[] x, int at, int n, Vector4[] K, int k)
        {
            int g = acc.Length;
            for (int i = 0; i < n; )
            {
                // Two that count at a time: half the loading and storing.
                while (i < n && x[at + i] == 0) i++;
                if (i >= n) break;
                int p = k + i * g;
                var u = new Vector4(x[at + i]);
                i++;
                while (i < n && x[at + i] == 0) i++;
                if (i >= n)
                {
                    for (int j = 0; j < acc.Length; j++) acc[j] += K[p + j] * u;
                    break;
                }
                int q = k + i * g;
                var v = new Vector4(x[at + i]);
                i++;
                for (int j = 0; j < acc.Length; j++) acc[j] += K[p + j] * u + K[q + j] * v;
            }
        }

        static void Store(Vector4[] acc, float[] o, int at, bool relu)
        {
            for (int j = 0; j < acc.Length; j++) (relu ? Vector4.Max(acc[j], Vector4.Zero) : acc[j]).CopyTo(o, at + j * 4);
        }

        // Each value looks along the line by itself (one weight per value and place).
        static float[] Along(float[] x, int w, Layer l, int gap)
        {
            int c = l.Out, g = c / 4, half = l.H / 2;
            var o = new float[x.Length];
            var acc = new Vector4[g];
            for (int t = 0; t < w; t++)
            {
                Array.Copy(l.Bias, acc, g);
                for (int a = 0; a < l.H; a++)
                {
                    int s = t + (a - half) * gap;
                    if (s < 0 || s >= w) continue;
                    for (int j = 0, i = s * c, k = a * g; j < acc.Length; j++, i += 4) acc[j] += l.K[k + j] * new Vector4(x[i], x[i + 1], x[i + 2], x[i + 3]);
                }
                Store(acc, o, t * c, true);
            }
            return o;
        }

        static readonly int[] Gaps = { 1, 1, 2, 2, 1 };

        /// What each step along the line looks like: `steps` times Out values, higher is likelier.
        internal float[] Run(byte[] line, int width, out int steps)
        {
            var x = new float[line.Length];
            for (int i = 0; i < x.Length; i++) x[i] = line[i] / 255f;
            int h = Rows, w = width;
            x = Conv(x, h, w, ls[0], 1, 1, 1, 1, out h, out w, true);
            x = Conv(x, h, w, ls[1], 2, 2, 1, 1, out h, out w, true);
            x = Conv(x, h, w, ls[2], 2, 1, 1, 1, out h, out w, true);
            x = Conv(x, h, w, ls[3], 1, 1, 1, 1, out h, out w, true);
            x = Conv(x, h, w, ls[4], 2, 1, 1, 1, out h, out w, true);
            x = Conv(x, h, w, ls[5], 1, 1, 0, 1, out h, out w, true);
            for (int b = 0; b < Gaps.Length; b++)
            {
                int one;
                var y = Conv(Along(x, w, ls[6 + 2 * b], Gaps[b]), 1, w, ls[7 + 2 * b], 1, 1, 0, 0, out one, out w, true);
                for (int i = 0; i < x.Length; i++) x[i] += y[i];
            }
            x = Conv(x, 1, w, ls[ls.Length - 1], 1, 1, 0, 0, out h, out w, false);
            steps = w;
            return x;
        }
    }

    /// Finds the lines of text in a picture by its pixels: small marks that stand out from what is beside
    /// them, side by side at the same height. Windows OCR only reports the words it could read.
    static class LineFinder
    {
        class Mark { public int L, T, R, B; public int H { get { return B - T + 1; } } }

        const int Edge = 22;       // how much a pixel must differ from the next one to be part of a mark

        internal static List<Rectangle> Find(byte[] grey, int W, int H)
        {
            var marks = Marks(grey, W, H);
            marks.Sort((a, b) => a.L.CompareTo(b.L));
            // The outline of a button, box or badge has letters inside it, wide apart from each other.
            for (int i = 0; i < marks.Count; i++)
            {
                var f = marks[i];
                int fw = f.R - f.L + 1, inside = 0, wide = 0;
                if (f.H < 10 || fw < 2 * f.H && f.H < 40) continue;
                for (int j = i + 1; j < marks.Count && marks[j].L < f.R && inside < 3; j++)
                    if (marks[j].R < f.R && marks[j].T > f.T && marks[j].B < f.B && marks[j].H >= 4) { inside++; wide += marks[j].R - marks[j].L; }
                if (inside >= (fw < 2 * f.H ? 3 : 2) || fw >= 2 * f.H && wide > 0.35 * fw) f.T = int.MinValue;
            }
            marks.RemoveAll(m => m.T == int.MinValue);
            // Left to right: each mark joins the line it continues, or starts one.
            var open = new List<Mark>();
            var lines = new List<Mark>();
            foreach (var m in marks)
            {
                Mark best = null;
                double top = 0;
                for (int i = open.Count - 1; i >= 0; i--)
                {
                    var l = open[i];
                    int h = Math.Max(l.H, Math.Min(m.H, 2 * l.H)), gap = m.L - l.R;
                    if (gap > 1.5 * Math.Max(h, 8) + 2) { if (gap > 200) open.RemoveAt(i); continue; }
                    double o = Overlap(l, m) / (double)Math.Min(l.H, m.H);
                    if (o < 0.5 || Math.Max(l.H, m.H) > 3.2 * Math.Min(l.H, m.H) && Math.Max(l.H, m.H) > 40) continue;
                    // Between two lines, the one nearer in height and place.
                    double s = Overlap(l, m) / (double)(Math.Max(l.B, m.B) - Math.Min(l.T, m.T) + 1) - 0.002 * gap;
                    if (best == null || s > top) { best = l; top = s; }
                }
                if (best == null) { var n = new Mark { L = m.L, T = m.T, R = m.R, B = m.B }; open.Add(n); lines.Add(n); }
                else { best.T = Math.Min(best.T, m.T); best.B = Math.Max(best.B, m.B); best.R = Math.Max(best.R, m.R); }
            }
            // Pieces of one line: a dot, a dash or an underscore apart, or two halves of it.
            for (bool again = true; again; )
            {
                again = false;
                lines.Sort((a, b) => a.T.CompareTo(b.T));
                for (int i = 0; i < lines.Count; i++)
                    for (int j = i + 1; j < lines.Count; j++)
                    {
                        Mark a = lines[i], b = lines[j];
                        if (b.T > a.B + Math.Max(a.H, 12)) break;
                        int big = Math.Max(a.H, b.H), small = Math.Min(a.H, b.H), gap = Math.Max(a.L, b.L) - Math.Min(a.R, b.R);
                        if (gap > 1.2 * big) continue;
                        bool same = Overlap(a, b) >= 0.6 * small;
                        // An underscore or comma just under the letters, a quote just above them.
                        bool stray = small <= 0.4 * big && small <= 6 && Math.Max(a.T, b.T) - Math.Min(a.B, b.B) <= 0.2 * big && gap < 0.6 * big;
                        if (!same && !stray) continue;
                        a.L = Math.Min(a.L, b.L); a.R = Math.Max(a.R, b.R); a.T = Math.Min(a.T, b.T); a.B = Math.Max(a.B, b.B);
                        lines.RemoveAt(j--);
                        again = true;
                    }
            }
            var found = new List<Rectangle>();
            foreach (var l in lines) if (l.H >= 5 && l.R - l.L >= 2) Split(grey, W, H, Rectangle.FromLTRB(l.L, l.T, Math.Min(W, l.R + 2), Math.Min(H, l.B + 2)), found);
            return found;
        }

        /// Two lines whose soft edges touch come as one box: cut it at the emptiest row near the middle.
        static void Split(byte[] g, int W, int H, Rectangle r, List<Rectangle> found)
        {
            r = Tight(g, W, H, r);
            if (r.Height >= 14 && r.Width > 3 * r.Height)
            {
                // How much each row changes from pixel to pixel: a lot through letters, little between lines.
                var rows = new int[r.Height];
                int peak = 0, at = -1;
                for (int y = 0; y < r.Height; y++)
                {
                    for (int x = r.Left + 1, i = (r.Top + y) * W; x < r.Right; x++) rows[y] += Math.Max(0, Math.Abs(g[i + x] - g[i + x - 1]) - 6);
                    peak = Math.Max(peak, rows[y]);
                }
                for (int y = r.Height * 3 / 10; y <= r.Height * 7 / 10; y++) if (at < 0 || rows[y] < rows[at]) at = y;
                int up = 0, down = 0;
                for (int y = 0; y < r.Height; y++) if (y < at) up = Math.Max(up, rows[y]); else down = Math.Max(down, rows[y]);
                if (rows[at] < 0.14 * Math.Min(up, down) && Math.Min(up, down) > 0.35 * peak)
                {
                    Split(g, W, H, new Rectangle(r.X, r.Y, r.Width, at), found);
                    Split(g, W, H, new Rectangle(r.X, r.Y + at, r.Width, r.Height - at), found);
                    return;
                }
            }
            found.Add(r);
        }

        /// The box around the ink that is at least a third as strong as the line's strongest: soft
        /// edges and the smear around letters in a JPEG make it a few pixels too large.
        static Rectangle Tight(byte[] g, int W, int H, Rectangle r)
        {
            var hist = new int[256];
            for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++) hist[g[y * W + x]]++;
            int n = r.Width * r.Height, bg = -1, lo = -1, hi = -1;
            for (int i = 0, sum = 0; i < 256; i++)
            {
                sum += hist[i];
                if (lo < 0 && sum > n * 0.02) lo = i;
                if (bg < 0 && sum > n * 0.5) bg = i;
                if (hi < 0 && sum > n * 0.98) hi = i;
            }
            int cut = Math.Max(10, Math.Max(bg - lo, hi - bg) / 3);
            int l = r.Right, t = r.Bottom, e = r.Left - 1, b = r.Top - 1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                    if (Math.Abs(g[y * W + x] - bg) >= cut) { if (x < l) l = x; if (x > e) e = x; if (y < t) t = y; b = y; }
            return e < l || b - t < 3 ? r : Rectangle.FromLTRB(l, t, e + 1, b + 1);
        }

        static int Overlap(Mark a, Mark b) { return Math.Min(a.B, b.B) - Math.Max(a.T, b.T) + 1; }

        /// Connected marks: letters, or a few that touch. Frames, rules and pictures are left out.
        static List<Mark> Marks(byte[] g, int W, int H)
        {
            var id = new int[W];           // the mark each pixel of the row above belongs to, + 1
            var now = new int[W];
            var parent = new List<int>();
            var box = new List<Mark>();
            Func<int, int> root = i => { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; };
            for (int y = 0; y < H; y++)
            {
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    int p = g[row + x];
                    bool on = x + 1 < W && Math.Abs(p - g[row + x + 1]) > Edge || y + 1 < H && Math.Abs(p - g[row + W + x]) > Edge;
                    if (!on) { now[x] = 0; continue; }
                    int r = -1;
                    for (int k = -1; k <= 1; k++)
                    {
                        if (x + k < 0 || x + k >= W || id[x + k] == 0) continue;
                        int o = root(id[x + k] - 1);
                        if (r < 0) r = o; else if (o != r) r = Join(parent, box, r, o);
                    }
                    if (x > 0 && now[x - 1] != 0) { int o = root(now[x - 1] - 1); if (r < 0) r = o; else if (o != r) r = Join(parent, box, r, o); }
                    if (r < 0) { r = parent.Count; parent.Add(r); box.Add(new Mark { L = x, T = y, R = x, B = y }); }
                    var m = box[r];
                    if (x < m.L) m.L = x;
                    if (x > m.R) m.R = x;
                    m.B = y;
                    now[x] = r + 1;
                }
                var t = id; id = now; now = t;
            }
            var marks = new List<Mark>();
            for (int i = 0; i < box.Count; i++)
            {
                if (parent[i] != i) continue;
                var m = box[i];
                int w = m.R - m.L + 1, h = m.H;
                if (w * h < 2 || h > 160 || h <= 3 && w > 24 || w <= 3 && h > 40 || w > 40 * Math.Max(h, 6)) continue;
                // The difference lies between two pixels: the mark itself starts one further on.
                marks.Add(m);
            }
            return marks;
        }

        static int Join(List<int> parent, List<Mark> box, int a, int b)
        {
            parent[b] = a;
            Mark m = box[a], o = box[b];
            m.L = Math.Min(m.L, o.L); m.T = Math.Min(m.T, o.T); m.R = Math.Max(m.R, o.R); m.B = Math.Max(m.B, o.B);
            return a;
        }
    }

    /// Reads text the careful way. The screenshot goes to Windows OCR several times, prepared
    /// differently each time (enlarged to the letter size it reads best, grey, black and white,
    /// thicker), and each line is the version the readings agree on most. In IP and MAC
    /// addresses and numbers, look-alike letters are put right (O to 0, l to 1).
    static class Reader
    {
        // Measured on screenshots of addresses: Windows OCR reads best when a line's box is about
        // this many pixels tall (12 px text enlarged 2 to 2.5 times); much larger reads worse.
        const float Target = 24;
        const int Pad = 24;        // a white margin: text touching the edge is often missed
        enum Prep { None, Bw }

        // A full-screen capture enlarged is a lot of pixels: no one picture larger than this, and no
        // more than this much, or three pictures, in memory at once (they are read at the same time).
        const double MaxPicture = 6e6, MaxBatch = 12e6;

        /// One way of preparing the picture: what from, how much larger, and how.
        class Way { public string Name; public Bitmap Src; public float Scale; public Prep Prep; }

        internal static List<OcrPass> Read(Bitmap img, bool harder, Func<Bitmap[], string[]> ocr, int maxDim)
        {
            // Shot's own reader works on a copy of the picture while Windows OCR reads this one.
            using (var copy = img.Clone(new Rectangle(0, 0, img.Width, img.Height), PixelFormat.Format32bppArgb))
            {
                var own = System.Threading.Tasks.Task.Factory.StartNew(() =>
                {
                    // Without it (Reader.dat missing or damaged) there is still Windows OCR.
                    try { return Own(copy); } catch (Exception) { return null; }
                });
                List<OcrPass> passes;
                try { passes = ReadWindows(img, harder, ocr, maxDim); } finally { own.Wait(); }
                if (own.Result != null) passes.Insert(0, own.Result);
                return passes;
            }
        }

        static List<OcrPass> ReadWindows(Bitmap img, bool harder, Func<Bitmap[], string[]> ocr, int maxDim)
        {
            var passes = new List<OcrPass>();
            var done = new List<Way>();
            var todo = new List<Way>();
            float side = Math.Max(img.Width, img.Height), limit = (maxDim > 0 ? maxDim : 4096) - 2 * Pad;
            float most = Math.Min(limit / side, (float)Math.Sqrt(MaxPicture / ((double)img.Width * img.Height)));
            using (var grey = Grey(img))
            {
                var ink = new Ink(grey);
                // Each way once: the same preparation at nearly the same size reads the same.
                Action<string, Bitmap, float, Prep> pass = (name, src, k, prep) =>
                {
                    k = Math.Max(0.25f, Math.Min(k, most));
                    if (done.Exists(d => d.Name == name && Math.Abs(d.Scale - k) < 0.2f)) return;
                    var w = new Way { Name = name, Src = src, Scale = k, Prep = prep };
                    done.Add(w);
                    todo.Add(w);
                };
                // The first reading tells how tall the text is; the others are read together.
                pass("grey", grey, 2, Prep.None);
                ReadAll(todo, passes, ocr, ink);
                float h = LineHeight(passes[0]);
                float s = h > 0 ? Math.Max(1, Math.Min(4, Target / h)) : 2;
                pass("grey", grey, s, Prep.None);
                pass("original colours", img, s, Prep.None);
                pass("black and white", grey, s, Prep.Bw);
                pass("grey", grey, s * 1.25f, Prep.None);
                pass("grey", grey, s * 0.8f, Prep.None);
                if (harder)
                {
                    pass("original colours", img, s * 0.8f, Prep.None);
                    pass("original colours", img, s * 1.25f, Prep.None);
                    pass("black and white", grey, s * 0.8f, Prep.Bw);
                    pass("grey", grey, 1.5f, Prep.None);
                    pass("grey", grey, 3, Prep.None);
                    pass("original colours", img, 2, Prep.None);
                }
                ReadAll(todo, passes, ocr, ink);
            }
            return passes;
        }

        /// Prepares and reads `todo` in batches that fit in memory; Windows reads each batch at once.
        static void ReadAll(List<Way> todo, List<OcrPass> passes, Func<Bitmap[], string[]> ocr, Ink ink)
        {
            Func<Way, double> size = w => (w.Src.Width * w.Scale + 2 * Pad) * (w.Src.Height * w.Scale + 2 * Pad);
            for (int i = 0; i < todo.Count; )
            {
                var batch = new List<Bitmap>();
                int first = i;
                try
                {
                    for (double px = 0; i < todo.Count && (batch.Count == 0 || batch.Count < 3 && px + size(todo[i]) <= MaxBatch); i++)
                    {
                        px += size(todo[i]);
                        batch.Add(Prepare(todo[i]));
                    }
                    var raw = ocr(batch.ToArray()) ?? new string[0];
                    for (int j = 0; j < batch.Count; j++)
                    {
                        var w = todo[first + j];
                        passes.Add(new OcrPass { Name = w.Name + ", " + w.Scale.ToString("0.#", CultureInfo.InvariantCulture) + "\u00d7", Lines = Parse(j < raw.Length ? raw[j] ?? "" : "", w.Scale, Pad, ink) });
                    }
                }
                finally { foreach (var b in batch) b.Dispose(); }
            }
            todo.Clear();
        }

        static Bitmap Prepare(Way way)
        {
            var src = way.Src;
            int w = Math.Max(1, (int)Math.Round(src.Width * way.Scale)), h = Math.Max(1, (int)Math.Round(src.Height * way.Scale));
            var b = new Bitmap(w + 2 * Pad, h + 2 * Pad, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new ImageAttributes())
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(Pad, Pad, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            if (way.Prep == Prep.Bw) BlackAndWhite(b);
            return b;
        }

        static byte[] Pixels(Bitmap b)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[d.Stride * b.Height];
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            b.UnlockBits(d);
            return px;
        }

        static void SetPixels(Bitmap b, byte[] px)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, d.Scan0, px.Length);
            b.UnlockBits(d);
        }

        static int Percentile(int[] hist, int n, float q)
        {
            int at = (int)(n * q), sum = 0;
            for (int i = 0; i < 256; i++) { sum += hist[i]; if (sum > at) return i; }
            return 255;
        }

        /// Grey, dark text on a light background, at full contrast.
        internal static Bitmap Grey(Bitmap img)
        {
            int w = img.Width, h = img.Height, n = w * h;
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) g.DrawImage(img, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
            var px = Pixels(b);
            var hist = new int[256];
            for (int i = 0; i < px.Length; i += 4)
            {
                int l = (px[i + 2] * 299 + px[i + 1] * 587 + px[i] * 114) / 1000;
                px[i] = (byte)l;
                hist[l]++;
            }
            // Mostly dark means light text on a dark background: turn it around.
            bool invert = Percentile(hist, n, 0.5f) < 128;
            int lo = Percentile(hist, n, 0.01f), hi = Percentile(hist, n, 0.99f);
            if (hi - lo < 40) { lo = 0; hi = 255; }
            for (int i = 0; i < px.Length; i += 4)
            {
                int v = Ui.Clamp((px[i] - lo) * 255 / (hi - lo), 0, 255);
                if (invert) v = 255 - v;
                px[i] = px[i + 1] = px[i + 2] = (byte)v;
                px[i + 3] = 255;
            }
            SetPixels(b, px);
            return b;
        }

        /// Otsu's threshold: the grey level that best splits text from background.
        internal static int Otsu(int[] hist, int n)
        {
            double sum = 0, sumB = 0, best = -1;
            for (int i = 0; i < 256; i++) sum += i * (double)hist[i];
            int wB = 0, t = 128;
            for (int i = 0; i < 256; i++)
            {
                wB += hist[i];
                if (wB == 0) continue;
                int wF = n - wB;
                if (wF == 0) break;
                sumB += i * (double)hist[i];
                double mB = sumB / wB, mF = (sum - sumB) / wF, between = (double)wB * wF * (mB - mF) * (mB - mF);
                if (between > best) { best = between; t = i; }
            }
            return t;
        }

        static void BlackAndWhite(Bitmap b)
        {
            var px = Pixels(b);
            var hist = new int[256];
            for (int i = 0; i < px.Length; i += 4) hist[px[i]]++;
            int t = Otsu(hist, px.Length / 4);
            for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = (byte)(px[i] <= t ? 0 : 255);
            SetPixels(b, px);
        }

        static float LineHeight(OcrPass p)
        {
            if (p.Lines.Count == 0) return 0;
            var hs = new List<float>();
            foreach (var l in p.Lines) hs.Add(l.Box.Height);
            hs.Sort();
            return hs[hs.Count / 2];
        }

        // ----- Shot's own reader: find the lines, then read each letter by letter

        static LetterNet net;

        /// Every line of text in the picture, read by the network; null when Reader.dat is not there.
        internal static OcrPass Own(Bitmap img)
        {
            if (net == null)
            {
                if (App.ReaderFile == null || !File.Exists(App.ReaderFile)) return null;
                net = new LetterNet(File.ReadAllBytes(App.ReaderFile));
            }
            int w = img.Width, h = img.Height;
            var px = Pixels(img);
            var grey = new byte[w * h];
            for (int i = 0; i < grey.Length; i++) grey[i] = (byte)((px[i * 4 + 2] * 299 + px[i * 4 + 1] * 587 + px[i * 4] * 114) / 1000);
            var boxes = LineFinder.Find(grey, w, h);
            var lines = new OcrLine[boxes.Count];
            System.Threading.Tasks.Parallel.For(0, lines.Length, i => lines[i] = OwnLine(grey, w, h, boxes[i]));
            return new OcrPass { Name = "Shot's own reader", Own = true, Lines = lines.Where(l => l.Text.Length > 0).ToList() };
        }

        // The size it reads best: the ink of a line this many rows tall (most of its training was near it).
        const float InkRows = 16;

        static OcrLine OwnLine(byte[] grey, int w, int h, Rectangle box)
        {
            float k = InkRows / box.Height, room = 0.6f * box.Height;
            int width, steps;
            var line = Cut(grey, w, h, box.Left - room, box.Right + room, box.Top + box.Height / 2f, k, out width);
            var y = net.Run(line, width, out steps);
            double sure;
            var text = Letters(y, steps, out sure);
            return new OcrLine(box, text) { Sure = sure };
        }

        /// The likeliest letter at each step: a letter seen for several steps in a row is one letter,
        /// unless there is a step of nothing between. `sure`: how likely they were on the whole, 0 to 1.
        static string Letters(float[] y, int steps, out double sure)
        {
            int n = y.Length / steps, known = Math.Min(LetterNet.Letters.Length, n - 1);
            var sb = new StringBuilder();
            int last = 0, count = 0;
            double logs = 0;
            for (int t = 0; t < steps; t++)
            {
                int best = 0;
                for (int c = 1; c <= known; c++) if (y[t * n + c] > y[t * n + best]) best = c;
                double sum = 0;
                for (int c = 0; c <= known; c++) sum += Math.Exp(y[t * n + c] - y[t * n + best]);
                if (best != 0 || sum > 1.05) { logs -= Math.Log(sum); count++; }
                if (best != 0 && best != last) sb.Append(LetterNet.Letters[best - 1]);
                last = best;
            }
            sure = count == 0 ? 0 : Math.Exp(logs / count);
            // Three dots look the same as the one-letter kind, and are what people type and paste.
            return sb.Replace("\u2026", "...").ToString().Trim();
        }

        /// Cuts one line out of the grey picture for the network: 32 rows, `k` times larger, ink 255 on 0.
        // For each output pixel: the first source pixel and the weights (a triangle, widened when shrinking).
        static void Weights(int n, float origin, float k, int size, out int[] first, out float[][] w)
        {
            first = new int[n];
            w = new float[n][];
            float r = Math.Max(1f, 1f / k);
            for (int i = 0; i < n; i++)
            {
                float c = origin + (i + 0.5f) / k - 0.5f;
                int a = (int)Math.Floor(c - r) + 1, b = (int)Math.Ceiling(c + r) - 1;
                if (b < a) b = a;
                var v = new float[b - a + 1];
                float sum = 0;
                for (int j = a; j <= b; j++) sum += v[j - a] = Math.Max(1e-4f, 1 - Math.Abs(j - c) / r);
                for (int j = 0; j < v.Length; j++) v[j] /= sum;
                first[i] = a;
                w[i] = v;
            }
        }

        static byte[] Cut(byte[] grey, int W, int H, float x0, float x1, float cy, float k, out int width)
        {
            int n = width = Math.Max(8, (int)Math.Round((x1 - x0) * k));
            int[] fx, fy;
            float[][] wx, wy;
            Weights(n, x0, k, W, out fx, out wx);
            Weights(LetterNet.Rows, cy - LetterNet.Rows / 2f / k, k, H, out fy, out wy);
            int y0 = fy[0], y1 = fy[LetterNet.Rows - 1] + wy[LetterNet.Rows - 1].Length;
            var tmp = new float[(y1 - y0) * n];
            for (int y = y0; y < y1; y++)
            {
                int row = Math.Max(0, Math.Min(H - 1, y)) * W;
                for (int i = 0; i < n; i++)
                {
                    float s = 0;
                    var v = wx[i];
                    for (int j = 0; j < v.Length; j++) s += v[j] * grey[row + Math.Max(0, Math.Min(W - 1, fx[i] + j))];
                    tmp[(y - y0) * n + i] = s;
                }
            }
            var o = new float[LetterNet.Rows * n];
            var hist = new int[256];
            for (int r = 0; r < LetterNet.Rows; r++)
                for (int i = 0; i < n; i++)
                {
                    float s = 0;
                    for (int j = 0; j < wy[r].Length; j++) s += wy[r][j] * tmp[(fy[r] - y0 + j) * n + i];
                    o[r * n + i] = s;
                    hist[Math.Max(0, Math.Min(255, (int)(s + 0.5f)))]++;
                }
            // Background: the middle level. Ink: whichever end is further from it.
            int bg = Level(hist, o.Length, 0.5f), lo = Level(hist, o.Length, 0.01f), hi = Level(hist, o.Length, 0.99f);
            float range = Math.Max(12, Math.Max(bg - lo, hi - bg)) * (bg - lo >= hi - bg ? -1 : 1);
            var d = new byte[o.Length];
            for (int i = 0; i < d.Length; i++) d[i] = (byte)Math.Max(0, Math.Min(255, (o[i] - bg) / range * 255 + 0.5f));
            return d;
        }

        static int Level(int[] hist, int n, float q)
        {
            int at = (int)(n * q), sum = 0;
            for (int i = 0; i < 256; i++) { sum += hist[i]; if (sum > at) return i; }
            return 255;
        }

        /// Shot.ps1 hands over one word per row: line number, x, y, width, height, text,
        /// in the enlarged picture's pixels.
        internal static List<OcrLine> Parse(string raw, float s, int pad, Ink ink)
        {
            var rows = new List<List<KeyValuePair<RectangleF, string>>>();
            string at = null;
            foreach (var row in raw.Split('\n'))
            {
                var f = row.TrimEnd('\r').Split(new[] { '\t' }, 6);
                if (f.Length < 6 || f[5].Length == 0) continue;
                if (f[0] != at) rows.Add(new List<KeyValuePair<RectangleF, string>>());
                at = f[0];
                Func<int, float> num = i => float.Parse(f[i], CultureInfo.InvariantCulture);
                rows[rows.Count - 1].Add(new KeyValuePair<RectangleF, string>(new RectangleF((num(1) - pad) / s, (num(2) - pad) / s, num(3) / s, num(4) / s), f[5]));
            }
            // OCR breaks a line at a wide gap ("Listening on 0." | "0.0.0:8080"); a gap
            // narrower than the letters are tall is still the same line.
            for (bool merged = true; merged; )
            {
                merged = false;
                for (int i = 0; i < rows.Count && !merged; i++)
                    for (int j = 0; j < rows.Count && !merged; j++)
                    {
                        if (i == j) continue;
                        RectangleF a = Box(rows[i]), b = Box(rows[j]);
                        float v = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top), h = Math.Max(a.Height, b.Height), gap = b.Left - a.Right;
                        if (v < 0.6f * Math.Min(a.Height, b.Height) || gap < -0.2f * h || gap > h) continue;
                        rows[i].AddRange(rows[j]);
                        rows.RemoveAt(j);
                        merged = true;
                    }
            }
            if (ink != null) foreach (var r in rows) Pipes(ink, r);
            return rows.ConvertAll<OcrLine>(Line);
        }

        /// How dark each pixel of the grey picture is, for finding the | that OCR gets wrong.
        internal class Ink
        {
            public readonly int W, H;
            readonly byte[] d;
            public Ink(Bitmap grey)
            {
                W = grey.Width;
                H = grey.Height;
                var px = Pixels(grey);
                d = new byte[W * H];
                for (int i = 0; i < d.Length; i++) d[i] = (byte)(255 - px[i * 4]);
            }
            // Fairly low: a thin stroke between two pixel columns is only half dark in each.
            public bool At(int x, int y) { return x >= 0 && y >= 0 && x < W && y < H && d[y * W + x] > 100; }
            /// The strokes found on each line, kept for the other readings of the same picture:
            /// they put that line in nearly the same place (to within a few pixels).
            public readonly Dictionary<Rectangle, List<RectangleF>> Found = new Dictionary<Rectangle, List<RectangleF>>();
        }

        /// Windows OCR reads | as l or I, or leaves it out. A | is a thin straight stroke that
        /// stands alone, reaches up to the top of the letters and goes below the line they sit
        /// on, which l, I and 1 never do. Each one found is put right in `words`, or added.
        static void Pipes(Ink ink, List<KeyValuePair<RectangleF, string>> words)
        {
            var box = Box(words);
            float lh = box.Height;
            foreach (var st in Strokes(ink, box))
            {
                float cx = st.X + st.Width / 2;
                int w = words.FindIndex(p => cx >= p.Key.Left - 0.1f * lh && cx <= p.Key.Right + 0.1f * lh);
                if (w < 0)
                {
                    // OCR left it out.
                    int at = words.FindIndex(p => p.Key.Left > cx);
                    words.Insert(at < 0 ? words.Count : at, new KeyValuePair<RectangleF, string>(st, "|"));
                    continue;
                }
                // The l, I or 1 nearest to where the stroke is in the word.
                var word = words[w];
                string t = word.Value;
                float pos = (cx - word.Key.Left) / Math.Max(1, word.Key.Width) * t.Length - 0.5f;
                int pick = -1;
                for (int c = 0; c < t.Length; c++)
                    if ("lI1|!i".IndexOf(t[c]) >= 0 && Math.Abs(c - pos) <= 1.5f && (pick < 0 || Math.Abs(c - pos) < Math.Abs(pick - pos))) pick = c;
                if (pick < 0) continue;
                // It stands alone, so OCR's "MACI" was "MAC |" (but "II" stays together as "||").
                string before = t.Substring(0, pick), after = t.Substring(pick + 1);
                if (before.Length > 0 && "lI1|!i".IndexOf(before[before.Length - 1]) < 0) before += " ";
                if (after.Length > 0 && "lI1|!i".IndexOf(after[0]) < 0) after = " " + after;
                words[w] = new KeyValuePair<RectangleF, string>(word.Key, before + "|" + after);
            }
        }

        static List<RectangleF> Strokes(Ink ink, RectangleF box)
        {
            var key = new Rectangle((int)box.Left >> 3, (int)box.Top >> 3, (int)box.Right >> 3, (int)box.Bottom >> 3);
            List<RectangleF> found;
            if (ink.Found.TryGetValue(key, out found)) return found;
            ink.Found[key] = found = new List<RectangleF>();
            float lh = box.Height;
            int x0 = Math.Max(0, (int)(box.Left - lh)), x1 = Math.Min(ink.W - 1, (int)(box.Right + lh));
            int y0 = Math.Max(0, (int)(box.Top - 0.5f * lh)), y1 = Math.Min(ink.H - 1, (int)(box.Bottom + 0.5f * lh));
            int n = x1 - x0 + 1;
            if (n < 3 || y1 - y0 < 6) return found;

            // Each column's longest run of ink.
            var top = new int[n];
            var bot = new int[n];
            for (int i = 0; i < n; i++)
            {
                top[i] = -1;
                for (int y = y0, run = 0, best = 0; y <= y1; y++)
                {
                    if (!ink.At(x0 + i, y)) { run = 0; continue; }
                    if (++run > best) { best = run; top[i] = y - run + 1; bot[i] = y; }
                }
            }
            // The band of small letters (or digits) holds the most ink per row: from its top (mid)
            // down to the line the letters sit on (baseLine).
            int r0 = Math.Max(0, (int)box.Top), r1 = Math.Min(ink.H - 1, (int)Math.Ceiling(box.Bottom));
            if (r1 - r0 < 4) return found;
            var rows = new int[r1 - r0 + 1];
            int peak = 0;
            for (int y = r0; y <= r1; y++)
            {
                for (int x = x0; x <= x1; x++) if (ink.At(x, y)) rows[y - r0]++;
                if (rows[y - r0] > rows[peak]) peak = y - r0;
            }
            int lim = Math.Max(1, rows[peak] * 2 / 5), lo = peak, hi = peak;
            while (lo > 0 && rows[lo - 1] >= lim) lo--;
            while (hi < rows.Length - 1 && rows[hi + 1] >= lim) hi++;
            int mid = r0 + lo, baseLine = r0 + hi, body = baseLine - mid;
            if (body < 4) return found;
            int side = Math.Max(1, (int)Math.Round(0.25 * body)), maxW = Math.Max(2, (int)Math.Round(0.25 * body));

            Func<int, bool> tall = i => top[i] >= 0 && top[i] > y0 && bot[i] < y1
                && top[i] <= mid + 0.15 * body && bot[i] >= baseLine + Math.Max(1, 0.12 * body);
            for (int i = 0; i < n; i++)
            {
                if (!tall(i)) continue;
                int j = i;
                while (j + 1 < n && tall(j + 1)) j++;
                int gL = i, gR = j;
                i = j;
                if (gR - gL + 1 > maxW) continue;
                int ts = int.MaxValue, bs = 0;
                for (int k = gL; k <= gR; k++) { ts = Math.Min(ts, top[k]); bs = Math.Max(bs, bot[k]); }
                // Alone: nothing beside it from the top of the small letters down (a p or q has its
                // bowl there), and no arms at its ends (a [ or ]).
                // (Its own soft edge, one pixel either side, is not a neighbour.)
                bool alone = true;
                for (int y = ts; y <= bs && alone; y++)
                    for (int k = 2; k <= side + 1 && alone; k++)
                        if (ink.At(x0 + gL - k, y) || ink.At(x0 + gR + k, y)) alone = false;
                if (alone) found.Add(new RectangleF(x0 + gL, ts, gR - gL + 1, bs - ts + 1));
            }
            return found;
        }

        static RectangleF Box(List<KeyValuePair<RectangleF, string>> words)
        {
            var box = words[0].Key;
            foreach (var w in words) box = RectangleF.Union(box, w.Key);
            return box;
        }

        static OcrLine Line(List<KeyValuePair<RectangleF, string>> words)
        {
            float h = 0;
            foreach (var w in words) h = Math.Max(h, w.Key.Height);
            var box = words[0].Key;
            var sb = new StringBuilder(words[0].Value);
            string word = words[0].Value;
            for (int i = 1; i < words.Count; i++)
            {
                var a = words[i - 1];
                var b = words[i];
                float gap = b.Key.Left - a.Key.Right;
                // (|| in a code font: two strokes a letter apart; "| |" is three letters apart.)
                bool pipes = word.EndsWith("|") && b.Value.StartsWith("|") && gap < 0.8f * h;
                if (gap < 0.1f * h || pipes || gap < 0.6f * h && Glue(word, b.Value)) word += b.Value;
                else { sb.Append(' '); word = b.Value; }
                sb.Append(b.Value);
                box = RectangleF.Union(box, b.Key);
            }
            return new OcrLine(box, sb.ToString());
        }

        const string Seps = ".:-";

        /// "192.168." + "1.10", "00:1" + "a:2b:3c:4d:5e": an address that OCR split in two.
        internal static bool Glue(string a, string b)
        {
            if (a.EndsWith("|") || b.StartsWith("|")) return false;
            if (Address(Trim(a + b)) != null) return true;
            if (Seps.IndexOf(a[a.Length - 1]) < 0 && Seps.IndexOf(b[0]) < 0) return false;
            return Part(a) && Part(b);
        }

        static string Trim(string t) { return t.Trim("([{<|\"'".ToCharArray()).TrimEnd(",;)]}>|\"'.".ToCharArray()); }

        // Hex digits and separators only, with a digit in it or one group of two (a MAC's "AA").
        static bool Part(string s)
        {
            bool digit = false;
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9') digit = true;
                else if (Seps.IndexOf(c) < 0 && !Uri.IsHexDigit(c) && HexFrom.IndexOf(c) < 0) return false;
            }
            return digit || s.Trim(Seps.ToCharArray()).Length == 2;
        }

        static readonly Regex IPv4 = new Regex(@"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(/\d{1,2})?(:\d{1,5})?$"),
            Mac = new Regex(@"^[0-9A-Fa-f]{2}([:-])[0-9A-Fa-f]{2}(\1[0-9A-Fa-f]{2}){4}$"),
            Guid36 = new Regex(@"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$"),
            MacDots = new Regex(@"^[0-9A-Fa-f]{4}\.[0-9A-Fa-f]{4}\.[0-9A-Fa-f]{4}$"),
            IPv6 = new Regex(@"^((?=.*::)[0-9A-Fa-f]{0,4}(:[0-9A-Fa-f]{0,4}){2,7}|[0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{1,4}){7})(/\d{1,3})?$");

        // What OCR mistakes for a digit (\u00f8 and e: the slashed zero of Consolas and other code fonts).
        // Plain numbers only take the safest ones.
        const string DigitFrom = "OoQDe\u00f8\u00d8\u03b8lIi!SsBZzgqGbT", DigitTo = "0000000011115582299667";
        const string HexFrom = "OoQ\u00f8\u00d8\u03b8lIi!SsZzGT", HexTo = "0000001111552267";
        const string PlainFrom = "Oo\u00f8\u00d8lI", PlainTo = "000011";

        static string Map(string s, string from, string to, string keep)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                int k;
                if (c >= '0' && c <= '9' || keep.IndexOf(c) >= 0) sb.Append(c);
                else if ((k = from.IndexOf(c)) >= 0) sb.Append(to[k]);
                else return null;
            }
            return sb.ToString();
        }

        static int Count(string s, Func<char, bool> f) { int n = 0; foreach (char c in s) if (f(c)) n++; return n; }

        internal static string Fix(string line)
        {
            var parts = line.Split(' ');
            for (int i = 0; i < parts.Length; i++) parts[i] = FixWord(parts[i]);
            return string.Join(" ", parts);
        }

        /// One word, with any brackets, quotes and trailing punctuation left as they are.
        internal static string FixWord(string t)
        {
            int a = 0, b = t.Length;
            while (a < b && "([{<|\"'".IndexOf(t[a]) >= 0) a++;
            while (b > a && ",;)]}>|\"'.".IndexOf(t[b - 1]) >= 0) b--;
            string core = t.Substring(a, b - a), done = FixCore(core);
            return done == null ? t : t.Substring(0, a) + done + t.Substring(b);
        }

        static string FixCore(string c)
        {
            string a = Address(c);
            if (a != null) return a;
            // A plain number, date or time (1O24, 2O26-1O-28), or the numbers in SN-2O26-1O28, bytes=3Z.
            var n = Plain(c);
            if (n != null) return n;
            var parts = Regex.Split(c, "([-=:/_])");
            bool any = false;
            for (int i = 0; i < parts.Length; i += 2)
            {
                var p = Plain(parts[i]);
                if (p != null) { parts[i] = p; any = true; }
            }
            return any ? string.Concat(parts) : null;
        }

        static string Plain(string c)
        {
            int digits = Count(c, ch => ch >= '0' && ch <= '9'), swaps = Count(c, ch => PlainFrom.IndexOf(ch) >= 0);
            return c.Length >= 3 && digits >= 2 && digits > swaps ? Map(c, PlainFrom, PlainTo, ".,:-/") : null;
        }

        /// An IP or MAC address with its look-alike letters put right, or null.
        static string Address(string c)
        {
            int digits = Count(c, ch => ch >= '0' && ch <= '9');
            if (c.Length < 3) return null;
            if (digits >= 3 && (c.Length >= 12 || c.Length > 4 && c[1] == 'x' && "0Oo".IndexOf(c[0]) >= 0))
            {
                bool x = c[1] == 'x';
                var m = Map(x ? c.Substring(2) : c, HexFrom, HexTo, "abcdefABCDEF" + (x ? "" : "-"));
                if (m != null && (x || Guid36.IsMatch(m) || m.IndexOf('-') < 0 && m.Length % 4 == 0 && Regex.IsMatch(m, "[a-fA-F]") && Count(c, ch => HexFrom.IndexOf(ch) >= 0) * 4 <= c.Length)) return x ? "0x" + m : SameCase(m);
            }

            // IPv4, also with a comma read for a dot, a /prefix or a :port. "O.O.O.O" is 0.0.0.0,
            // but "S.S.S.S" could be 5s or 8s, so it needs some digits or zeros to go on.
            if (Count(c, ch => ch == '.' || ch == ',') == 3 && Count(c, ch => ch >= '0' && ch <= '9' || "Oo\u00f8\u00d8\u03b8".IndexOf(ch) >= 0) >= 2)
            {
                var ip = Map(c.Replace(',', '.'), DigitFrom, DigitTo, ".:/");
                if (ip != null && IsIPv4(ip)) return ip;
            }
            // MAC: six pairs; a ; . , or a dot in the middle of the line read for a separator.
            const string MacSeps = ":-.;,\u2022\u00b7";
            if (c.Length == 17 && Count(c, ch => MacSeps.IndexOf(ch) >= 0) == 5)
            {
                char sep = c.IndexOf('-') >= 0 && c.IndexOf(':') < 0 ? '-' : ':';
                var sb = new StringBuilder(c);
                for (int i = 0; i < sb.Length; i++) if (MacSeps.IndexOf(sb[i]) >= 0) sb[i] = sep;
                var m = Map(sb.ToString(), HexFrom, HexTo, "abcdefABCDEF:-");
                if (m != null && Mac.IsMatch(m)) return SameCase(m);
            }
            // MAC with a separator lost ("00:1a:2b:3c4d:5e"): twelve hex digits, four or five separators of one kind.
            foreach (char sep in ":-")
            {
                if (Count(c, ch => ch == sep) < 4 || Count(c, ch => ch == sep) > 5) continue;
                var m = Map(c.Replace(sep.ToString(), ""), HexFrom, HexTo, "abcdefABCDEF");
                if (m == null || m.Length != 12) continue;
                var sb = new StringBuilder();
                for (int i = 0; i < 12; i += 2) sb.Append(i > 0 ? sep.ToString() : "").Append(m, i, 2);
                return SameCase(sb.ToString());
            }
            if (c.Length == 14 && Count(c, ch => ch == '.') == 2)
            {
                var m = Map(c, HexFrom, HexTo, "abcdefABCDEF.");
                if (m != null && MacDots.IsMatch(m)) return SameCase(m);
            }
            if (digits == 0) return null;
            // IPv6.
            if (Count(c, ch => ch == ':') >= 2)
            {
                var m = Map(c.Replace('\u2022', ':').Replace('\u00b7', ':'), HexFrom, HexTo, "abcdefABCDEF:/");
                if (m != null && IPv6.IsMatch(m) && m.IndexOf("::") == m.LastIndexOf("::")) return m;
            }
            return null;
        }

        static bool IsIPv4(string s)
        {
            var m = IPv4.Match(s);
            if (!m.Success) return false;
            for (int i = 1; i <= 4; i++) if (int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) > 255) return false;
            return true;
        }

        // A MAC address is all capitals or all small letters.
        static string SameCase(string m)
        {
            return Count(m, char.IsUpper) >= Count(m, char.IsLower) ? m.ToUpperInvariant() : m.ToLowerInvariant();
        }

        /// Lines in reading order; lines side by side (columns, tables) share a row, tab apart.
        internal static string Layout(List<OcrLine> lines)
        {
            var ls = new List<OcrLine>(lines);
            ls.Sort((a, b) => a.Box.Top.CompareTo(b.Box.Top));
            var used = new bool[ls.Count];
            var sb = new StringBuilder();
            for (int i = 0; i < ls.Count; i++)
            {
                if (used[i]) continue;
                float mid = ls[i].Box.Top + ls[i].Box.Height / 2;
                var row = new List<OcrLine>();
                for (int j = i; j < ls.Count; j++)
                    if (!used[j] && ls[j].Box.Top <= mid && ls[j].Box.Bottom >= mid) { used[j] = true; row.Add(ls[j]); }
                row.Sort((a, b) => a.Box.Left.CompareTo(b.Box.Left));
                if (sb.Length > 0) sb.Append("\r\n");
                for (int k = 0; k < row.Count; k++) sb.Append(k > 0 ? "\t" : "").Append(row[k].Text);
            }
            return sb.ToString();
        }

        internal static string PassText(OcrPass p, bool fix)
        {
            var ls = new List<OcrLine>();
            foreach (var l in p.Lines) ls.Add(new OcrLine(l.Box, fix ? Fix(l.Text) : l.Text));
            return Layout(ls);
        }

        static bool Same(RectangleF a, RectangleF b)
        {
            float v = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            return v >= 0.5f * Math.Min(a.Height, b.Height) && Math.Min(a.Right, b.Right) > Math.Max(a.Left, b.Left);
        }

        /// Line by line, the text the readings agree on most. `agree`: how many readings
        /// had exactly that line, in percent.
        internal static string Vote(List<OcrPass> passes, bool fix, out int agree)
        {
            // Shot's own reader is the better one wherever it is sure; Windows OCR's readings vote on the rest.
            // Group the lines that sit in the same place; a line that spans two groups joins them.
            var groups = new List<List<KeyValuePair<int, OcrLine>>>();
            for (int p = 0; p < passes.Count; p++)
                foreach (var l in passes[p].Lines)
                {
                    var home = new List<KeyValuePair<int, OcrLine>> { new KeyValuePair<int, OcrLine>(p, l) };
                    foreach (var g in groups.FindAll(g => g.Exists(m => Same(m.Value.Box, l.Box)))) { home.AddRange(g); groups.Remove(g); }
                    groups.Add(home);
                }
            var chosen = new List<OcrLine>();
            int matched = 0, total = 0;
            foreach (var g in groups)
            {
                // One version per reading (a reading may have split the line in two), best readings first.
                var byPass = new SortedDictionary<int, List<OcrLine>>();
                var box = g[0].Value.Box;
                foreach (var m in g)
                {
                    if (!byPass.ContainsKey(m.Key)) byPass[m.Key] = new List<OcrLine>();
                    byPass[m.Key].Add(m.Value);
                    box = RectangleF.Union(box, m.Value.Box);
                }
                var cands = new List<string>();
                string own = null;
                double sure = 0;
                foreach (var kv in byPass)
                {
                    var ls = kv.Value;
                    ls.Sort((a, b) => a.Box.Left.CompareTo(b.Box.Left));
                    var t = string.Join(" ", ls.ConvertAll(l => l.Text).ToArray());
                    if (fix) t = Fix(t);
                    if (!passes[kv.Key].Own) { cands.Add(t); continue; }
                    own = t;
                    foreach (var l in ls) sure += l.Sure * l.Text.Length / ls.Sum(x => x.Text.Length);
                }
                int seen = byPass.Count - (own == null ? 0 : 1), windows = passes.Count(x => !x.Own);
                if (own != null && sure < (seen == 0 ? AloneSure : OwnSure)) own = null;
                // Seen by just one of several readings: a speck, not text.
                if (own == null && (seen == 0 || seen == 1 && windows >= 3)) continue;
                // The version closest to all the others, then word by word what most of them say.
                // Windows OCR leaves out words it is unsure of rather than misreading them, so a
                // version with a valid address in it counts as if some more readings agreed.
                int best = 0;
                double top = -1;
                for (int i = 0; i < cands.Count; i++)
                {
                    double score = 0.25 * (cands.Count - 1) * Array.FindAll(cands[i].Split(' '), x => Address(Trim(x)) != null).Length;
                    for (int j = 0; j < cands.Count; j++) if (j != i) score += Similar(cands[i], cands[j]);
                    if (score > top + 1e-9) { top = score; best = i; }
                }
                string line = cands.Count == 0 ? "" : Words(cands, best);
                if (own != null) line = Letters(own, line);
                if (own != null) cands.Add(own);
                matched += cands.FindAll(c => c == line).Count;
                total += passes.Count;
                chosen.Add(new OcrLine(box, line));
            }
            agree = total == 0 ? 0 : matched * 100 / total;
            return Layout(chosen);
        }

        // How sure Shot's own reader must be to be believed over Windows OCR, and where Windows saw nothing.
        internal static double OwnSure = 0.75, AloneSure = 0.6;

        /// `own`, but with Windows OCR's words where they have letters the own reader does not know,
        /// or an accent it missed, and are the same otherwise; a whole line in another script is Windows's.
        static string Letters(string own, string other)
        {
            Func<char, bool> foreign = c => c > 0x24f && char.IsLetter(c);
            if (Count(other, foreign) * 3 > Count(other, char.IsLetter)) return other;
            string[] a = own.Split(' '), b = other.Split(' ');
            foreach (var pair in Align(a, b))
            {
                string x = a[pair.Key], y = b[pair.Value];
                if (y != x && (y.Any(c => c > 127 && char.IsLetter(c)) && Bare(x) == Bare(y) || Thin(x) == Thin(y) && (y.Length > 3 || x.IndexOf('1') < 0) && Word.IsMatch(Trim(y)))) a[pair.Key] = y;
            }
            return string.Join(" ", a);
        }

        // l, I and 1 can look exactly the same: in an ordinary word, Windows OCR knows
        // which it is (but t1 and x1 are names, not words).
        static readonly Regex Word = new Regex("^\\p{Lu}?(\\p{Ll}*[\u2019'])?\\p{Ll}+:?$");
        static string Thin(string s) { return s.Replace('I', 'l').Replace('1', 'l'); }

        /// The letters without their accents.
        static string Bare(string s)
        {
            return new string(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).Replace('\u00f8', 'o').Replace('\u00d8', 'O').Replace('\u0142', 'l');
        }

        /// For the preview: how sure Shot's own reader was, or without it how many readings agreed.
        internal static string Certainty(List<OcrPass> passes, int agree)
        {
            var own = passes.Find(p => p.Own && p.Lines.Count > 0);
            return own == null ? agree + "% agree" : Math.Round(100 * own.Lines.Sum(l => l.Sure * l.Text.Length) / own.Lines.Sum(l => l.Text.Length)) + "% sure";
        }

        /// Each word of cands[main], replaced by the spelling most versions have in its place.
        static string Words(List<string> cands, int main)
        {
            var w = cands[main].Split(' ');
            var votes = new List<Dictionary<string, int>>();
            foreach (var x in w) votes.Add(new Dictionary<string, int> { { x, 1 } });
            for (int c = 0; c < cands.Count; c++)
            {
                if (c == main) continue;
                var o = cands[c].Split(' ');
                foreach (var pair in Align(w, o))
                {
                    var v = votes[pair.Key];
                    int n;
                    v.TryGetValue(o[pair.Value], out n);
                    v[o[pair.Value]] = n + 1;
                }
            }
            // A valid address beats a broken one when the votes are close.
            Func<string, double> weight = x => Address(Trim(x)) != null ? 0.5 : 0;
            for (int i = 0; i < w.Length; i++)
                foreach (var kv in votes[i])
                    if (kv.Value + weight(kv.Key) > votes[i][w[i]] + weight(w[i])) w[i] = kv.Key;
            return string.Join(" ", w);
        }

        /// Pairs of words (index in a, index in b) that line up, by edit distance over words.
        static List<KeyValuePair<int, int>> Align(string[] a, string[] b)
        {
            int n = a.Length, m = b.Length;
            var d = new double[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + 1 - Similar(a[i - 1], b[j - 1]));
            var pairs = new List<KeyValuePair<int, int>>();
            for (int i = n, j = m; i > 0 && j > 0; )
            {
                if (Math.Abs(d[i, j] - (d[i - 1, j - 1] + 1 - Similar(a[i - 1], b[j - 1]))) < 1e-9)
                {
                    // Only words that look alike count as the same word read differently.
                    if (Similar(a[i - 1], b[j - 1]) >= 0.5) pairs.Add(new KeyValuePair<int, int>(i - 1, j - 1));
                    i--; j--;
                }
                else if (Math.Abs(d[i, j] - (d[i - 1, j] + 1)) < 1e-9) i--;
                else j--;
            }
            return pairs;
        }

        /// 1 for the same text, down to 0: one minus the edit distance over the length.
        internal static double Similar(string a, string b)
        {
            if (a == b) return 1;
            int n = a.Length, m = b.Length;
            var d = new int[m + 1];
            for (int j = 0; j <= m; j++) d[j] = j;
            for (int i = 1; i <= n; i++)
            {
                int diag = d[0];
                d[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int up = d[j];
                    d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), diag + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diag = up;
                }
            }
            return 1 - (double)d[m] / Math.Max(n, m);
        }
    }

    /// What OCR read, before anything is copied: fix it by hand, flip through the other
    /// readings, read harder, or take the screenshot again.
    class OcrPreview : Form
    {
        static readonly Color BG = Ui.Hex(0x111113), CARD = Ui.Hex(0x1C1C1F), TEXT = Ui.Hex(0xF2F2F7),
            MUTED = Ui.Hex(0x8E8E96), CONTROL = Ui.Hex(0x2C2C30), CONTROL_HOVER = Ui.Hex(0x3A3A40), ACCENT = Ui.Hex(0xE0182D);
        readonly Bitmap img;
        readonly float sc;
        readonly PictureBox pic;
        readonly TextBox box;
        readonly Label info;
        readonly CheckBox fixBox;
        readonly Button prev, next, harder, copy;
        readonly ToolTip tips = new ToolTip();
        readonly Font mono;
        List<OcrPass> passes = new List<OcrPass>();
        string best = "", bestRaw = "";
        int agree, agreeRaw, shown;
        bool readHarder;

        int S(float v) { return (int)Math.Round(v * sc); }

        public OcrPreview(Bitmap image)
        {
            img = image;
            sc = Native.ScaleAt(Cursor.Position);
            var mon = Screen.FromPoint(Cursor.Position).WorkingArea;
            Text = "Shot: copy text";
            Icon = App.AppIcon;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = BG;
            ForeColor = TEXT;
            Font = Ui.Font(14 * sc);
            KeyPreview = true;
            var size = new Size(Math.Min(S(820), mon.Width), Math.Min(S(600), mon.Height));
            Bounds = new Rectangle(mon.X + (mon.Width - size.Width) / 2, mon.Y + (mon.Height - size.Height) / 2, size.Width, size.Height);
            MinimumSize = new Size(S(560), S(380));

            pic = new PictureBox { Dock = DockStyle.Top, Image = img, SizeMode = PictureBoxSizeMode.Zoom, BackColor = CARD };
            pic.Height = Ui.Clamp(img.Height + S(20), S(48), S(200));
            info = new Label { Dock = DockStyle.Top, Height = S(34), ForeColor = MUTED, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(14), 0, 0, 0), Text = "Reading\u2026" };
            box = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = false, WordWrap = false, ScrollBars = ScrollBars.Both,
                BorderStyle = BorderStyle.None, BackColor = CARD, ForeColor = TEXT, Font = mono = new Font("Consolas", 16 * sc, GraphicsUnit.Pixel), ReadOnly = true
            };
            var textArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(14), S(10), S(14), S(10)), BackColor = CARD };
            textArea.Controls.Add(box);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = S(58), FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(S(10), S(10), S(10), 0) };
            copy = Btn("Copy", true, Copy);
            var retake = Btn("Retake", false, Retake);
            harder = Btn("Read harder", false, () => Run(true));
            next = Btn("\u25b6", false, () => ShowReading(shown + 1));
            prev = Btn("\u25c0", false, () => ShowReading(shown - 1));
            fixBox = new CheckBox { Text = "Fix IPs, MACs, numbers", Checked = true, AutoSize = true, ForeColor = TEXT, Margin = new Padding(S(4), S(8), S(16), 0) };
            fixBox.CheckedChanged += (s, e) => ShowReading(shown);
            bar.Controls.AddRange(new Control[] { copy, retake, harder, next, prev, fixBox });
            tips.SetToolTip(prev, "Previous reading");
            tips.SetToolTip(next, "Next reading: what each way of reading saw");
            tips.SetToolTip(harder, "Read again more ways (slower)");
            tips.SetToolTip(retake, "Take the screenshot again");
            tips.SetToolTip(copy, "Copy the text (Enter)");
            AcceptButton = copy;

            // Docked last is laid out first.
            Controls.Add(textArea);
            Controls.Add(bar);
            Controls.Add(info);
            Controls.Add(pic);
            foreach (Control c in bar.Controls) c.Enabled = false;
        }

        Button Btn(string text, bool accent, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = accent ? ACCENT : CONTROL, ForeColor = TEXT, Height = S(36), Padding = new Padding(S(8), 0, S(8), 0), Margin = new Padding(S(4), 0, S(4), 0), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = accent ? Ui.Hex(0xF0283D) : CONTROL_HOVER;
            b.Click += (s, e) => click();
            return b;
        }

        protected override void OnHandleCreated(EventArgs e) { Native.Dark(Handle, false); base.OnHandleCreated(e); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); BeginInvoke((Action)(() => Run(false))); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
            base.OnKeyDown(e);
        }

        void Run(bool more)
        {
            foreach (Control c in copy.Parent.Controls) c.Enabled = false;
            box.ReadOnly = true;
            info.Text = more ? "Reading harder\u2026" : "Reading\u2026";
            Cursor = Cursors.WaitCursor;
            Update();
            try
            {
                passes = Reader.Read(img, more, App.Ocr, App.OcrMax);
                best = Reader.Vote(passes, true, out agree);
                bestRaw = Reader.Vote(passes, false, out agreeRaw);
                readHarder |= more;
            }
            catch (Exception ex) { passes = new List<OcrPass>(); best = bestRaw = ""; info.Text = "Text recognition failed: " + ex.GetBaseException().Message; }
            Cursor = Cursors.Default;
            foreach (Control c in copy.Parent.Controls) c.Enabled = true;
            box.ReadOnly = false;
            if (passes.Count > 0) ShowReading(0);
            box.Focus();
        }

        /// 0: the best reading; 1..n: what each way of reading saw.
        void ShowReading(int k)
        {
            if (passes.Count == 0) return;
            shown = Ui.Clamp(k, 0, passes.Count);
            bool fix = fixBox.Checked;
            string top = fix ? best : bestRaw, t = shown == 0 ? top : Reader.PassText(passes[shown - 1], fix);
            box.Text = t;
            box.Select(0, 0);
            if (t.Trim().Length == 0) info.Text = "No text found. Try Read harder, or Retake with a larger area.";
            else if (shown == 0) info.Text = "Best of " + passes.Count + " readings  \u00b7  " + Reader.Certainty(passes, fix ? agree : agreeRaw) + "  \u00b7  edit anything, then Copy";
            else info.Text = "Reading " + shown + " of " + passes.Count + ": " + passes[shown - 1].Name + (t == top ? "  \u00b7  same as the best" : "");
            prev.Enabled = shown > 0;
            next.Enabled = shown < passes.Count;
            harder.Enabled = !readHarder;
            copy.Enabled = t.Trim().Length > 0;
        }

        void Copy()
        {
            string t = box.Text.TrimEnd();
            if (t.Length == 0) return;
            try
            {
                App.ToClipboard(t);
                int lines = t.Split('\n').Length;
                App.ShowToast("Copied text (" + lines + " line" + (lines == 1 ? ")" : "s)"), 2);
                Close();
            }
            catch (Exception e) { App.ShowToast("Copy failed: " + e.Message, 4); }
        }

        void Retake()
        {
            Close();
            App.CaptureSoon();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            pic.Image = null;
            img.Dispose();
            tips.Dispose();
            base.OnFormClosed(e);
        }

        // The text box does not free a font it was given; it goes once the box itself has.
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) mono.Dispose();
        }
    }

    // ----- updates -------------------------------------------------------------------------------

    /// Updates from the GitHub releases, checked before anything is replaced. Every release
    /// carries SHA256SUMS.txt and SHA256SUMS.txt.sig, an RSA signature that the release workflow
    /// makes with a key nobody else holds. An update is used only when:
    ///  1. the release is newer than this copy (never a downgrade),
    ///  2. the signature verifies against the public key built into Shot (Modulus below),
    ///  3. the zip's SHA-256 is the one in that signed list,
    ///  4. every file in it unpacks inside one Shot\ folder, and
    ///  5. the new copy, unpacked in data\update-new, passes its own self-check and says it is
    ///     the version the release says.
    /// Only then are this copy's files moved into data\update-old (a way back) and the new ones
    /// moved in; any failure puts the old ones back. data\ itself (settings) is never replaced.
    /// Shot goes online only when asked to check.
    static class Updater
    {
        public const string LatestApi = "https://api.github.com/repos/boode-hub/Shot/releases/latest";
        public const string Page = "https://github.com/boode-hub/Shot/releases/latest";
        const string Sums = "SHA256SUMS.txt", Sig = "SHA256SUMS.txt.sig";
        /// The public half of the release key: RSA-3072, exponent 65537. The release workflow
        /// checks that its secret key matches this before it signs.
        internal const string Modulus = "CB030AF21E96D3BF6BFF842B76133CF1CDA8E48CB7C2233F6E169EA5D23256A57235851BFD8B191C0D55B358ADC4DACB8D3D894627A920824C0F3A6A0CE1B89F25AF025714E4D8924F864BAE34C3F44641B2673976C7C35306866FBD090C51DC947A93093D2C6140EF3F500FD1312D49897F871AF3BFC4413A12F145E1661B03C7189AAFBCE9A58720656E6F4AAB226B62D47AEDCB682FD53873889F0C25493638914C077658E0348715550CD33A6988D9B1FE9CED9E742447D41EF554C46EACC3C0302F9895ACF74C25C88339D2E31096CA1D553DC252652223A76D6D3B02DA3A67F7D53C2C7B17A01B3B053D5551A17A9F375255B119EA771C02285533A3006C76E35C36D11AB48C8A0D4FD35E7E4EA98D7D8E921B548C40AC3722420DEF17DF267D1489EED91E6C52A9B9905AEAB61D81C8FCB6B6862EA78D865F689DB28CD63A9D6D621990D937650CCF67FDD4BF7B81106E24E4EFF083889556CF0C2C4C806A96FD40A2BC53A1DE19554183D7DACCF2F03FCA8F11628E433E512CF73E31";
        const int MaxSmall = 1 << 20, MaxZip = 50 << 20;
        /// Held while files are swapped; Shot quitting takes it too, so it never quits halfway.
        internal static readonly object Swapping = new object();
        internal static bool Stopped;
        const long MaxUnpacked = 100L << 20;

        internal class Release
        {
            public Version Version;
            public string Page;
            public readonly Dictionary<string, KeyValuePair<string, long>> Assets = new Dictionary<string, KeyValuePair<string, long>>();
            public string ZipName { get { return "Shot-" + Version + ".zip"; } }
        }

        /// major.minor.patch, with or without a v; anything else (2.7, 2.7.0-beta) is not a version.
        internal static Version Parse(string s)
        {
            var m = Regex.Match(s ?? "", @"^\s*[vV]?(\d{1,9})\.(\d{1,9})\.(\d{1,9})\s*$");
            return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
        }

        internal static Version Current { get { return Parse(App.Version); } }

        static HttpWebRequest Request(string url)
        {
            // Windows PowerShell 5.1 does not offer TLS 1.2 to servers by itself.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Shot/" + App.Version + " (+" + Page + ")";
            r.Accept = "application/vnd.github+json, application/octet-stream";
            r.Timeout = 20000;
            r.ReadWriteTimeout = 60000;
            if (r.Proxy != null) r.Proxy.Credentials = CredentialCache.DefaultCredentials;
            return r;
        }

        /// The whole answer, or an error: more than `limit` bytes is refused, not cut short.
        internal static byte[] Get(string url, int limit)
        {
            try
            {
                using (var resp = Request(url).GetResponse())
                using (var s = resp.GetResponseStream())
                using (var mem = new MemoryStream())
                {
                    var buf = new byte[64 * 1024];
                    for (int n; (n = s.Read(buf, 0, buf.Length)) > 0; )
                    {
                        mem.Write(buf, 0, n);
                        if (mem.Length > limit) throw new IOException("the download is larger than expected");
                    }
                    return mem.ToArray();
                }
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                int code = r == null ? 0 : (int)r.StatusCode;
                if (code == 403 || code == 429) throw new IOException("GitHub is limiting update checks from this network; try again in an hour.");
                if (code == 404) throw new IOException("no release was found on GitHub.");
                if (code != 0) throw new IOException("GitHub answered with an error (" + code + ").");
                throw new IOException("Shot could not reach GitHub. Check the internet connection and try again.");
            }
        }

        /// GitHub's latest release. SHOT_UPDATE_URL points elsewhere, for testing; whatever it
        /// serves must still carry Shot's signature to be installed.
        internal static Release Latest()
        {
            string url = Environment.GetEnvironmentVariable("SHOT_UPDATE_URL") ?? LatestApi;
            return ParseRelease(Encoding.UTF8.GetString(Get(url, MaxSmall)));
        }

        internal static Release ParseRelease(string json)
        {
            Dictionary<string, object> v;
            try { v = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json); }
            catch { throw new IOException("GitHub sent something unexpected."); }
            object o;
            if (v.TryGetValue("draft", out o) && true.Equals(o) || v.TryGetValue("prerelease", out o) && true.Equals(o))
                throw new IOException("the latest release is not a final release.");
            string tag = v.TryGetValue("tag_name", out o) ? o as string : null;
            var r = new Release { Version = Parse(tag), Page = v.TryGetValue("html_url", out o) && o is string ? (string)o : Page };
            if (r.Version == null) throw new IOException("\u201c" + tag + "\u201d is not a version.");
            if (v.TryGetValue("assets", out o) && o is System.Collections.ArrayList)
                foreach (var a in (System.Collections.ArrayList)o)
                {
                    var d = a as Dictionary<string, object>;
                    object name, link, size;
                    if (d != null && d.TryGetValue("name", out name) && d.TryGetValue("browser_download_url", out link) && name is string && link is string)
                        r.Assets[(string)name] = new KeyValuePair<string, long>((string)link, d.TryGetValue("size", out size) ? Convert.ToInt64(size, CultureInfo.InvariantCulture) : 0);
                }
            return r;
        }

        static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
            return b;
        }

        /// Checks the signature over the checksum list, then returns the SHA-256 it lists for `name`.
        internal static byte[] SignedHash(byte[] sums, byte[] sig, string name, string modulus)
        {
            using (var rsa = new RSACng())
            {
                rsa.ImportParameters(new RSAParameters { Modulus = Hex(modulus), Exponent = new byte[] { 1, 0, 1 } });
                bool ok;
                try { ok = rsa.VerifyData(sums, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
                catch (CryptographicException) { ok = false; }
                if (!ok) throw new IOException("the release is not signed with Shot's key.");
            }
            foreach (var raw in Encoding.UTF8.GetString(sums).Split('\n'))
            {
                // sha256sum writes "hash  name", or "hash *name" in binary mode.
                var line = raw.TrimEnd('\r', ' ');
                int sp = line.IndexOf(' ');
                if (sp != 64 || line.Substring(sp).TrimStart(' ', '*') != name) continue;
                if (!Regex.IsMatch(line.Substring(0, 64), "^[0-9a-fA-F]{64}$")) throw new IOException("the checksum for " + name + " is malformed.");
                return Hex(line.Substring(0, 64));
            }
            throw new IOException(name + " is not in the signed checksum list.");
        }

        /// Downloads and checks an update: the small signed list first, so a release that is not
        /// Shot's is refused before the zip is downloaded.
        internal static byte[] Download(Release r, string modulus)
        {
            Func<string, KeyValuePair<string, long>> need = n =>
            {
                KeyValuePair<string, long> a;
                if (!r.Assets.TryGetValue(n, out a)) throw new IOException("the release has no " + n + ".");
                return a;
            };
            var zip = need(r.ZipName);
            if (zip.Value > MaxZip) throw new IOException("the download is implausibly large.");
            byte[] want = SignedHash(Get(need(Sums).Key, MaxSmall), Get(need(Sig).Key, MaxSmall), r.ZipName, modulus);
            byte[] bytes = Get(zip.Key, MaxZip);
            using (var sha = SHA256.Create())
                if (!sha.ComputeHash(bytes).SequenceEqual(want)) throw new IOException("the download is damaged (its checksum does not match).");
            return bytes;
        }

        /// Unpacks the release zip into `to`: every file inside its one Shot\ folder, no way out of it.
        internal static void Unpack(byte[] zip, string to)
        {
            string root = Path.GetFullPath(to).TrimEnd('\\') + "\\";
            long total = 0;
            using (var a = new System.IO.Compression.ZipArchive(new MemoryStream(zip), System.IO.Compression.ZipArchiveMode.Read))
                foreach (var e in a.Entries)
                {
                    string n = e.FullName.Replace('\\', '/');
                    if (n.EndsWith("/")) continue;
                    if (!n.StartsWith("Shot/")) throw new IOException("the zip holds files outside its Shot folder.");
                    var parts = n.Substring(5).Split('/');
                    if (parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                        throw new IOException("the zip holds an unsafe file name (" + n + ").");
                    string path = Path.GetFullPath(Path.Combine(to, string.Join("\\", parts)));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("the zip holds an unsafe file name (" + n + ").");
                    if ((total += e.Length) > MaxUnpacked) throw new IOException("the zip unpacks implausibly large.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var s = e.Open())
                    using (var f = File.Create(path)) s.CopyTo(f);
                }
            foreach (var must in new[] { "Shot.ps1", "Shot.cs", "Shot.vbs" })
                if (!File.Exists(Path.Combine(to, must))) throw new IOException("the zip holds no " + must + ".");
        }

        /// The unpacked copy must say it is `want`, and pass its own self-check.
        static void SelfTest(string dir, Version want)
        {
            var m = Regex.Match(File.ReadAllText(Path.Combine(dir, "Shot.cs")), "public const string Version = \"([0-9.]+)\";");
            if (!m.Success || !want.Equals(Parse(m.Groups[1].Value))) throw new IOException("the new copy says it is a different version.");
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(dir, "Shot.ps1") + "\" -Test")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir
            };
            using (var p = Process.Start(psi))
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                // Generous: Windows may scan new scripts for a while before they run.
                if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } throw new IOException("its self-check did not finish within 3 minutes."); }
                string o = output.Result, err = errors.Result;
                if (p.ExitCode == 0 && o.Split('\n').Any(l => l.Trim() == "ok")) return;
                string why = (err + "\n" + o).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                throw new IOException("its self-check failed (" + (why ?? "exit code " + p.ExitCode) + ").");
            }
        }

        /// Moves this copy's files aside into `old` and the new ones from `fresh` into `root`.
        /// Anything that fails on the way puts everything back as it was.
        internal static void Swap(string root, string fresh, string old)
        {
            if (Directory.Exists(old)) Directory.Delete(old, true);
            Directory.CreateDirectory(old);
            var names = Directory.EnumerateFileSystemEntries(fresh).Select(Path.GetFileName)
                .Where(n => !n.Equals("data", StringComparison.OrdinalIgnoreCase)).ToList();
            var aside = new List<string>();
            var placed = new List<string>();
            Action<string, string> move = (a, b) => { if (Directory.Exists(a)) Directory.Move(a, b); else File.Move(a, b); };
            Func<string, bool> exists = p => File.Exists(p) || Directory.Exists(p);
            try
            {
                foreach (var n in names) if (exists(Path.Combine(root, n))) { move(Path.Combine(root, n), Path.Combine(old, n)); aside.Add(n); }
                foreach (var n in names) { move(Path.Combine(fresh, n), Path.Combine(root, n)); placed.Add(n); }
            }
            catch (Exception e)
            {
                foreach (var n in placed) try { move(Path.Combine(root, n), Path.Combine(fresh, n)); } catch { }
                foreach (var n in aside) try { move(Path.Combine(old, n), Path.Combine(root, n)); } catch { }
                throw new IOException("Shot cannot replace its files in " + root + " (" + e.Message + "). Download the new version from the release page instead.");
            }
        }

        /// The whole update into the copy at `root`: download, check, unpack, self-check, swap.
        /// `step` hears what is happening.
        internal static void Install(string root, Release r, Action<string> step)
        {
            string data = Path.Combine(root, "data"), fresh = Path.Combine(data, "update-new"), old = Path.Combine(data, "update-old");
            step("Downloading Shot " + r.Version + "\u2026");
            byte[] zip = Download(r, Modulus);
            try
            {
                if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
                Unpack(zip, fresh);
                step("Checking Shot " + r.Version + "\u2026");
                SelfTest(fresh, r.Version);
                step("Installing Shot " + r.Version + "\u2026");
                lock (Swapping)
                {
                    if (Stopped) throw new IOException("Shot was quitting; nothing was changed.");
                    Swap(root, fresh, old);
                }
            }
            finally { try { if (Directory.Exists(fresh)) Directory.Delete(fresh, true); } catch { } }
        }

        /// After an update has started properly, the way back is no longer needed.
        internal static bool CleanUp(string root)
        {
            bool updated = false;
            foreach (var n in new[] { "update-old", "update-new" })
            {
                string d = Path.Combine(root, "data", n);
                if (!Directory.Exists(d)) continue;
                updated |= n == "update-old";
                try { Directory.Delete(d, true); } catch { }
            }
            return updated;
        }
    }
    // ----- the app: tray, shortcut, captures, outputs ---------------------------------------------

    public static class App
    {
        public const string Version = "2.9.0";
        const string Fallback = "Ctrl+PrintScreen";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// Reads pictures with Windows OCR, each as one word per row (see Reader.Parse). Set by
        /// Shot.ps1 when Windows OCR is there, with the largest picture it takes.
        public static Func<Bitmap[], string[]> Ocr;
        public static int OcrMax;
        /// Reader.dat: what Shot's own reader has learned (see LetterNet).
        public static string ReaderFile;

        internal static Config Cfg = new Config();
        internal static Icon AppIcon;
        internal static readonly List<Pin> Pins = new List<Pin>();
        internal static string ActiveHotkey, HotkeyError;
        internal static bool Recording;
        static string root, cfgPath, pausedHotkey;
        static Host host;
        static NotifyIcon tray;
        static ToolStripMenuItem captureItem;
        static Overlay overlay;
        static Toast toast;
        static SettingsForm settings;
        static Spotlight spotlight;
        static readonly CtrlTaps taps = new CtrlTaps();

        public static void Run(string rootDir, bool captureNow, bool openSettings)
        {
            // Physical pixels everywhere, on every monitor.
            if (Native.SetThreadDpiAwarenessContext(new IntPtr(-4)) == IntPtr.Zero) Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); } catch { }
            Application.ThreadException += (s, e) => { Log(e.Exception); try { ShowToast("Something went wrong: " + e.Exception.Message, 5); } catch { } };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);

            root = rootDir;
            cfgPath = Path.Combine(root, "data", "settings.txt");
            bool first;
            try { Cfg = Config.Load(cfgPath, out first); } catch { first = true; }
            using (var b = Ui.Logo(32)) AppIcon = Icon.FromHandle(b.GetHicon());
            host = new Host();
            if (host.Handle == IntPtr.Zero) throw new InvalidOperationException("no window handle");

            // A second launch of Shot asks this one to show Settings.
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Shot.OpenSettings");
            var listener = new Thread(() => { while (ev.WaitOne()) OnUi(OpenSettings); });
            listener.IsBackground = true;
            listener.Start();
            // Remove Shot.vbs asks it to quit.
            var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Shot.Quit");
            var quitter = new Thread(() => { while (quit.WaitOne()) OnUi(Quit); });
            quitter.IsBackground = true;
            quitter.Start();

            string wanted = Cfg.Hotkey;
            HotkeyError = Register(wanted);
            bool fallback = HotkeyError != null && Register(Fallback) == null;
            BuildTray();
            bool updated = Updater.CleanUp(root);
            if (updated && !openSettings) ShowToast("Shot is updated to " + Version + ".", 4);
            else if (first || openSettings) OpenSettings();
            else if (ActiveHotkey == null) ShowToast("No capture shortcut works. Open Settings from the tray icon.", 5);
            else if (fallback) ShowToast(Shortcut.Pretty(wanted) + " is used by another app, so Shot uses " + Shortcut.Pretty(ActiveHotkey) + ". Change it in Settings.", 5);
            else if (!captureNow) ShowToast("Shot is running. Press " + Shortcut.Pretty(ActiveHotkey) + " to capture.", 2.5f);
            if (captureNow) host.BeginInvoke((Action)StartCapture);
            WatchCtrl();

            Application.Run();
            tray.Visible = false;
            tray.Dispose();
        }

        /// Work from another thread, run on the UI thread; nothing at all if Shot is already gone.
        static void OnUi(Action a)
        {
            var h = host;
            try { if (h != null && h.IsHandleCreated && !h.IsDisposed) h.BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        // ----- updates (see Updater) -------------------------------------------------------

        /// What an update is doing right now, for Settings; null when nothing is.
        internal static string UpdateNote;
        static bool updating;

        static void Note(string s) { UpdateNote = s; if (settings != null) settings.Invalidate(); }

        /// An owner that keeps a dialog in front of everything, pins included (they stay on top).
        static Form Front() { return new Form { TopMost = true, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1) }; }

        /// A message box in front of everything (Shot usually has no window of its own open).
        static DialogResult Ask(string text, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            using (var front = Front())
                return MessageBox.Show(settings != null && settings.Visible ? (IWin32Window)settings : front, text, "Shot", buttons, icon);
        }

        internal static void CheckForUpdates()
        {
            if (updating) return;
            updating = true;
            Note("Checking for updates\u2026");
            var t = new Thread(() =>
            {
                Updater.Release r = null;
                string error = null;
                try { r = Updater.Latest(); }
                catch (Exception e) { error = e.Message; }
                OnUi(() => Offer(r, error));
            });
            t.IsBackground = true;
            t.Start();
        }

        static void Offer(Updater.Release r, string error)
        {
            Note(null);
            bool installing = false;
            try
            {
                if (error != null) { Ask("Shot could not check for updates: " + error, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (r.Version.CompareTo(Updater.Current) <= 0) { ShowToast("Shot " + Version + " is up to date.", 3); return; }
                if (Ask("Shot " + r.Version + " is available (you have " + Version + ").\n\nUpdate now? Shot first checks that the download is signed with its own key "
                    + "and passes its self-check; only then are the files replaced. Your settings stay.\n\nWhat is new: " + r.Page,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                Note("Downloading Shot " + r.Version + "\u2026");
                var t = new Thread(() =>
                {
                    string failed = null;
                    try { Updater.Install(root, r, s => OnUi(() => Note(s))); }
                    catch (Exception e) { failed = e.Message; Log(e); }
                    OnUi(() => Installed(r, failed));
                });
                t.IsBackground = true;
                t.Start();
                installing = true;
            }
            finally { if (!installing) updating = false; }
        }

        static void Installed(Updater.Release r, string failed)
        {
            Note(null);
            updating = false;
            if (failed != null) { Ask("Shot could not update to " + r.Version + ": " + failed + "\n\nNothing was changed.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (Ask("Shot " + r.Version + " is installed. Restart Shot now?", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
            {
                ShowToast("Shot " + r.Version + " starts the next time Shot does.", 4);
                return;
            }
            // The new copy waits for this one to have quit, then starts.
            try { Process.Start("wscript.exe", "//nologo \"" + LauncherPath + "\" -After " + Process.GetCurrentProcess().Id); }
            catch (Exception e) { ShowToast("Restart Shot yourself: " + e.Message, 5); return; }
            Quit();
        }

        internal static void Quit()
        {
            // An update swapping files finishes first, and none starts after this.
            lock (Updater.Swapping) Updater.Stopped = true;
            // Every window closes with it, the spotlight and pins included.
            foreach (Form f in new List<Form>(Application.OpenForms.Cast<Form>())) f.Close();
            Application.Exit();
        }

        static void Log(Exception e)
        {
            if (e == null || root == null) return;
            try
            {
                string log = Path.Combine(root, "data", "error.log");
                if (File.Exists(log) && new FileInfo(log).Length > 256 * 1024) { File.Copy(log, Path.Combine(root, "data", "error.old.log"), true); File.Delete(log); }
                File.AppendAllText(log, DateTime.Now.ToString("s") + " " + e + "\r\n\r\n");
            }
            catch { }
        }

        internal static void SaveConfig()
        {
            try { Cfg.Save(cfgPath); }
            catch (Exception e) { ShowToast("Settings could not be saved: " + e.Message, 5); }
        }

        // ----- tray ----------------------------------------------------------------------

        static void BuildTray()
        {
            var m = new ContextMenuStrip();
            captureItem = new ToolStripMenuItem("Capture", null, (s, e) => StartCapture());
            m.Items.Add(captureItem);
            m.Items.Add("Settings\u2026", null, (s, e) => OpenSettings());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Open screenshots folder", null, (s, e) => OpenFolder());
            m.Items.Add("Close all pins", null, (s, e) => CloseAllPins());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Check for updates\u2026", null, (s, e) => CheckForUpdates());
            m.Items.Add("Quit Shot", null, (s, e) => Quit());
            tray = new NotifyIcon { Icon = AppIcon, ContextMenuStrip = m };
            // Windows remembers tray icons by program and icon number. Every PowerShell tray app
            // (Sharingan Monitor too) is powershell.exe with icon 1, so give Shot a number of its own:
            // then "show or hide in the taskbar" is Shot's own setting.
            var id = typeof(NotifyIcon).GetField("id", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (id != null) id.SetValue(tray, 0x5307);
            tray.Visible = true;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) StartCapture(); };
            UpdateTray();
        }

        static void UpdateTray()
        {
            if (tray == null) return;
            string k = ActiveHotkey == null ? null : Shortcut.Pretty(ActiveHotkey);
            captureItem.ShortcutKeyDisplayString = k ?? "";
            string tip = k == null ? "Shot: click to capture" : "Shot: press " + k + " to capture";
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        // ----- capture shortcut ------------------------------------------------------------

        /// Switch the global shortcut to `name`; null if that worked, else why not.
        /// On failure the previous one stays.
        static string Register(string name)
        {
            uint mods, vk;
            if (!Shortcut.Parse(name, out mods, out vk)) return Shortcut.Pretty(name) + " can't be used as a shortcut.";
            if (name == ActiveHotkey) return null;
            Native.UnregisterHotKey(host.Handle, 1);
            if (Native.RegisterHotKey(host.Handle, 1, mods | 0x4000, vk)) { ActiveHotkey = name; UpdateTray(); return null; }
            if (ActiveHotkey != null && Shortcut.Parse(ActiveHotkey, out mods, out vk)) Native.RegisterHotKey(host.Handle, 1, mods | 0x4000, vk);
            return Shortcut.Pretty(name) + " is used by another app. Try another shortcut.";
        }

        internal static string ShownHotkey { get { return ActiveHotkey ?? Cfg.Hotkey; } }
        internal static string HotkeyNote
        {
            get { return HotkeyError ?? (ActiveHotkey == null ? "No capture shortcut is set." : "Press it anywhere to take a screenshot."); }
        }

        internal static void StartRecording()
        {
            // Free the current shortcut so pressing it reaches the Settings window.
            pausedHotkey = ActiveHotkey;
            Native.UnregisterHotKey(host.Handle, 1);
            ActiveHotkey = null;
            Recording = true;
            HotkeyError = null;
        }

        /// End recording with the new shortcut, or keep the old one when `name` is null.
        internal static void FinishRecording(string name, string why)
        {
            if (!Recording) return;
            Recording = false;
            string old = pausedHotkey;
            pausedHotkey = null;
            string err = name == null ? why : Register(name);
            if (name != null && err == null) { HotkeyError = null; Cfg.Hotkey = name; SaveConfig(); }
            else
            {
                string back = old == null ? null : Register(old);
                HotkeyError = err ?? back;
            }
            UpdateTray();
        }

        // ----- start at login --------------------------------------------------------------

        internal static string LauncherPath { get { return Path.Combine(root, "Shot.vbs"); } }
        static string StartCommand { get { return "wscript.exe //nologo \"" + LauncherPath + "\""; } }

        internal static bool AutostartOn()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var v = k == null ? null : k.GetValue("Shot") as string;
                return v != null && v.Equals(StartCommand, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// The per-user Run key: no admin rights, and this copy runs where it is.
        internal static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("Shot", StartCommand);
                    else if (AutostartOn()) k.DeleteValue("Shot", false);
                }
            }
            catch (Exception e) { ShowToast("Start-up setting failed: " + e.Message, 5); }
        }

        // ----- windows -----------------------------------------------------------------------

        internal static void OpenSettings()
        {
            if (settings == null)
            {
                settings = new SettingsForm();
                settings.Show();
            }
            if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
            // A background app may not take the focus; topmost for a moment still brings it to the front.
            settings.TopMost = true;
            settings.TopMost = false;
            settings.Activate();
        }

        internal static void SettingsClosed() { settings = null; }

        internal static void ShowToast(string text, float secs)
        {
            if (toast != null) toast.Close();
            toast = new Toast(text, secs);
            var t = toast;
            t.FormClosed += (s, e) => { if (toast == t) toast = null; };
            t.Show();
            t.Update();
        }

        internal static void CloseAllPins() { foreach (var p in Pins.ToArray()) p.Close(); }

        // ----- spotlight -------------------------------------------------------------------

        /// Raw input: Windows copies every key and click to the Host window, even when another
        /// app has the focus. Shot only looks; nothing is held back from other apps.
        static void WatchCtrl()
        {
            Listen(6, true);
            // Locking the PC can drop what Shot listens to; ask again on unlock.
            Microsoft.Win32.SystemEvents.SessionSwitch += (s, e) =>
            {
                if (e.Reason != Microsoft.Win32.SessionSwitchReason.SessionUnlock) return;
                taps.Spoil();
                Listen(6, true);
                mouseOn = mouseOn && Listen(2, true);
            };
            mouseOff = new System.Windows.Forms.Timer { Interval = SystemInformation.DoubleClickTime + 200 };
            mouseOff.Tick += (s, e) => { mouseOff.Stop(); if (mouseOn) mouseOn = !Listen(2, false); };
        }

        static System.Windows.Forms.Timer mouseOff;
        static bool mouseOn;

        // Usage 6 is the keyboard, 2 the mouse. Removing one needs no window.
        static bool Listen(ushort usage, bool on)
        {
            var d = new[] { new Native.RAWINPUTDEVICE { Page = 1, Usage = usage, Flags = on ? 0x100u : 0x1u, Target = on ? host.Handle : IntPtr.Zero } };
            return Native.RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
        }

        internal static void OnRawKey(int vk, bool down)
        {
            // A click only matters between the taps (Ctrl+click is not one), so Shot hears the
            // mouse from a Ctrl press until the double-click time after it, and not otherwise.
            if (vk == 0x11 || vk == 0xA2 || vk == 0xA3)
            {
                if (!mouseOn) mouseOn = Listen(2, true);
                mouseOff.Stop();
                if (!down) mouseOff.Start();
            }
            if (taps.Key(vk, down, (uint)Environment.TickCount, (uint)SystemInformation.DoubleClickTime)) ToggleSpotlight();
            else if (down && vk == 0x1B && spotlight != null) ToggleSpotlight();
        }

        // Any button or wheel: Ctrl+click and Ctrl+wheel are not taps.
        internal static void OnRawClick() { taps.Spoil(); }

        internal static void ToggleSpotlight()
        {
            bool wasOn = spotlight != null;
            // Never two: any spotlight still on screen goes, even one that lost track of itself.
            foreach (var f in new List<Form>(Application.OpenForms.Cast<Form>())) if (f is Spotlight) f.Close();
            spotlight = null;
            if (!wasOn && overlay == null) { spotlight = new Spotlight(); spotlight.Show(); }
        }

        internal static void StartCapture() { Capture(null, false); }

        /// The pin being marked up again, or null for an ordinary capture.
        static Pin editing;

        /// A pin goes back into the editor: the screen as it is, with the pin's picture at its own
        /// size where the pin is, already selected, and the whole toolbar. Finishing puts the
        /// marked-up picture back in the pin (Copy and Save also copy or save it); Esc leaves it be.
        /// `crop`: start with Move / resize, so the selection's edges can be dragged in to cut the pin down.
        internal static void EditPin(Pin pin, bool crop) { if (pin.Visible && pin.WindowState == FormWindowState.Normal) Capture(pin, crop); }

        static void Capture(Pin edit, bool crop)
        {
            if (overlay != null || host == null) return;
            if (toast != null) toast.Close();
            // Pins and the spotlight must not end up in the screenshot; give the compositor a moment.
            // Pins stay in the picture when Settings says so; then a click in the editor can pick one.
            bool keepPins = Cfg.PinsInShots;
            // A moment for the screen to catch up: pins hidden, or redrawn without their buttons.
            bool hide = Pins.Count > 0 || spotlight != null;
            if (spotlight != null) ToggleSpotlight();
            foreach (var p in Pins) { if (keepPins && p != edit) p.Unhover(); else p.Visible = false; }
            if (hide) Thread.Sleep(80);
            Bitmap shot = null;
            var v = SystemInformation.VirtualScreen;
            try
            {
                shot = new Bitmap(v.Width, v.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(v.Location, Point.Empty, v.Size);
            }
            catch (Exception e)
            {
                if (shot != null) shot.Dispose();
                foreach (var p in Pins) p.Visible = true;
                ShowToast("Capture failed: " + e.Message, 4);
                return;
            }
            var wins = WindowRects(v.Location, keepPins ? Pins.FindAll(p => p != edit).ConvertAll(p => p.Handle) : new List<IntPtr>());
            foreach (var p in Pins) if (p != edit) p.Visible = true;
            var sel = Rectangle.Empty;
            if (edit != null)
            {
                // The pin's own picture, full size, where the pin is (moved in if it would hang off the screen).
                var img = edit.Img;
                int x = Ui.Clamp(edit.Left - v.X, 0, Math.Max(0, v.Width - img.Width)), y = Ui.Clamp(edit.Top - v.Y, 0, Math.Max(0, v.Height - img.Height));
                using (var g = Graphics.FromImage(shot)) g.DrawImage(img, new Rectangle(x, y, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                sel = Rectangle.Intersect(new Rectangle(x, y, img.Width, img.Height), new Rectangle(0, 0, v.Width, v.Height));
            }
            var mons = new List<Rectangle>();
            var scales = new List<float>();
            foreach (var s in Screen.AllScreens)
            {
                var b = s.Bounds;
                mons.Add(new Rectangle(b.X - v.X, b.Y - v.Y, b.Width, b.Height));
                scales.Add(Native.ScaleAt(new Point(b.X + b.Width / 2, b.Y + b.Height / 2)));
            }
            try { overlay = new Overlay(shot, v, wins, mons, scales, Cfg, Ocr != null); }
            catch (Exception e)
            {
                // Not enough memory for a screen this size, say: the pin comes back, nothing is kept.
                shot.Dispose();
                if (edit != null) edit.Visible = true;
                ShowToast("Capture failed: " + e.Message, 4);
                return;
            }
            editing = edit;
            if (edit != null)
            {
                overlay.Sel = sel;
                overlay.HasSel = true;
                // To mark it up, a drawing tool, not Move: a drag on the picture marks it rather than moving
                // the selection off it. To crop it, Move / resize: every edge of the selection can be dragged.
                overlay.Tool = crop ? Tool.Select : Tool.Rect;
            }
            overlay.Show();
            overlay.Activate();
            Native.SetForegroundWindow(overlay.Handle);
        }

        /// Visible top-level windows of other apps, topmost first, in capture coordinates.
        static List<Rectangle> WindowRects(Point origin, List<IntPtr> pins)
        {
            var list = new List<Rectangle>();
            uint me = (uint)Process.GetCurrentProcess().Id;
            Native.EnumProc cb = (h, l) =>
            {
                int cloaked;
                uint pid;
                Native.RECT r;
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == me && !pins.Contains(h)) return true;
                if (Native.DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
                var rc = Rectangle.FromLTRB(r.L - origin.X, r.T - origin.Y, r.R - origin.X, r.B - origin.Y);
                if (rc.Width > 8 && rc.Height > 8) list.Add(rc);
                return true;
            };
            Native.EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return list;
        }

        internal static void OverlayClosed(Overlay o)
        {
            if (overlay != o) return;
            overlay = null;
            // Closed some other way while a pin was in it: the pin comes back as it was.
            if (editing != null) { if (!editing.IsDisposed) editing.Visible = true; editing = null; }
        }

        /// What to do with a finished capture.
        internal static void Run(Overlay o, Cmd cmd)
        {
            if (cmd == Cmd.None || overlay != o) return;
            Bitmap img = cmd == Cmd.Cancel ? null : o.Export();
            var t = o.Target();
            var at = new Point(o.Left + t.X, o.Top + t.Y);
            if (o.StyleColor != Cfg.Color || o.StyleMarker != Cfg.Marker || o.StyleSize != Cfg.Size)
            {
                Cfg.Color = o.StyleColor;
                Cfg.Marker = o.StyleMarker;
                Cfg.Size = o.StyleSize;
                SaveConfig();
            }
            var edit = editing;
            editing = null;
            // The pin was closed meanwhile (Close all pins): this is an ordinary capture now.
            if (edit != null && edit.IsDisposed) edit = null;
            overlay = null;
            o.Close();
            if (edit != null)
            {
                // The pin takes the marked-up picture (or keeps its own, on Esc), where the selection was.
                if (img != null) { edit.SetImage(new Bitmap(img)); edit.Location = at; }
                edit.Visible = true;
                edit.Activate();
                if (cmd == Cmd.Pin && img != null) { img.Dispose(); return; }
            }
            if (img == null) return;
            switch (cmd)
            {
                case Cmd.Copy: CopyImage(img); img.Dispose(); break;
                case Cmd.Save: SaveImage(img, Cfg.AskWhere); img.Dispose(); break;
                case Cmd.QuickSave: SaveImage(img, false); img.Dispose(); break;
                case Cmd.Pin:
                    var pin = new Pin(img, at);
                    Pins.Add(pin);
                    pin.Show();
                    pin.Activate();
                    break;
                case Cmd.Ocr: ReadText(img); break;
                default: img.Dispose(); break;
            }
        }

        /// Another app (a clipboard manager, remote desktop) can hold the clipboard for a moment,
        /// so keep trying for up to half a second.
        internal static void ToClipboard(object data) { Clipboard.SetDataObject(data, true, 10, 50); }

        internal static void CopyImage(Bitmap img)
        {
            try { ToClipboard(img); ShowToast("Copied to clipboard", 1.4f); }
            catch (Exception e) { ShowToast("Copy failed: " + e.Message, 4); }
        }

        internal static void SaveImage(Bitmap img, bool ask)
        {
            string name = "Shot_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".png";
            try
            {
                // Asking where, a folder that cannot be made is no reason not to ask.
                try { Directory.CreateDirectory(Cfg.SaveDir); } catch { if (!ask) throw; }
                string path;
                if (ask)
                {
                    using (var front = Front())
                    using (var d = new SaveFileDialog { Title = "Save screenshot", InitialDirectory = Cfg.SaveDir, FileName = name, Filter = "PNG image (*.png)|*.png", DefaultExt = "png", AddExtension = true })
                    {
                        if (d.ShowDialog(front) != DialogResult.OK) return;
                        path = d.FileName;
                    }
                }
                else
                {
                    path = Path.Combine(Cfg.SaveDir, name);
                    for (int i = 2; File.Exists(path); i++) path = Path.Combine(Cfg.SaveDir, Path.GetFileNameWithoutExtension(name) + "_" + i + ".png");
                }
                img.Save(path, ImageFormat.Png);
                if (Cfg.CopyOnSave) try { ToClipboard(img); } catch { }
                ShowToast("Saved " + Path.GetFileName(path), 2);
            }
            catch (Exception e) { ShowToast("Save failed: " + e.Message, 5); }
        }

        /// Takes ownership of `img`.
        internal static void ReadText(Bitmap img)
        {
            if (Ocr == null) { img.Dispose(); ShowToast("Text recognition is not available on this system", 4); return; }
            OcrPreview p;
            try { p = new OcrPreview(img); }
            catch { img.Dispose(); throw; }
            p.Show();
            p.TopMost = true;
            p.TopMost = false;
            p.Activate();
        }

        /// A new capture once the window that asked for it has gone from the screen.
        internal static void CaptureSoon()
        {
            var t = new System.Windows.Forms.Timer { Interval = 150 };
            t.Tick += (s, e) => { t.Dispose(); StartCapture(); };
            t.Start();
        }

        internal static void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(Cfg.SaveDir);
                Process.Start("explorer.exe", "\"" + Cfg.SaveDir + "\"");
            }
            catch (Exception e) { ShowToast("Cannot open the folder: " + e.Message, 4); }
        }

        internal static void PickFolder(IWin32Window owner)
        {
            using (var d = new FolderBrowserDialog { Description = "Folder for screenshots", SelectedPath = Cfg.SaveDir, ShowNewFolderButton = true })
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                Cfg.SaveDir = d.SelectedPath;
                SaveConfig();
            }
        }
    }

    // ----- self-check ------------------------------------------------------------------------------

    public static class Tests
    {
        static Overlay Editor()
        {
            var bmp = new Bitmap(800, 600, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(200, 200, 200));
            var screen = new Rectangle(0, 0, 800, 600);
            return new Overlay(bmp, screen, new List<Rectangle> { new Rectangle(100, 100, 300, 200), screen },
                new List<Rectangle> { screen }, new List<float> { 1f }, new Config(), false);
        }

        static void Drag(Overlay e, int x0, int y0, int x1, int y1)
        {
            e.MouseDownAt(MouseButtons.Left, new Point(x0, y0));
            e.MouseMoveAt(new Point((x0 + x1) / 2, (y0 + y1) / 2));
            e.MouseMoveAt(new Point(x1, y1));
            e.MouseUpAt(MouseButtons.Left, new Point(x1, y1));
        }

        static void Click(Overlay e, int x, int y) { e.MouseDownAt(MouseButtons.Left, new Point(x, y)); e.MouseUpAt(MouseButtons.Left, new Point(x, y)); }

        public static string Run()
        {
            var fails = new List<string>();
            Action<bool, string> check = (ok, what) => { if (!ok) fails.Add(what); };
            string err;
            uint mods, vk;

            check(Shortcut.FromPress(false, false, true, false, "Space", out err) == "Shift+Space", "shift+space records");
            check(Shortcut.FromPress(true, true, true, true, "KeyS", out err) == "Ctrl+Alt+Shift+Super+KeyS", "modifier order");
            check(Shortcut.FromPress(false, false, false, false, "PrintScreen", out err) == "PrintScreen", "print screen alone");
            check(Shortcut.FromPress(false, false, false, false, "KeyA", out err) == null && err != null, "letter alone refused");
            check(Shortcut.FromPress(false, false, true, false, "KeyA", out err) == null, "shift+letter refused");
            check(Shortcut.Pretty("Ctrl+Alt+KeyS") == "Ctrl + Alt + S" && Shortcut.Pretty("PrintScreen") == "Print Screen", "pretty names");
            check(Shortcut.Parse("Shift+Space", out mods, out vk) && mods == 4 && vk == (uint)Keys.Space, "parse shift+space");
            check(!Shortcut.Parse("Ctrl+Nope", out mods, out vk), "unknown key refused");
            check(Shortcut.CodeOf(Keys.S) == "KeyS" && Shortcut.CodeOf(Keys.D1) == "Digit1", "key codes");

            var c = new Config { Hotkey = "Ctrl+Shift+KeyA", AskWhere = false, CopyOnSave = true, PinsInShots = true, Size = 7, Color = Ui.Hex(0x123456), Marker = Ui.Palette[3], CustomColors = new[] { 0x563412, 0xFFFFFF } };
            var d = Config.Parse(c.Render());
            check(d.Hotkey == c.Hotkey && !d.AskWhere && d.CopyOnSave && d.PinsInShots && !new Config().PinsInShots && d.Size == 7 && d.SaveDir == c.SaveDir
                && d.Color.ToArgb() == c.Color.ToArgb() && d.Marker.ToArgb() == c.Marker.ToArgb()
                && d.CustomColors.Length == 2 && d.CustomColors[0] == 0x563412 && d.CustomColors[1] == 0xFFFFFF, "config round trip");
            string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), me = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string users = Path.GetDirectoryName(me.TrimEnd('\\'));
            check(Config.Portable(Path.Combine(pics, "Shot")) == @"<Pictures>\Shot" && Config.Local(@"<Pictures>\Shot") == Path.Combine(pics, "Shot"), "save folder in Pictures is anyone's");
            check(Config.Portable(Path.Combine(me, "Shots")) == @"%USERPROFILE%\Shots" && Config.Local(@"%USERPROFILE%\Shots") == Path.Combine(me, "Shots"), "save folder in the profile is anyone's");
            check(Config.Local(Path.Combine(users, @"SomeoneElse\Pictures\Shot")) == Config.DefaultSaveDir, "someone else's folder becomes mine");
            check(Config.Local(@"D:\Shots") == @"D:\Shots" && Config.Local(Path.Combine(users, @"Public\Shots")) == Path.Combine(users, @"Public\Shots"), "other folders stay");
            string dir = Path.Combine(Path.GetTempPath(), "ShotTest" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "settings.txt");
            c.Save(file);
            c.Save(file);
            check(Config.Parse(File.ReadAllText(file)).Hotkey == c.Hotkey && !File.Exists(file + ".new"), "settings saved in one piece");
            Directory.Delete(dir, true);
            check(Ui.Hue(0) == Color.FromArgb(255, 0, 0) && Ui.Hue(120).ToArgb() == Color.FromArgb(0, 255, 0).ToArgb(), "colour wheel hues");
            var j = Config.Parse("hotkey =\nsize = 99\ncolor = nope\nno equals sign\n");
            check(j.Hotkey == Shortcut.Default && j.Size == Config.MaxSize && j.Color == Ui.Palette[0], "junk config falls back");

            using (var e = Editor())
            {
                Drag(e, 50, 60, 250, 160);
                check(e.HasSel && e.Sel == new Rectangle(50, 60, 200, 100), "drag selects region");
                using (var img = e.Export()) check(img.Size == new Size(200, 100), "export is the selection");
            }
            using (var e = Editor())
            {
                Click(e, 150, 150);
                check(e.Sel == new Rectangle(100, 100, 300, 200), "click picks the window");
                e.MouseDownAt(MouseButtons.Right, new Point(10, 10));
                Click(e, 700, 500);
                check(e.Sel == new Rectangle(0, 0, 800, 600), "click elsewhere picks the screen");
            }
            using (var e = Editor())
            {
                e.MouseMoveAt(new Point(150, 150));
                check(e.KeyAt(Keys.C, true, false) == Cmd.Copy && e.Target() == new Rectangle(100, 100, 300, 200), "ctrl+c copies the window under the cursor");
                check(e.KeyAt(Keys.Enter, false, false) == Cmd.Copy, "enter copies");
            }
            using (var e = Editor())
            {
                Drag(e, 100, 100, 300, 200);
                Drag(e, 200, 150, 250, 170);
                check(e.Sel == new Rectangle(150, 120, 200, 100), "drag moves the selection");
                Drag(e, 350, 220, 400, 260);
                check(e.Sel == new Rectangle(150, 120, 250, 140), "corner handle resizes");
                Drag(e, 200, 150, -500, -500);
                var s = e.Sel;
                check(s.X == 0 && s.Y == 0, "selection stays on screen");
            }
            using (var e = Editor())
            {
                Drag(e, 100, 100, 500, 400);
                e.KeyAt(Keys.R, false, false);
                check(e.Tool == Tool.Rect, "R picks the rectangle");
                Drag(e, 150, 150, 300, 250);
                check(e.Annots.Count == 1, "rectangle drawn");
                Func<Color> px = () => { using (var img = e.Export()) return img.GetPixel(50, 75); };
                Color drawn = px();
                e.KeyAt(Keys.Z, true, false);
                check(e.Annots.Count == 0 && px().ToArgb() == Color.FromArgb(200, 200, 200).ToArgb(), "undo removes it");
                e.KeyAt(Keys.Y, true, false);
                check(px().ToArgb() == drawn.ToArgb() && drawn.ToArgb() != Color.FromArgb(200, 200, 200).ToArgb(), "redo puts it back");
                e.KeyAt(Keys.L, false, false);
                Drag(e, 150, 300, 900, 300);
                check(e.Annots[1].B.X == 500, "drawing is clamped inside the selection");
            }
            using (var e = Editor())
            {
                Drag(e, 100, 100, 500, 400);
                e.KeyAt(Keys.H, false, false);
                Drag(e, 150, 150, 300, 150);
                e.KeyAt(Keys.D5, false, false);
                e.KeyAt(Keys.P, false, false);
                Drag(e, 150, 200, 300, 200);
                check(e.Annots[0].Color == Ui.Palette[2] && e.Annots[1].Color == Ui.Palette[0] && e.StyleMarker == Ui.Palette[4], "highlighter keeps its own colour");
                e.KeyAt(Keys.N, false, false);
                Click(e, 150, 300); Click(e, 200, 300); Click(e, 250, 300);
                check(e.Annots[2].N == 1 && e.Annots[4].N == 3, "steps number themselves");
                foreach (var k in new[] { Keys.L, Keys.A, Keys.E, Keys.B })
                {
                    e.KeyAt(k, false, false);
                    Drag(e, 120, 120, 480, 380);
                }
                check(e.Annots.Count == 9, "every tool draws");
                using (var img = e.Export()) check(img != null, "export with every tool");
            }
            using (var e = Editor())
            {
                Drag(e, 100, 100, 500, 400);
                e.KeyAt(Keys.T, false, false);
                Click(e, 150, 150);
                e.KeyAt(Keys.P, false, false);
                foreach (char ch in "pa") e.TextInput(ch);
                e.KeyAt(Keys.Back, false, false);
                foreach (char ch in "int\b") e.TextInput(ch);
                check(e.Tool == Tool.Text, "typing does not switch tools");
                check(e.KeyAt(Keys.Escape, false, false) == Cmd.None && e.Annots.Count == 1 && e.Annots[0].Text == "pint", "first Esc commits the text");
                check(e.KeyAt(Keys.Escape, false, false) == Cmd.Cancel, "second Esc cancels");
            }
            using (var e = Editor())
            {
                Drag(e, 100, 100, 500, 300);
                check(e.KeyAt(Keys.S, true, true) == Cmd.QuickSave && e.KeyAt(Keys.P, true, false) == Cmd.Pin, "save and pin keys");
                check(e.KeyAt(Keys.T, true, false) == Cmd.None, "OCR off when unavailable");
                check(e.DoubleClickAt(new Point(200, 200)) == Cmd.Copy, "double-click copies");
                check(e.MouseDownAt(MouseButtons.Right, new Point(10, 10)) == Cmd.None && !e.HasSel, "right-click drops the selection");
                check(e.MouseDownAt(MouseButtons.Right, new Point(10, 10)) == Cmd.Cancel, "then cancels");
            }
            var t = new CtrlTaps();
            Func<int, bool, uint, bool> key = (code, down, ms) => t.Key(code, down, ms, 500);
            key(0xA2, true, 0); key(0xA2, true, 30); key(0xA2, false, 80); key(0xA2, true, 200);
            check(key(0xA2, false, 260), "double Ctrl turns the spotlight on");
            key(0xA2, true, 1000); key(0xA2, false, 1050); key(0xA2, true, 1700);
            check(!key(0xA2, false, 1760), "slow taps do nothing");
            key(0xA3, true, 2000); key(0x43, true, 2010); key(0xA3, false, 2050); key(0xA3, true, 2100);
            check(!key(0xA3, false, 2150), "Ctrl+C is not a tap");
            key(0xA2, true, 3000); key(0xA2, false, 3050); t.Spoil(); key(0xA2, true, 3100);
            check(!key(0xA2, false, 3150), "a click in between spoils it");

            check(Reader.FixWord("192.168.l.1O") == "192.168.1.10" && Reader.FixWord("(l92,168,0,1),") == "(192.168.0.1),", "IPv4 look-alikes");
            check(Reader.FixWord("10.0.0.1/24") == "10.0.0.1/24" && Reader.FixWord("10.O.0.1:8O8O") == "10.0.0.1:8080", "IPv4 prefix and port");
            check(Reader.FixWord("300.1.1.1") == "300.1.1.1" && Reader.FixWord("v1.2.3") == "v1.2.3", "not an IP stays");
            check(Reader.FixWord("0O-1A-2B-3C-4D-5E") == "00-1A-2B-3C-4D-5E" && Reader.FixWord("aa:bb;cc:dd:ee:fO") == "aa:bb:cc:dd:ee:f0", "MAC look-alikes");
            check(Reader.FixWord("00:1a:2b:3c4d:5e") == "00:1a:2b:3c:4d:5e" && Reader.FixWord("3C-52-82-1F-AO-B7") == "3C-52-82-1F-A0-B7" && Reader.FixWord("2026-10-28") == "2026-10-28", "MAC with a separator lost");
            check(Reader.FixWord("fe8O::1") == "fe80::1" && Reader.FixWord("1O24") == "1024" && Reader.FixWord("2O26-1O-28") == "2026-10-28", "IPv6 and numbers");
            check(Reader.Fix("Hello SOS B12 IPv4 x64 Win11 S.S.S.S") == "Hello SOS B12 IPv4 x64 Win11 S.S.S.S", "words stay as they are");
            check(Reader.Fix("on O.O.O.O:8O8O SN-2O26-1O28 l\u00f8.\u00f8.\u00f8.l") == "on 0.0.0.0:8080 SN-2026-1028 10.0.0.1", "zeros, serials, slashed zeros");
            check(Reader.Layout(Reader.Parse("0\t10\t10\t20\t20\te.\n0\t36\t10\t90\t20\t\u00f8.\u00f8.\u00f8:8080\n", 1, 0, null)) == "e.\u00f8.\u00f8.\u00f8:8080" && Reader.Fix("e.\u00f8.\u00f8.\u00f8:8080") == "0.0.0.0:8080", "an address split at a dot");
            check(Reader.Layout(Reader.Parse("0\t10\t10\t70\t20\t192.168.\n0\t84\t10\t30\t20\t1.10\n1\t10\t40\t30\t20\tIP:\n1\t46\t40\t60\t20\t10.0.0.1\n", 1, 0, null)) == "192.168.1.10\r\nIP: 10.0.0.1", "split addresses glued, words spaced");
            // Updates: versions, the real key, GitHub's answer, safe unpacking, the swap and its undo.
            check(Updater.Parse("v2.7.0").Equals(new Version(2, 7, 0)) && Updater.Parse("2.10.1").CompareTo(Updater.Parse("2.9.9")) > 0, "update versions");
            check(new[] { "", "2.7", "2.7.0.1", "2.7.0-beta", "v", "2..0", "x2.7.0" }.All(x => Updater.Parse(x) == null), "odd versions refused");
            check(Updater.Current != null, "this version is a version");
            {
                byte[] uSums = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("ab", 32)) + "  Shot-9.9.9.zip\n");
                string uHex = "b0f81b50a34c3a0fb5960ea90fd14e20680fa0f3290859b02252584aebfcdf9a712279461e727900955b13ae9a41d570f761108ba546ce8713ef87a2b3b753640f82436fa2d6fa5a8133b348247ae2c8f08abc1f2f8e168e915afca90a60ae8862fca0db814dc41ce7f49ed0c028ef029b2ac925191007eaa73d3111fbe34519861e0059ddef29ad56e1750094ac671c8da96ed771d15847a36209a38e7a31ba3a8e2ff00dc67a4caf3de6df14cf2f0316bdd42e010fc509a1788e178699d6e62de85ebf862b9fd9da7e82a94e3a69cdce50d84c879066baaad9e635e17fe49e30e637c6d56a7afdcdfac508c04f8ce06b71e59d80dc0d7853f86e92e7bbcfc3717ec7777752370de2f4a7cdf38245ced62757003f353793382aaa1c980e2cc3983d2561a72f9d9b14a05edbe1e7752163f830eb294c80bf8c5502a7afc3745f7742a3cc28a9e4d10d48e907360b45ac4ea53ae1dc90a871a3b9cf83267052a57050195426c822f614a8fddb00500cb108aa770b58b1efcf94f93bea16c2628c";
                var uSig = Enumerable.Range(0, uHex.Length / 2).Select(i => Convert.ToByte(uHex.Substring(2 * i, 2), 16)).ToArray();
                Func<byte[], byte[], string, string> uVerdict = (vs, vg, vn) => { try { return BitConverter.ToString(Updater.SignedHash(vs, vg, vn, Updater.Modulus)); } catch (IOException ue) { return ue.Message; } };
                check(uVerdict(uSums, uSig, "Shot-9.9.9.zip") == string.Join("-", Enumerable.Repeat("AB", 32)), "the real key verifies a release signature");
                var uBent = (byte[])uSums.Clone(); uBent[3] ^= 1;
                check(uVerdict(uBent, uSig, "Shot-9.9.9.zip").Contains("not signed"), "a changed checksum list is refused");
                var uCut = uSig.Take(uSig.Length - 1).ToArray();
                check(uVerdict(uSums, uCut, "Shot-9.9.9.zip").Contains("not signed"), "a broken signature is refused");
                check(uVerdict(uSums, uSig, "Shot-9.9.8.zip").Contains("not in the signed"), "another file is not vouched for");
            }
            {
                var uRel = Updater.ParseRelease("{\"tag_name\":\"v3.1.4\",\"html_url\":\"https://x/r\",\"draft\":false,\"prerelease\":false,"
                    + "\"assets\":[{\"name\":\"Shot-3.1.4.zip\",\"browser_download_url\":\"https://x/z\",\"size\":1234},{\"name\":\"broken\"}]}");
                check(uRel.Version.Equals(new Version(3, 1, 4)) && uRel.ZipName == "Shot-3.1.4.zip" && uRel.Assets.Count == 1 && uRel.Assets["Shot-3.1.4.zip"].Value == 1234, "a GitHub release is read");
                Func<string, bool> uRefused = uj => { try { Updater.ParseRelease(uj); return false; } catch (IOException) { return true; } };
                check(uRefused("{\"tag_name\":\"v3.1.4\",\"prerelease\":true}") && uRefused("{\"tag_name\":\"v3.1.4\",\"draft\":true}")
                    && uRefused("{\"tag_name\":\"nightly\"}") && uRefused("<html>rate limited</html>"), "odd GitHub answers refused");
            }
            {
                Func<string[], byte[]> uZipOf = uNames =>
                {
                    using (var uMem = new MemoryStream())
                    {
                        using (var ua = new System.IO.Compression.ZipArchive(uMem, System.IO.Compression.ZipArchiveMode.Create, true))
                            foreach (var un in uNames) using (var uw = new StreamWriter(ua.CreateEntry(un).Open())) uw.Write("new " + un);
                        return uMem.ToArray();
                    }
                };
                string uBox = Path.Combine(Path.GetTempPath(), "ShotUpdateTest" + Guid.NewGuid().ToString("N"));
                Func<string[], string> uUnpack = uNames =>
                {
                    string uTo = Path.Combine(uBox, "u" + Guid.NewGuid().ToString("N"));
                    try { Updater.Unpack(uZipOf(uNames), uTo); return "ok"; } catch (IOException ue) { return ue.Message; }
                };
                string[] uGood = { "Shot/Shot.ps1", "Shot/Shot.cs", "Shot/Shot.vbs", "Shot/docs/a.png" };
                check(uUnpack(uGood) == "ok", "a release zip unpacks");
                check(uUnpack(uGood.Concat(new[] { "Shot/../evil.txt" }).ToArray()).Contains("unsafe"), "a zip cannot write outside its folder");
                check(uUnpack(uGood.Concat(new[] { "Other/x.txt" }).ToArray()).Contains("outside"), "a zip with other folders is refused");
                check(uUnpack(new[] { "Shot/Shot.ps1", "Shot/Shot.cs" }).Contains("no Shot.vbs"), "a zip without the app is refused");

                // The swap: old files go aside, new ones in, settings stay; a locked file undoes it all.
                string uRoot = Path.Combine(uBox, "copy"), uFresh = Path.Combine(uBox, "fresh"), uOld = Path.Combine(uRoot, "data", "update-old");
                Directory.CreateDirectory(Path.Combine(uRoot, "data"));
                Directory.CreateDirectory(Path.Combine(uRoot, "docs"));
                foreach (var un in new[] { "Shot.ps1", "Shot.cs", "Shot.vbs", "docs\\a.png", "data\\settings.txt" }) File.WriteAllText(Path.Combine(uRoot, un), "old " + un);
                Updater.Unpack(uZipOf(uGood), uFresh);
                using (File.Open(Path.Combine(uRoot, "Shot.vbs"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    string uWhy = null;
                    try { Updater.Swap(uRoot, uFresh, uOld); } catch (IOException ue) { uWhy = ue.Message; }
                    check(uWhy != null && File.ReadAllText(Path.Combine(uRoot, "Shot.ps1")) == "old Shot.ps1" && File.ReadAllText(Path.Combine(uRoot, "docs\\a.png")) == "old docs\\a.png"
                        && File.Exists(Path.Combine(uFresh, "Shot.ps1")), "a failed swap puts everything back");
                }
                Updater.Swap(uRoot, uFresh, uOld);
                check(File.ReadAllText(Path.Combine(uRoot, "Shot.ps1")) == "new Shot/Shot.ps1" && File.ReadAllText(Path.Combine(uRoot, "docs\\a.png")) == "new Shot/docs/a.png"
                    && File.ReadAllText(Path.Combine(uOld, "Shot.ps1")) == "old Shot.ps1" && File.ReadAllText(Path.Combine(uRoot, "data\\settings.txt")) == "old data\\settings.txt", "a swap keeps the old files and the settings");
                check(Updater.CleanUp(uRoot) && !Directory.Exists(uOld) && !Updater.CleanUp(uRoot), "the way back goes once the new copy runs");
                Directory.Delete(uBox, true);
            }
            // A | that OCR read as l, next to an l that is an l.
            using (var bmp = new Bitmap(260, 40))
            using (var font = new Font("Segoe UI", 20, GraphicsUnit.Pixel))
            {
                using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); TextRenderer.DrawText(g, "grep | wc -l", font, new Point(4, 6), Color.Black, Color.White, TextFormatFlags.NoPadding); }
                // The word boxes Windows OCR gives for this picture.
                const string raw = "0\t4\t18\t40\t16\tgrep\n0\t51\t13\t3\t21\tl\n0\t59\t18\t24\t11\twc\n0\t89\t13\t11\t16\t-l\n";
                using (var grey = Reader.Grey(bmp))
                {
                    string got = Reader.Layout(Reader.Parse(raw, 1, 0, new Reader.Ink(grey)));
                    check(got == "grep | wc -l", "a | read as l is found: " + got);
                }
            }
            Func<string, OcrPass> one = s => new OcrPass { Name = s, Lines = new List<OcrLine> { new OcrLine(new RectangleF(0, 0, 100, 20), s) } };
            int ag;
            check(Reader.Vote(new List<OcrPass> { one("10.0.0.7"), one("10.0.0.l"), one("10.0.0.7") }, false, out ag) == "10.0.0.7" && ag == 66, "readings vote");
            Func<string, double, OcrPass> own = (says, sure) => { var op = one(says); op.Own = true; op.Lines[0].Sure = sure; return op; };
            check(Reader.Vote(new List<OcrPass> { own("id 7f3a0c", 0.99), one("id 7f3aOc"), one("id 7f3aOc") }, false, out ag) == "id 7f3a0c", "the own reader wins where it is sure");
            check(Reader.Certainty(new List<OcrPass> { own("abcd", 0.97), one("x") }, 16) == "97% sure" && Reader.Certainty(new List<OcrPass> { one("x") }, 16) == "16% agree", "how sure it is");
            check(Reader.Vote(new List<OcrPass> { own("id 7f3a0c", 0.3), one("id 7f3aOc"), one("id 7f3aOc") }, false, out ag) == "id 7f3aOc", "Windows OCR wins where it is not");
            check(Reader.Vote(new List<OcrPass> { own("10.0.0.7", 0.99) }, false, out ag) == "10.0.0.7" && Reader.Vote(new List<OcrPass> { own("%&", 0.3) }, false, out ag) == "", "what only the own reader saw");
            check(Reader.Vote(new List<OcrPass> { own("fur 10.0.0.1", 0.99), one("f\u00fcr 1O.0.0.1") }, false, out ag) == "f\u00fcr 10.0.0.1", "letters only Windows OCR knows");
            check(Reader.Vote(new List<OcrPass> { own("lllinois: c1ear a1l1 t1 EI", 0.99), one("Illinois: clear a1ll tl El") }, false, out ag) == "Illinois: clear a1l1 t1 El", "l, I and 1 in ordinary words");
            check(Reader.FixWord("4fdce88b-4Obe-l3dd-9de0-8c76d8O99304") == "4fdce88b-40be-13dd-9de0-8c76d8099304" && Reader.FixWord("OxB19A6lF5") == "0xB19A61F5" && Reader.FixWord("37256f56f2lc46d0") == "37256f56f21c46d0", "GUIDs, hex and hashes");
            // The whole way: a drawn picture, its lines found (a button's outline is not text) and read.
            using (var page = new Bitmap(420, 130, PixelFormat.Format32bppArgb))
            {
                using (var pg = Graphics.FromImage(page))
                using (var mono = new Font("Consolas", 14, GraphicsUnit.Pixel))
                {
                    pg.Clear(Color.FromArgb(30, 30, 30));
                    pg.TextRenderingHint = TextRenderingHint.AntiAlias;
                    pg.DrawString("gw 192.168.10.254 | 3C:52:82:1F:A0:B7", mono, Brushes.Gainsboro, 12, 14);
                    pg.DrawString("C:\\Logs\\app_01.log 0x7FfB1l", mono, Brushes.Gainsboro, 12, 42);
                    pg.DrawRectangle(Pens.Gray, 12, 76, 110, 28);
                    pg.DrawString("Save all", mono, Brushes.Gainsboro, 30, 81);
                }
                var ownRead = Reader.Own(page);
                check(ownRead != null, "Reader.dat is there");
                if (ownRead != null) check(Reader.PassText(ownRead, false) == "gw 192.168.10.254 | 3C:52:82:1F:A0:B7\r\nC:\\Logs\\app_01.log 0x7FfB1l\r\nSave all", "the own reader reads: " + Reader.PassText(ownRead, false).Replace("\r\n", " / "));
            }
            check(Reader.Vote(new List<OcrPass> { one("10.0.0.l"), one("10.0.0.1"), one("1O.0.0.1") }, true, out ag) == "10.0.0.1" && ag == 100, "fixes before the vote");

            using (var logo = Ui.Logo(64))
                check(logo.GetPixel(32, 32).ToArgb() == Color.Black.ToArgb() && logo.GetPixel(0, 0).A == 0, "logo draws");
            // Every part of Settings answers a click in its middle (Check for updates once did not).
            using (var f = new SettingsForm())
                foreach (SettingsForm.Hit h in Enum.GetValues(typeof(SettingsForm.Hit)))
                {
                    if (h == SettingsForm.Hit.None) continue;
                    var z = f.Zone(h);
                    check(f.HitAt(new Point(z.X + z.Width / 2, z.Y + z.Height / 2)) == h, "Settings: " + h + " can be clicked");
                }
            return fails.Count == 0 ? "ok" : "FAILED: " + string.Join("; ", fails.ToArray());
        }
    }
}
