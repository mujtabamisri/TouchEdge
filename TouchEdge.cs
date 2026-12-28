// TouchEdge: turns the edges and corners of a touchpad into controls. Each one's action is chosen in the tray settings window.
// Needs Windows 10/11 and a Precision Touchpad. Written in C# 5 so Windows' built-in compiler can build it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TouchEdge
{
    // What a spot can do. Ids are stored in the registry, so don't rename them.
    public class Choice
    {
        public readonly string Id, Name, Short;
        public Choice(string id, string name, string label) { Id = id; Name = name; Short = label; }
        public override string ToString() { return Name; }

        // Follow the finger along an edge.
        public static readonly Choice[] Slides =
        {
            new Choice("none", "Off", "Off"),
            new Choice("volume", "Volume", "Volume"),
            new Choice("brightness", "Brightness", "Brightness"),
            new Choice("seek", "Video back / forward", "Video"),
            new Choice("scroll", "Scroll", "Scroll"),
            new Choice("zoom", "Zoom", "Zoom"),
            new Choice("tabs", "Switch tabs", "Tabs"),
            new Choice("desktops", "Switch desktops", "Desktops"),
            new Choice("split", "One action per half", "")
        };

        // Happen once: a slide on half an edge, or a hold in a corner.
        public static readonly Choice[] Onces =
        {
            new Choice("none", "Off", "Off"),
            new Choice("previous", "Previous track", "Previous"),
            new Choice("next", "Next track", "Next"),
            new Choice("playpause", "Play / pause", "Play / pause"),
            new Choice("mute", "Mute", "Mute"),
            new Choice("screenshot", "Take a screenshot", "Screenshot"),
            new Choice("open", "Open app, file or website", "Open"),
            new Choice("keys", "Press a shortcut", "Shortcut"),
            new Choice("lock", "Lock the PC", "Lock"),
            new Choice("desktop", "Show the desktop", "Desktop")
        };

        public static Choice Find(Choice[] list, string id)
        {
            foreach (Choice c in list) if (c.Id == id) return c;
            return null;
        }
    }

    // A one-time action, plus what to open or which shortcut to press.
    public class Once
    {
        public string Action, Target;
        public Once(string action, string target) { Action = action; Target = target; }
        public string Label
        {
            get
            {
                if (Action == "keys" && Shortcut.Parse(Target) != 0) return Shortcut.Text(Shortcut.Parse(Target));
                if (Action == "open" && Target.Trim() != "") return Opener.Label(Target);
                return Choice.Find(Choice.Onces, Action).Short;
            }
        }
    }

    // An edge or a corner. Choices are kept in HKCU\Software\TouchEdge.
    public class Spot
    {
        public readonly string Name, Title;
        public readonly bool Corner, Flat;   // Flat: top and bottom edges, where the finger moves sideways
        public readonly int MinWidth, MaxWidth;
        readonly int defaultWidth;
        readonly string defaultSlide, defaultFirst, defaultSecond;

        public string Slide;             // edges: a Choice.Slides id
        public Once First, Second;       // "split" edges: left or upper half, right or lower half. Corners use First.
        public int Width;                // size in % of the touchpad
        public int Sensitivity;          // %, higher = less finger travel needed

        public Spot(string name, string title, bool corner, bool flat, int width, string slide, string first, string second)
        {
            Name = name; Title = title; Corner = corner; Flat = flat;
            MinWidth = corner ? 8 : 3; MaxWidth = corner ? 25 : 20;
            defaultWidth = width; defaultSlide = slide; defaultFirst = first; defaultSecond = second;
            Reset();
        }

        public void Reset()
        {
            Slide = defaultSlide; First = new Once(defaultFirst, ""); Second = new Once(defaultSecond, "");
            Width = defaultWidth; Sensitivity = 100;
        }

        public bool On
        {
            get
            {
                if (Corner) return First.Action != "none";
                if (Slide == "split") return First.Action != "none" || Second.Action != "none";
                return Slide != "none";
            }
        }
        public double Share { get { return Width / 100.0; } }
        public double Tall { get { return Share * (Corner ? 1.6 : 1); } }   // corners look square on a touchpad that is wider than tall
        public double Scale(double travel) { return travel * 100.0 / Sensitivity; }
        public override string ToString() { return Name; }

        public void Load(RegistryKey k)
        {
            Width = Settings.ReadInt(k, Name + "Width", defaultWidth, MinWidth, MaxWidth);
            Sensitivity = Settings.ReadInt(k, Name + "Sensitivity", 100, Settings.MinSensitivity, Settings.MaxSensitivity);
            Slide = ReadId(k, Name + "Slide", Choice.Slides, defaultSlide);
            // The previous version stored on/off separately.
            if (!Corner && k.GetValue(Name + "Slide") == null && Settings.ReadInt(k, Name + "On", 1, 0, 1) == 0) Slide = "none";
            First = new Once(ReadId(k, Name + "First", Choice.Onces, defaultFirst), Convert.ToString(k.GetValue(Name + "FirstTarget", "")));
            Second = new Once(ReadId(k, Name + "Second", Choice.Onces, defaultSecond), Convert.ToString(k.GetValue(Name + "SecondTarget", "")));
        }

        public void Save(RegistryKey k)
        {
            k.SetValue(Name + "Width", Width);
            k.SetValue(Name + "Sensitivity", Sensitivity);
            k.SetValue(Name + "Slide", Slide);
            k.SetValue(Name + "First", First.Action); k.SetValue(Name + "FirstTarget", First.Target);
            k.SetValue(Name + "Second", Second.Action); k.SetValue(Name + "SecondTarget", Second.Target);
            k.DeleteValue(Name + "On", false);
        }

        static string ReadId(RegistryKey k, string name, Choice[] list, string fallback)
        {
            string id = k.GetValue(name) as string;
            return id != null && Choice.Find(list, id) != null ? id : fallback;
        }
    }

    public static class Settings
    {
        public const int MinSensitivity = 25, MaxSensitivity = 300;

        // Defaults: name, title, corner, sideways, size in %, slide action, first half or corner action, second half action.
        public static readonly Spot Left = new Spot("Left", "Left edge", false, false, 7, "brightness", "none", "none");
        public static readonly Spot Right = new Spot("Right", "Right edge", false, false, 7, "volume", "none", "none");
        public static readonly Spot Top = new Spot("Top", "Top edge", false, true, 8, "split", "previous", "next");
        public static readonly Spot Bottom = new Spot("Bottom", "Bottom edge", false, true, 7, "seek", "none", "none");
        public static readonly Spot TopLeft = new Spot("TopLeft", "Top left corner", true, false, 12, "none", "none", "none");
        public static readonly Spot TopRight = new Spot("TopRight", "Top right corner", true, false, 12, "none", "none", "none");
        public static readonly Spot BottomRight = new Spot("BottomRight", "Bottom right corner", true, false, 12, "none", "none", "none");
        public static readonly Spot BottomLeft = new Spot("BottomLeft", "Bottom left corner", true, false, 12, "none", "none", "none");
        public static readonly Spot[] All = { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left };

        // Finger travel, as a share of the touchpad, at 100% sensitivity.
        public const double StartMove = 0.03;        // left/right: travel before a slide begins
        public const double CancelMove = 0.08;       // left/right: sideways travel that means "this is normal pointing"
        public const double SideOnce = 0.08;         // left/right: travel that triggers a half's action
        public const double TopStart = 0.05;         // top: travel before a slide begins or a half's action triggers
        public const double BottomStart = 0.07;      // bottom: the same, longer because thumbs rest here
        public const double CancelMoveFlat = 0.05;   // top/bottom: up/down travel that means "this is normal pointing"
        public const double HoldMoveX = 0.02, HoldMoveY = 0.03;   // corners: more movement than this is not a hold
        public const int HoldMs = 500;               // corners: how long to hold still
        public const int SeekSeconds = 5;            // seconds per seek step

        // Travel per step, up or down an edge. Touchpads are wider than tall, so sideways slides use a smaller share.
        public static double Step(string action, bool flat)
        {
            double step;
            switch (action)
            {
                case "volume": step = 0.016; break;       // one volume key press, 2%
                case "brightness": step = 0.04; break;    // 5%
                case "seek": step = 0.064; break;
                case "scroll": step = 0.02; break;
                case "zoom": step = 0.08; break;
                case "tabs": step = 0.16; break;
                default: step = 0.4; break;               // desktops
            }
            return flat ? step / 1.6 : step;
        }

        const string Key = @"Software\TouchEdge";

        public static void Load()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k == null) return;
                foreach (Spot s in All) s.Load(k);
                if (k.GetValue("LeftSlide") == null && ReadInt(k, "Swap", 0, 0, 1) == 1) Swap();   // from the previous version
            }
        }

        public static void Save()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                foreach (Spot s in All) s.Save(k);
                k.DeleteValue("Swap", false);
            }
        }

        // Exchanges what the left and right edges do. Their sizes stay.
        public static void Swap()
        {
            string slide = Left.Slide; Once first = Left.First, second = Left.Second;
            Left.Slide = Right.Slide; Left.First = Right.First; Left.Second = Right.Second;
            Right.Slide = slide; Right.First = first; Right.Second = second;
        }

        public static int ReadInt(RegistryKey k, string name, int fallback, int min, int max)
        {
            object v = k.GetValue(name);
            return v is int ? Math.Max(min, Math.Min(max, (int)v)) : fallback;
        }
    }

    // Pure gesture logic: positions are 0..1, y grows downward.
    public class Gesture
    {
        public Spot Active;    // the edge in use; the pointer is held while this is set
        public Spot Corner;    // a corner being held, not triggered yet
        public bool Sliding;
        bool fingerDown;
        double startX, startY, last;

        // Returns steps to apply: positive = up, right or forward. On a "split" edge: -1 = first half, 1 = second half.
        public int Frame(int fingers, double x, double y, bool clicked = false)
        {
            if (fingers == 0) { Reset(); fingerDown = false; return 0; }
            if (fingers > 1) { Reset(); fingerDown = true; return 0; }
            if (!fingerDown)
            {
                fingerDown = true;
                startX = x; startY = y;
                Spot spot = SpotAt(x, y);
                if (spot != null && spot.On)
                {
                    if (!spot.Corner) Active = spot;
                    else if (!clicked) Corner = spot;
                }
                return 0;
            }
            if (Corner != null && (clicked || Math.Abs(x - startX) > Settings.HoldMoveX || Math.Abs(y - startY) > Settings.HoldMoveY)) Corner = null;
            if (Active == null) return 0;
            return Active.Flat ? Flat(x, y, clicked) : Side(x, y);
        }

        // Call when a corner has been held for Settings.HoldMs. Nothing more happens until the finger lifts.
        public Spot TakeHold() { Spot c = Corner; Reset(); return c; }

        // Which spot a point belongs to, on or off. A corner's area is never part of an edge, even when the corner is off.
        public static Spot SpotAt(double x, double y)
        {
            Spot corner = y < 0.5 ? (x < 0.5 ? Settings.TopLeft : Settings.TopRight) : (x < 0.5 ? Settings.BottomLeft : Settings.BottomRight);
            if (Math.Min(x, 1 - x) <= corner.Share && Math.Min(y, 1 - y) <= corner.Tall) return corner;
            Spot side = x < 0.5 ? Settings.Left : Settings.Right, flat = y < 0.5 ? Settings.Top : Settings.Bottom;
            // Each edge runs only between its two corners.
            bool onSide = Math.Min(x, 1 - x) <= side.Share && Math.Min(y, 1 - y) > corner.Tall;
            bool onFlat = Math.Min(y, 1 - y) <= flat.Share && Math.Min(x, 1 - x) > corner.Share;
            if (onSide && (side.On || !onFlat)) return side;
            return onFlat ? flat : null;
        }

        int Side(double x, double y)
        {
            bool split = Active.Slide == "split";
            if (!Sliding)
            {
                if (Math.Abs(x - startX) > Settings.CancelMove) { Reset(); return 0; }
                if (Math.Abs(y - startY) < (split ? Active.Scale(Settings.SideOnce) : Settings.StartMove)) return 0;
                Sliding = true;
                last = y;
                return split ? (startY < 0.5 ? -1 : 1) : 0;
            }
            return split ? 0 : Steps(last - y, -1);
        }

        int Flat(double x, double y, bool clicked)
        {
            // A pressed touchpad button is a click or a drag, never a slide.
            if (clicked) { Reset(); return 0; }
            bool split = Active.Slide == "split";
            if (!Sliding)
            {
                double dx = Math.Abs(x - startX), dy = Math.Abs(y - startY);
                if (dy > Settings.CancelMoveFlat && dy >= dx) { Reset(); return 0; }
                double start = Active == Settings.Top ? Settings.TopStart : Settings.BottomStart;
                if (dx < (split ? Active.Scale(start) : start) || dx <= dy) return 0;
                Sliding = true;
                last = x;
                return split ? (startX < 0.5 ? -1 : 1) : 0;
            }
            return split ? 0 : Steps(x - last, 1);
        }

        int Steps(double travel, int direction)
        {
            double step = Active.Scale(Settings.Step(Active.Slide, Active.Flat));
            int n = (int)(travel / step);
            last += direction * n * step;
            return n;
        }

        public void Reset() { Active = null; Corner = null; Sliding = false; }
    }

    // A shortcut is stored as a number: Keys value (key plus Shift, Ctrl, Alt) and one extra bit for the Windows key.
    public static class Shortcut
    {
        public const int Win = 0x100000;

        public static int Parse(string text)
        {
            int n;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && (n & 0xFFFF) != 0 ? n : 0;
        }

        public static string Text(int combo)
        {
            Keys key = (Keys)(combo & 0xFFFF);
            string name = key.ToString();
            if (key >= Keys.D0 && key <= Keys.D9) name = name.Substring(1);
            else if (key == Keys.Return) name = "Enter";
            else if (key == Keys.Next) name = "Page Down";
            else if (key == Keys.Prior) name = "Page Up";
            else if (key == Keys.Oemplus) name = "+";
            else if (key == Keys.OemMinus) name = "-";
            else if (key == Keys.Oemcomma) name = ",";
            else if (key == Keys.OemPeriod) name = ".";
            return ((combo & Win) != 0 ? "Win+" : "") + ((combo & (int)Keys.Control) != 0 ? "Ctrl+" : "")
                + ((combo & (int)Keys.Alt) != 0 ? "Alt+" : "") + ((combo & (int)Keys.Shift) != 0 ? "Shift+" : "") + name;
        }

        public static void Press(int combo)
        {
            List<byte> keys = new List<byte>();
            if ((combo & Win) != 0) keys.Add(0x5B);
            if ((combo & (int)Keys.Control) != 0) keys.Add(0x11);
            if ((combo & (int)Keys.Alt) != 0) keys.Add(0x12);
            if ((combo & (int)Keys.Shift) != 0) keys.Add(0x10);
            keys.Add((byte)(combo & 0xFF));
            foreach (byte k in keys) Send(k, false);
            keys.Reverse();
            foreach (byte k in keys) Send(k, true);
        }

        static void Send(byte key, bool up)
        {
            // Navigation, Windows and media keys are "extended" keys.
            bool extended = (key >= 0x21 && key <= 0x28) || key == 0x2C || key == 0x2D || key == 0x2E || key == 0x5B || key == 0x5C || key == 0x5D || (key >= 0xA6 && key <= 0xB7);
            Native.keybd_event(key, (byte)Native.MapVirtualKey(key, 0), (extended ? 1u : 0u) | (up ? 2u : 0u), UIntPtr.Zero);
        }
    }

    // Opens whatever the user typed or picked: an app, file, folder, website or link.
    public static class Opener
    {
        public static string Resolve(string target)
        {
            string t = target.Trim().Trim('"');
            if (t.Contains(":") || t.Contains("\\") || File.Exists(t) || Directory.Exists(t)) return t;
            string host = t.Split('/')[0].ToLowerInvariant();
            foreach (string end in new[] { ".exe", ".lnk", ".bat", ".cmd", ".msc" }) if (host.EndsWith(end)) return t;
            return host.IndexOf('.') > 0 && !host.Contains(" ") ? "https://" + t : t;
        }

        public static string Label(string target)
        {
            string t = target.Trim().Trim('"').TrimEnd('/', '\\');
            int web = t.IndexOf("://");
            if (web >= 0) t = t.Substring(web + 3).Split('/')[0];
            t = t.Substring(t.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
            return t == "" ? "Open" : t;
        }

        public static void Open(string target)
        {
            ProcessStartInfo info = new ProcessStartInfo(Resolve(target));
            info.UseShellExecute = true;
            using (Process.Start(info)) { }
        }
    }

    // Only writes when the app is started with --debug. The file sits next to TouchEdge.exe.
    static class Log
    {
        static readonly object gate = new object();
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static StreamWriter file;
        public static bool On { get { return file != null; } }
        public static string FilePath { get { return Path.Combine(Application.StartupPath, "TouchEdge-debug.log"); } }

        public static void Open()
        {
            file = new StreamWriter(FilePath, false);
            file.AutoFlush = true;
            Write("TouchEdge debug log, " + Environment.OSVersion + ", " + (IntPtr.Size * 8) + "-bit");
            foreach (Spot s in Settings.All)
                Write("settings: {0} slide={1} first={2} second={3} size={4}% sensitivity={5}%", s.Name, s.Slide, s.First.Action, s.Second.Action, s.Width, s.Sensitivity);
        }

        public static void Write(string format, params object[] args)
        {
            if (!On) return;
            string text = args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
            lock (gate) file.WriteLine(clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture).PadLeft(8) + "  " + text);
        }
    }

    static class Native
    {
        public const int WM_INPUT = 0x00FF;
        public const int HIDP_OK = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public IntPtr Target; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER { public uint Type; public uint Size; public IntPtr Device; public IntPtr WParam; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public struct HIDP_CAPS
        {
            [FieldOffset(4)] public ushort InputReportByteLength;
            [FieldOffset(48)] public ushort NumberInputValueCaps;
        }

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        public struct HIDP_VALUE_CAPS
        {
            [FieldOffset(0)] public ushort UsagePage;
            [FieldOffset(6)] public ushort LinkCollection;
            [FieldOffset(40)] public int LogicalMin;
            [FieldOffset(44)] public int LogicalMax;
            [FieldOffset(56)] public ushort Usage;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        public static extern uint GetRawInputData(IntPtr hRaw, uint cmd, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        public static extern uint GetRawInputDeviceInfo(IntPtr device, uint cmd, IntPtr data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll")]
        public static extern bool ClipCursor(ref RECT rect);
        [DllImport("user32.dll", EntryPoint = "ClipCursor")]
        public static extern bool UnclipCursor(IntPtr none);
        [DllImport("user32.dll")]
        public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")]
        public static extern void mouse_event(uint flags, int x, int y, int data, UIntPtr extra);
        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
        [DllImport("hid.dll")]
        public static extern int HidP_GetValueCaps(int type, [Out] HIDP_VALUE_CAPS[] caps, ref ushort length, IntPtr preparsed);
        [DllImport("hid.dll")]
        public static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint length);
        [DllImport("hid.dll")]
        public static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint length, IntPtr preparsed, IntPtr report, uint reportLength);
    }

    class Slot { public ushort Link; public double MinX, MaxX, MinY, MaxY; public bool HasX, HasY; }

    class Pad
    {
        public IntPtr Preparsed;
        public List<Slot> Slots = new List<Slot>();
        public int Remaining, Fingers;
        public double X, Y;
        public bool Clicked;   // the touchpad's physical button is pressed

        // Handles of every connected Precision Touchpad (HID usage page 0x0D, usage 0x05).
        public static List<IntPtr> Find()
        {
            const uint RIDI_DEVICEINFO = 0x2000000B;
            List<IntPtr> found = new List<IntPtr>();
            uint count = 0, entry = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICELIST));
            Native.GetRawInputDeviceList(null, ref count, entry);
            if (count == 0) return found;
            Native.RAWINPUTDEVICELIST[] list = new Native.RAWINPUTDEVICELIST[count];
            uint got = Native.GetRawInputDeviceList(list, ref count, entry);
            if (got == uint.MaxValue) return found;
            IntPtr info = Marshal.AllocHGlobal(32);   // RID_DEVICE_INFO
            try
            {
                for (int i = 0; i < got; i++)
                {
                    if (list[i].Type != 2) continue;
                    uint size = 32;
                    Marshal.WriteInt32(info, 32);
                    uint n = Native.GetRawInputDeviceInfo(list[i].Device, RIDI_DEVICEINFO, info, ref size);
                    if (n == uint.MaxValue || n == 0) continue;
                    if (Marshal.ReadInt16(info, 20) == 0x0D && Marshal.ReadInt16(info, 22) == 0x05) found.Add(list[i].Device);
                }
            }
            finally { Marshal.FreeHGlobal(info); }
            return found;
        }

        public static Pad Open(IntPtr device)
        {
            const uint RIDI_PREPARSEDDATA = 0x20000005;
            Pad pad = new Pad();
            uint size = 0;
            Native.GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size == 0) return pad;
            pad.Preparsed = Marshal.AllocHGlobal((int)size);   // kept for the life of the app
            if (Native.GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, pad.Preparsed, ref size) == uint.MaxValue) return pad;

            Native.HIDP_CAPS caps;
            if (Native.HidP_GetCaps(pad.Preparsed, out caps) != Native.HIDP_OK || caps.NumberInputValueCaps == 0) return pad;
            ushort count = caps.NumberInputValueCaps;
            Native.HIDP_VALUE_CAPS[] values = new Native.HIDP_VALUE_CAPS[count];
            if (Native.HidP_GetValueCaps(0, values, ref count, pad.Preparsed) != Native.HIDP_OK) return pad;

            SortedDictionary<ushort, Slot> found = new SortedDictionary<ushort, Slot>();
            for (int i = 0; i < count; i++)
            {
                Native.HIDP_VALUE_CAPS v = values[i];
                if (v.UsagePage != 1 || v.LinkCollection == 0 || v.LogicalMax <= v.LogicalMin) continue;
                if (v.Usage != 0x30 && v.Usage != 0x31) continue;
                Slot s;
                if (!found.TryGetValue(v.LinkCollection, out s)) { s = new Slot(); s.Link = v.LinkCollection; found[v.LinkCollection] = s; }
                if (v.Usage == 0x30) { s.MinX = v.LogicalMin; s.MaxX = v.LogicalMax; s.HasX = true; }
                else { s.MinY = v.LogicalMin; s.MaxY = v.LogicalMax; s.HasY = true; }
            }
            foreach (Slot s in found.Values) if (s.HasX && s.HasY) pad.Slots.Add(s);
            return pad;
        }

        // Returns true when a full frame of contacts has arrived (a frame may span several reports).
        public bool Read(IntPtr report, uint length)
        {
            if (Slots.Count == 0) return false;
            uint contacts;
            if (Native.HidP_GetUsageValue(0, 0x0D, 0, 0x54, out contacts, Preparsed, report, length) != Native.HIDP_OK) return false;
            ushort[] buttons = new ushort[16];
            uint pressed = 16;
            Clicked = Native.HidP_GetUsages(0, 0x09, 0, buttons, ref pressed, Preparsed, report, length) == Native.HIDP_OK && pressed > 0;
            if (contacts > 0) { Remaining = (int)contacts; Fingers = 0; }
            else if (Remaining == 0) { Fingers = 0; return true; }

            foreach (Slot s in Slots)
            {
                if (Remaining == 0) break;
                Remaining--;
                ushort[] usages = new ushort[16];
                uint n = 16;
                if (Native.HidP_GetUsages(0, 0x0D, s.Link, usages, ref n, Preparsed, report, length) != Native.HIDP_OK) continue;
                bool tip = false;
                for (int i = 0; i < n; i++) if (usages[i] == 0x42) tip = true;
                if (!tip) continue;
                uint x, y;
                if (Native.HidP_GetUsageValue(0, 1, s.Link, 0x30, out x, Preparsed, report, length) != Native.HIDP_OK) continue;
                if (Native.HidP_GetUsageValue(0, 1, s.Link, 0x31, out y, Preparsed, report, length) != Native.HIDP_OK) continue;
                if (Fingers == 0) { X = (x - s.MinX) / (s.MaxX - s.MinX); Y = (y - s.MinY) / (s.MaxY - s.MinY); }
                Fingers++;
            }
            return Remaining == 0;
        }
    }

    // Brightness goes through WMI, which can be slow, so it runs on its own thread.
    class Brightness
    {
        readonly object gate = new object();
        int pending;
        public event Action<int> Changed;   // new level, or -1 when the screen can't be controlled

        public Brightness()
        {
            Thread t = new Thread(Work);
            t.IsBackground = true;
            t.Start();
        }

        public void Add(int percent) { lock (gate) { pending += percent; Monitor.Pulse(gate); } }

        void Work()
        {
            int level = 0;
            DateTime last = DateTime.MinValue;
            while (true)
            {
                int delta;
                lock (gate) { while (pending == 0) Monitor.Wait(gate); delta = pending; pending = 0; }
                int result;
                try
                {
                    if ((DateTime.UtcNow - last).TotalSeconds > 2) level = Get();
                    level = Math.Max(0, Math.Min(100, level + delta));
                    Set(level);
                    last = DateTime.UtcNow;
                    result = level;
                    Log.Write("brightness set to {0}%", level);
                }
                catch (Exception e) { result = -1; Log.Write("brightness FAILED: {0}", e); }
                Action<int> h = Changed;
                if (h != null) h(result);
            }
        }

        static int Get()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
            using (ManagementObjectCollection all = s.Get())
                foreach (ManagementObject o in all) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            throw new InvalidOperationException("No controllable screen");
        }

        static void Set(int level)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
            using (ManagementObjectCollection all = s.Get())
            {
                bool any = false;
                foreach (ManagementObject o in all) using (o) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)level }); any = true; }
                if (!any) throw new InvalidOperationException("No screen accepts WmiSetBrightness");
            }
        }
    }

    // Seeks in the video or music that is open. Windows' media controls are tried first; if the player
    // doesn't offer seeking there, arrow keys are sent, but only when a browser or video player is the active window.
    public class Seeker
    {
        static readonly string[] Browsers = { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc" };
        static readonly string[] Players = { "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "mpv", "mpvnet", "potplayer", "potplayer64",
            "potplayermini", "potplayermini64", "kmplayer", "kmplayer64", "smplayer", "wmplayer", "microsoft.media.player" };

        readonly object gate = new object();
        int pending;
        object manager;
        Type managerType;
        string lastId;
        TimeSpan lastTarget;
        DateTime lastSeek = DateTime.MinValue;
        public event Action<TimeSpan, TimeSpan> Moved;   // new position, length

        public Seeker()
        {
            Thread t = new Thread(Work);
            t.IsBackground = true;
            t.Start();
        }

        public void Add(int steps) { lock (gate) { pending += steps; Monitor.Pulse(gate); } }

        void Work()
        {
            while (true)
            {
                int steps;
                lock (gate) { while (pending == 0) Monitor.Wait(gate); steps = pending; pending = 0; }
                try { Seek(steps); }
                catch (Exception e) { Log.Write("seek FAILED: {0}", e); }
            }
        }

        void Seek(int steps)
        {
            string app = ActiveApp();
            try { if (SeekMedia(steps, app)) return; }
            catch (Exception e) { manager = null; Log.Write("media controls FAILED: {0}", e); }

            if (!IsBrowser(app) && !IsPlayer(app)) { Log.Write("seek ignored: nothing to seek, active app is '{0}'", app); return; }
            byte key = steps > 0 ? (byte)0x27 : (byte)0x25, scan = steps > 0 ? (byte)0x4D : (byte)0x4B;
            for (int i = 0; i < Math.Abs(steps); i++)
            {
                Native.keybd_event(key, scan, 1, UIntPtr.Zero);
                Native.keybd_event(key, scan, 3, UIntPtr.Zero);
            }
            Log.Write("seek by arrow keys: steps={0} app={1}", steps, app);
        }

        static string ActiveApp()
        {
            uint id;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out id);
            try { using (Process p = Process.GetProcessById((int)id)) return p.ProcessName.ToLowerInvariant(); }
            catch (Exception) { return ""; }
        }

        public static bool IsBrowser(string app) { return Array.IndexOf(Browsers, app) >= 0; }
        public static bool IsPlayer(string app) { return Array.IndexOf(Players, app) >= 0; }

        // Which media session a slide is meant for: the active app's own, else the one Windows shows, else none (-1).
        public static int Choose(string app, string[] ids, int current, bool currentPlaying)
        {
            if (app == "") return current;
            string id = app;
            if (app == "firefox") id = "308046b0af4a39cb";
            if (app == "microsoft.media.player") id = "zunemusic";
            for (int i = 0; i < ids.Length; i++)
            {
                string s = ids[i].ToLowerInvariant();
                if (s.Contains(id) || s.Contains(app)) return i;
            }
            if (IsPlayer(app)) return -1;
            if (IsBrowser(app) && !currentPlaying) return -1;
            return current;
        }

        public static TimeSpan Target(TimeSpan from, int seconds, TimeSpan end)
        {
            double t = Math.Max(0, Math.Min(Math.Max(0, end.TotalSeconds - 1), from.TotalSeconds + seconds));
            return TimeSpan.FromSeconds(t);
        }

        // Windows' media API is reached by reflection, so the built-in compiler needs no extra files to build this.
        bool SeekMedia(int steps, string app)
        {
            if (manager == null)
            {
                managerType = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime", false);
                if (managerType == null) { Log.Write("media controls: not in this version of Windows"); return false; }
                manager = Await(managerType.GetMethod("RequestAsync").Invoke(null, null), managerType);
            }
            MethodInfo getCurrent = managerType.GetMethod("GetCurrentSession"), getAll = managerType.GetMethod("GetSessions");
            Type type = getCurrent.ReturnType;
            PropertyInfo idOf = type.GetProperty("SourceAppUserModelId");

            object list = getAll.Invoke(manager, null);
            int count = (int)typeof(IReadOnlyCollection<>).MakeGenericType(type).GetProperty("Count").GetValue(list, null);
            PropertyInfo item = typeof(IReadOnlyList<>).MakeGenericType(type).GetProperty("Item");
            object[] sessions = new object[count];
            string[] ids = new string[count];
            for (int i = 0; i < count; i++)
            {
                sessions[i] = item.GetValue(list, new object[] { i });
                ids[i] = (string)idOf.GetValue(sessions[i], null) ?? "";
            }
            object now = getCurrent.Invoke(manager, null);
            int current = now == null ? -1 : Array.IndexOf(ids, (string)idOf.GetValue(now, null) ?? "");
            bool currentPlaying = current >= 0 && IsPlaying(type, sessions[current]);
            int pick = Choose(app, ids, current, currentPlaying);
            Log.Write("media sessions: [{0}] active app={1} picked={2}", string.Join(", ", ids), app, pick < 0 ? "none" : ids[pick]);
            if (pick < 0) return false;

            object session = sessions[pick];
            MethodInfo getPlayback = type.GetMethod("GetPlaybackInfo"), getTimeline = type.GetMethod("GetTimelineProperties");
            object playback = getPlayback.Invoke(session, null);
            PropertyInfo controls = getPlayback.ReturnType.GetProperty("Controls");
            if (!(bool)controls.PropertyType.GetProperty("IsPlaybackPositionEnabled").GetValue(controls.GetValue(playback, null), null))
            {
                Log.Write("media controls: {0} doesn't offer seeking", ids[pick]);
                return false;
            }
            object rateValue = getPlayback.ReturnType.GetProperty("PlaybackRate").GetValue(playback, null);
            double rate = !IsPlaying(type, session) ? 0 : rateValue == null ? 1 : (double)rateValue;

            object line = getTimeline.Invoke(session, null);
            Type lineType = getTimeline.ReturnType;
            TimeSpan end = (TimeSpan)lineType.GetProperty("MaxSeekTime").GetValue(line, null);
            if (end <= TimeSpan.Zero) end = (TimeSpan)lineType.GetProperty("EndTime").GetValue(line, null);
            if (end <= TimeSpan.Zero) { Log.Write("media controls: {0} gives no length", ids[pick]); return false; }

            // Players report their position only now and then, so work out where it is now. Right after a seek, go on from its target.
            TimeSpan position = (TimeSpan)lineType.GetProperty("Position").GetValue(line, null);
            double age = (DateTimeOffset.UtcNow - (DateTimeOffset)lineType.GetProperty("LastUpdatedTime").GetValue(line, null)).TotalSeconds;
            double sinceSeek = (DateTime.UtcNow - lastSeek).TotalSeconds;
            if (lastId == ids[pick] && sinceSeek >= 0 && sinceSeek < 2) { position = lastTarget; age = sinceSeek; }
            if (age > 0 && age < 86400) position += TimeSpan.FromSeconds(age * rate);

            TimeSpan target = Target(position, steps * Settings.SeekSeconds, end);
            if (!(bool)Await(type.GetMethod("TryChangePlaybackPositionAsync").Invoke(session, new object[] { target.Ticks }), typeof(bool)))
            {
                Log.Write("media controls: {0} refused to seek", ids[pick]);
                return false;
            }
            lastId = ids[pick]; lastTarget = target; lastSeek = DateTime.UtcNow;
            Log.Write("seek by media controls: {0} from {1:0.0}s to {2:0.0}s of {3:0.0}s", ids[pick], position.TotalSeconds, target.TotalSeconds, end.TotalSeconds);
            Action<TimeSpan, TimeSpan> h = Moved;
            if (h != null) h(target, end);
            return true;
        }

        static bool IsPlaying(Type type, object session)
        {
            MethodInfo get = type.GetMethod("GetPlaybackInfo");
            return Convert.ToInt32(get.ReturnType.GetProperty("PlaybackStatus").GetValue(get.Invoke(session, null), null)) == 4;
        }

        // Waits for a Windows async call.
        static object Await(object operation, Type result)
        {
            Type extensions = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true);
            foreach (MethodInfo m in extensions.GetMethods())
            {
                if (m.Name != "AsTask" || !m.IsGenericMethodDefinition || m.GetGenericArguments().Length != 1) continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 1 || p[0].ParameterType.Name != "IAsyncOperation`1") continue;
                Task task = (Task)m.MakeGenericMethod(result).Invoke(null, new object[] { operation });
                if (!task.Wait(2000)) throw new TimeoutException("The media player did not answer");
                return typeof(Task<>).MakeGenericType(result).GetProperty("Result").GetValue(task, null);
            }
            throw new MissingMethodException("AsTask");
        }
    }

    // Small popup for brightness and seeking. Volume uses Windows' own popup.
    class Popup : Form
    {
        string text = "";
        double fill;   // 0..1, or negative for no bar
        readonly System.Windows.Forms.Timer hide = new System.Windows.Forms.Timer();

        public Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(32, 32, 36);
            Opacity = 0.94;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(Ui.Px(260), Ui.Px(56));
            DoubleBuffered = true;
            hide.Interval = 1200;
            hide.Tick += delegate { hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return p; }
        }

        public void Display(string newText, double newFill)
        {
            text = newText; fill = newFill;
            Rectangle a = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(a.Left + (a.Width - Width) / 2, a.Bottom - Height - Ui.Px(24));
            if (!Visible) Show();
            Invalidate();
            hide.Stop(); hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (Font f = Ui.Font(14, false)) e.Graphics.DrawString(text, f, Brushes.White, Ui.Px(14), Ui.Px(9));
            if (fill < 0) return;
            int bar = Width - Ui.Px(32);
            using (Brush b = new SolidBrush(Color.FromArgb(70, 70, 76))) e.Graphics.FillRectangle(b, Ui.Px(16), Ui.Px(38), bar, Ui.Px(5));
            using (Brush b = new SolidBrush(Ui.Accent)) e.Graphics.FillRectangle(b, Ui.Px(16), Ui.Px(38), (int)(bar * Math.Min(1, fill)), Ui.Px(5));
        }
    }

    // Colours, fonts and sizes shared by the windows. Sizes are for 100% display scaling.
    public static class Ui
    {
        public static float Scale = 1;
        public static readonly Color Paper = Color.FromArgb(246, 243, 238), Ink = Color.FromArgb(38, 36, 42), Soft = Color.FromArgb(108, 103, 112),
            Line = Color.FromArgb(222, 216, 207), Pad = Color.FromArgb(38, 36, 42), PadLine = Color.FromArgb(92, 88, 98), Accent = Color.FromArgb(255, 166, 64);

        public static void ReadScale() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f; }
        public static int Px(int n) { return (int)Math.Round(n * Scale); }
        public static Font Font(int px, bool bold) { return new Font("Segoe UI", px * Scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // A picture of the touchpad. Click an edge or corner to select it, or use the arrow keys.
    public class PadPicture : Control
    {
        public Spot Selected = Settings.Right;
        public event Action Picked;
        Spot hover;
        int fingers;
        double fingerX, fingerY;

        public PadPicture()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "Touchpad edges and corners. Use the arrow keys to choose one.";
        }

        public void ShowFinger(int count, double x, double y)
        {
            if (count == 0 && fingers == 0) return;
            fingers = count; fingerX = x; fingerY = y;
            Invalidate();
        }

        void Pick(Spot s) { Selected = s; Invalidate(); if (Picked != null) Picked(); }

        public Spot At(int x, int y)
        {
            int edge = Ui.Px(64);
            foreach (Spot c in Settings.All)
            {
                if (!c.Corner) continue;
                double w = Math.Max(Ui.Px(40), c.Share * Width), h = Math.Max(Ui.Px(40), c.Tall * Height);
                if ((IsLeft(c) ? x : Width - x) <= w && (IsTop(c) ? y : Height - y) <= h) return c;
            }
            int near = Math.Min(Math.Min(x, Width - x), Math.Min(y, Height - y));
            if (near > edge) return null;
            if (near == x) return Settings.Left;
            if (near == Width - x) return Settings.Right;
            return near == y ? Settings.Top : Settings.Bottom;
        }

        static bool IsLeft(Spot c) { return c == Settings.TopLeft || c == Settings.BottomLeft; }
        static bool IsTop(Spot c) { return c == Settings.TopLeft || c == Settings.TopRight; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Spot s = At(e.X, e.Y);
            if (s != hover) { hover = s; Cursor = s == null ? Cursors.Default : Cursors.Hand; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hover = null; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            Spot s = At(e.X, e.Y);
            if (s != null) Pick(s);
            base.OnMouseDown(e);
        }
        protected override bool IsInputKey(Keys key) { return (key >= Keys.Left && key <= Keys.Down) || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = e.KeyCode == Keys.Right || e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Left || e.KeyCode == Keys.Up ? -1 : 0;
            int n = Settings.All.Length;
            if (step != 0) Pick(Settings.All[(Array.IndexOf(Settings.All, Selected) + step + n) % n]);
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Paper);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            RectangleF body = new RectangleF(Ui.Px(2), Ui.Px(2), Width - Ui.Px(4), Height - Ui.Px(4));
            using (GraphicsPath shape = Ui.Round(body, Ui.Px(18)))
            {
                using (Brush b = new SolidBrush(Ui.Pad)) g.FillPath(b, shape);
                g.SetClip(shape);
                foreach (Spot s in Settings.All) if (s.Flat) Fill(g, s, body);
                foreach (Spot s in Settings.All) if (!s.Flat) Fill(g, s, body);
                g.ResetClip();
                if (Focused) using (Pen p = new Pen(Ui.Accent, Ui.Px(2))) g.DrawPath(p, shape);
            }
            using (Font f = Ui.Font(13, false)) using (Font strong = Ui.Font(13, true)) foreach (Spot s in Settings.All) Labels(g, s, body, s == Selected ? strong : f);

            string middle = hover != null ? hover.Title : fingers > 0 ? "" : "Click an edge or corner";
            using (Font f = Ui.Font(13, false)) using (Brush b = new SolidBrush(Color.FromArgb(150, 146, 158)))
                Center(g, middle, f, b, Width / 2f, Height / 2f);
            if (fingers == 1)
            {
                float r = Ui.Px(8), x = body.Left + (float)fingerX * body.Width, y = body.Top + (float)fingerY * body.Height;
                using (Brush b = new SolidBrush(Color.FromArgb(230, 255, 255, 255))) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
            }
        }

        void Fill(Graphics g, Spot s, RectangleF b)
        {
            Color c = s.On ? s == Selected ? Ui.Accent : Color.FromArgb(178, 116, 48) : s == Selected ? Color.FromArgb(128, 123, 136) : Color.FromArgb(62, 59, 68);
            if (s == hover && s != Selected) c = ControlPaint.Light(c, 0.3f);
            RectangleF z = Zone(s, b);
            using (Brush brush = new SolidBrush(c)) using (GraphicsPath shape = Ui.Round(z, Math.Min(Ui.Px(5), Math.Min(z.Width, z.Height) / 2))) g.FillPath(brush, shape);
            if (!s.Corner && s.Slide == "split")
                using (Pen p = new Pen(Ui.Pad, Ui.Px(4)))
                {
                    if (s.Flat) g.DrawLine(p, b.Left + b.Width / 2, z.Top, b.Left + b.Width / 2, z.Bottom);
                    else g.DrawLine(p, z.Left, b.Top + b.Height / 2, z.Right, b.Top + b.Height / 2);
                }
        }

        // Where a spot is drawn: the same area Gesture.SpotAt uses, less a small gap so neighbours stay apart.
        static RectangleF Zone(Spot s, RectangleF b)
        {
            float gap = Ui.Px(3), w = (float)s.Share * b.Width, h = (float)s.Tall * b.Height;
            if (s.Corner) return new RectangleF(IsLeft(s) ? b.Left : b.Right - w, IsTop(s) ? b.Top : b.Bottom - h, w, h);
            if (s.Flat)
            {
                bool top = s == Settings.Top;
                float from = b.Left + (float)(top ? Settings.TopLeft : Settings.BottomLeft).Share * b.Width + gap;
                float to = b.Right - (float)(top ? Settings.TopRight : Settings.BottomRight).Share * b.Width - gap;
                return new RectangleF(from, top ? b.Top : b.Bottom - h, to - from, h);
            }
            bool left = s == Settings.Left;
            float start = b.Top + (float)(left ? Settings.TopLeft : Settings.TopRight).Tall * b.Height + gap;
            float end = b.Bottom - (float)(left ? Settings.BottomLeft : Settings.BottomRight).Tall * b.Height - gap;
            return new RectangleF(left ? b.Left : b.Right - w, start, w, end - start);
        }

        void Labels(Graphics g, Spot s, RectangleF b, Font f)
        {
            Color c = s == Selected ? Color.White : s.On ? Color.FromArgb(214, 209, 220) : Color.FromArgb(140, 135, 148);
            float w = (float)s.Share * b.Width + Ui.Px(8), h = (float)s.Share * b.Height + Ui.Px(14);
            using (Brush brush = new SolidBrush(c))
            {
                if (s.Corner)
                {
                    if (!s.On && s != Selected) return;
                    bool isLeft = IsLeft(s), isTop = IsTop(s);
                    float y = (float)s.Tall * b.Height + Ui.Px(12);
                    float side = (float)(isLeft ? Settings.Left : Settings.Right).Share * b.Width + Ui.Px(8);
                    Beside(g, s.First.Label, f, brush, isLeft ? b.Left + side : b.Right - side, isTop ? b.Top + y : b.Bottom - y, isLeft);
                    return;
                }
                bool split = s.Slide == "split";
                string first = split ? s.First.Label : Choice.Find(Choice.Slides, s.Slide).Short, second = split ? s.Second.Label : "";
                if (s.Flat)
                {
                    float y = s == Settings.Top ? b.Top + h : b.Bottom - h;
                    if (!split) { Center(g, first, f, brush, Width / 2f, y); return; }
                    Center(g, first, f, brush, b.Left + b.Width * 0.32f, y); Center(g, second, f, brush, b.Left + b.Width * 0.68f, y);
                }
                else
                {
                    bool isLeft = s == Settings.Left;
                    float x = isLeft ? b.Left + w : b.Right - w;
                    if (!split) { Beside(g, first, f, brush, x, Height / 2f, isLeft); return; }
                    Beside(g, first, f, brush, x, b.Top + b.Height * 0.42f, isLeft); Beside(g, second, f, brush, x, b.Top + b.Height * 0.58f, isLeft);
                }
            }
        }

        static string Fit(string t) { return t.Length > 20 ? t.Substring(0, 19) + "\u2026" : t; }
        static void Center(Graphics g, string t, Font f, Brush b, float x, float y) { t = Fit(t); SizeF z = g.MeasureString(t, f); g.DrawString(t, f, b, x - z.Width / 2, y - z.Height / 2); }
        static void Beside(Graphics g, string t, Font f, Brush b, float x, float y, bool toRight) { t = Fit(t); SizeF z = g.MeasureString(t, f); g.DrawString(t, f, b, toRight ? x : x - z.Width, y - z.Height / 2); }
    }

    // A flat slider. Arrow keys work too.
    public class Slider : Control
    {
        int min, max, step, value;
        public event Action Changed;

        public Slider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.Slider;
        }

        public int Value { get { return value; } }
        public void Set(int low, int high, int stepSize, int now) { min = low; max = high; step = stepSize; value = now; Invalidate(); }

        void MoveTo(int v)
        {
            v = Math.Max(min, Math.Min(max, v));
            if (v == value) return;
            value = v; Invalidate();
            if (Changed != null) Changed();
        }
        void FromMouse(int x)
        {
            double share = (x - Ui.Px(8)) / (double)(Width - Ui.Px(16));
            MoveTo((int)Math.Round((min + share * (max - min)) / step) * step);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); FromMouse(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) FromMouse(e.X); base.OnMouseMove(e); }
        protected override bool IsInputKey(Keys key) { return (key >= Keys.Left && key <= Keys.Down) || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) MoveTo(value + step);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) MoveTo(value - step);
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float left = Ui.Px(8), wide = Width - Ui.Px(16), y = Height / 2f, r = Ui.Px(7), x = left + wide * (value - min) / Math.Max(1, max - min);
            using (Pen p = new Pen(Ui.Line, Ui.Px(4))) g.DrawLine(p, left, y, left + wide, y);
            using (Pen p = new Pen(Ui.Accent, Ui.Px(4))) g.DrawLine(p, left, y, x, y);
            using (Brush b = new SolidBrush(Ui.Ink)) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
            if (Focused) using (Pen p = new Pen(Ui.Accent, Ui.Px(2))) g.DrawEllipse(p, x - r - 1, y - r - 1, r * 2 + 2, r * 2 + 2);
        }
    }

    // Click it, then press the keys.
    public class ShortcutBox : TextBox
    {
        int combo;
        public event Action Changed;
        public ShortcutBox() { ReadOnly = true; BackColor = Color.White; }
        public int Combo { get { return combo; } }
        public void Set(int value) { combo = value; Text = combo == 0 ? "Click here, then press the keys" : Shortcut.Text(combo); }

        protected override bool ProcessCmdKey(ref Message m, Keys data)
        {
            Keys key = data & Keys.KeyCode;
            if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.ProcessKey) return true;
            if (key == Keys.Tab && (data & (Keys.Control | Keys.Alt)) == 0) return base.ProcessCmdKey(ref m, data);   // Tab still moves between controls
            Set((int)data | (combo & Shortcut.Win));
            if (Changed != null) Changed();
            return true;
        }
    }

    // One line: an action, plus what to open or which shortcut to press.
    class OnceRow
    {
        readonly Label caption;
        readonly ComboBox action = SettingsWindow.List(Choice.Onces);
        readonly TextBox path = new TextBox();
        readonly Button browse;
        readonly ShortcutBox keys = new ShortcutBox();
        readonly CheckBox win = new CheckBox();
        readonly Action changed;
        Once once;
        bool loading;

        public OnceRow(Control parent, int y, Action whenChanged)
        {
            changed = whenChanged;
            caption = SettingsWindow.Caption("", 13, false, Ui.Soft);
            browse = SettingsWindow.Flat("Browse...");
            win.Text = "Win"; win.AutoSize = true; win.FlatStyle = FlatStyle.Flat; win.ForeColor = Ui.Ink;
            path.BorderStyle = keys.BorderStyle = BorderStyle.FixedSingle;
            win.AccessibleName = "Add the Windows key";
            path.AccessibleName = "App, file, folder or website to open";
            keys.AccessibleName = "Shortcut to press";
            SettingsWindow.Place(caption, parent, 20, y + 5, 110, 22);
            SettingsWindow.Place(action, parent, 136, y, 206, 28);
            SettingsWindow.Place(path, parent, 354, y + 1, 166, 26);
            SettingsWindow.Place(browse, parent, 528, y, 84, 28);
            SettingsWindow.Place(keys, parent, 354, y + 1, 196, 26);
            SettingsWindow.Place(win, parent, 560, y + 3, 60, 24);
            action.SelectedIndexChanged += delegate
            {
                if (loading) return;
                once.Action = ((Choice)action.SelectedItem).Id; once.Target = "";
                Fill(); changed();
            };
            path.TextChanged += delegate { if (!loading) { once.Target = path.Text; changed(); } };
            browse.Click += delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Title = "Choose what to open";
                    d.Filter = "Apps and shortcuts|*.exe;*.lnk|All files|*.*";
                    d.DereferenceLinks = false;
                    if (d.ShowDialog(parent.FindForm()) == DialogResult.OK) path.Text = d.FileName;
                }
            };
            keys.Changed += SaveKeys;
            win.CheckedChanged += delegate { if (!loading) SaveKeys(); };
        }

        // Moves the whole line up or down.
        public void Shift(int y)
        {
            int by = Ui.Px(y) - action.Top;
            foreach (Control c in new Control[] { caption, action, path, browse, keys, win }) c.Top += by;
        }

        void SaveKeys()
        {
            if (loading || keys.Combo == 0) return;
            int combo = (keys.Combo & ~Shortcut.Win) | (win.Checked ? Shortcut.Win : 0);
            keys.Set(combo);
            once.Target = combo.ToString(CultureInfo.InvariantCulture);
            changed();
        }

        public void Show(string label, Once value) { once = value; caption.Text = label; action.AccessibleName = label; caption.Visible = action.Visible = true; Fill(); }
        public void Hide() { caption.Visible = action.Visible = path.Visible = browse.Visible = keys.Visible = win.Visible = false; }

        void Fill()
        {
            loading = true;
            action.SelectedItem = Choice.Find(Choice.Onces, once.Action);
            path.Visible = browse.Visible = once.Action == "open";
            keys.Visible = win.Visible = once.Action == "keys";
            path.Text = once.Action == "open" ? once.Target : "";
            int combo = once.Action == "keys" ? Shortcut.Parse(once.Target) : 0;
            keys.Set(combo); win.Checked = (combo & Shortcut.Win) != 0;
            loading = false;
        }
    }

    // Pick a spot on the touchpad picture, then choose what it does. Changes apply at once and are saved.
    public class SettingsWindow : Form
    {
        readonly PadPicture picture = new PadPicture();
        readonly Panel card = new Panel();
        readonly Label title = Caption("", 18, true, Ui.Ink), how = Caption("", 13, false, Ui.Soft), slideCaption = Caption("Slide to control", 13, false, Ui.Soft),
            widthCaption = Caption("", 13, false, Ui.Soft), sensitivityCaption = Caption("", 13, false, Ui.Soft);
        readonly ComboBox slide = List(Choice.Slides);
        readonly OnceRow first, second;
        readonly Slider width = new Slider(), sensitivity = new Slider();
        bool loading;

        public SettingsWindow()
        {
            Text = "TouchEdge";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ui.Paper;
            Font = Ui.Font(13, false);
            ClientSize = new Size(Ui.Px(680), Ui.Px(552));

            Place(picture, this, 80, 18, 520, 252);
            card.BackColor = Color.White;
            Place(card, this, 24, 288, 632, 212);
            card.Paint += delegate(object o, PaintEventArgs e) { using (Pen p = new Pen(Ui.Line)) e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1); };
            Place(title, card, 20, 12, 240, 28);
            how.TextAlign = ContentAlignment.MiddleRight;
            Place(how, card, 262, 14, 350, 24);
            Place(slideCaption, card, 20, 53, 110, 22);
            slide.AccessibleName = "Slide to control";
            Place(slide, card, 136, 48, 206, 28);
            first = new OnceRow(card, 84, Changed);
            second = new OnceRow(card, 120, Changed);
            Place(widthCaption, card, 20, 169, 110, 22);
            width.AccessibleName = "Size"; width.BackColor = Color.White;
            Place(width, card, 130, 166, 170, 26);
            Place(sensitivityCaption, card, 326, 169, 124, 22);
            sensitivity.AccessibleName = "Sensitivity"; sensitivity.BackColor = Color.White;
            Place(sensitivity, card, 450, 166, 166, 26);

            Label saved = Caption("Changes are saved as you make them.", 13, false, Ui.Soft);
            Place(saved, this, 24, 518, 300, 22);
            Button one = Flat("Reset this one"), all = Flat("Reset all");
            Place(one, this, 432, 512, 124, 28);
            Place(all, this, 566, 512, 90, 28);
            one.Click += delegate { picture.Selected.Reset(); Settings.Save(); ShowSpot(); };
            all.Click += delegate
            {
                if (MessageBox.Show(this, "Put every edge and corner back to its original setting?", "TouchEdge", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                foreach (Spot s in Settings.All) s.Reset();
                Settings.Save(); ShowSpot();
            };

            picture.Picked += ShowSpot;
            slide.SelectedIndexChanged += delegate { if (!loading) { picture.Selected.Slide = ((Choice)slide.SelectedItem).Id; Changed(); ShowSpot(); } };
            width.Changed += delegate { picture.Selected.Width = width.Value; Changed(); };
            sensitivity.Changed += delegate { picture.Selected.Sensitivity = sensitivity.Value; Changed(); };
            ShowSpot();
        }

        public void ShowFinger(int fingers, double x, double y) { picture.ShowFinger(fingers, x, y); }
        public void Select(Spot s) { picture.Selected = s; ShowSpot(); }

        void Changed() { Settings.Save(); Captions(); picture.Invalidate(); }

        void Captions()
        {
            Spot s = picture.Selected;
            widthCaption.Text = "Size  " + s.Width + "%";
            sensitivityCaption.Text = "Sensitivity  " + s.Sensitivity + "%";
        }

        public void ShowSpot()
        {
            Spot s = picture.Selected;
            loading = true;
            title.Text = s.Title;
            bool split = !s.Corner && s.Slide == "split";
            how.Text = s.Corner ? "Hold one finger still for half a second" : split ? "Slide along one half, in either direction"
                : s.Flat ? "Slide left or right along the edge" : "Slide up or down along the edge";
            slideCaption.Visible = slide.Visible = sensitivity.Visible = sensitivityCaption.Visible = !s.Corner;
            if (!s.Corner) slide.SelectedItem = Choice.Find(Choice.Slides, s.Slide);
            first.Shift(s.Corner ? 48 : 84);
            if (s.Corner) first.Show("Hold to", s.First); else if (split) first.Show(s.Flat ? "Left half" : "Upper half", s.First); else first.Hide();
            if (split) second.Show(s.Flat ? "Right half" : "Lower half", s.Second); else second.Hide();
            width.Set(s.MinWidth, s.MaxWidth, 1, s.Width);
            sensitivity.Set(Settings.MinSensitivity, Settings.MaxSensitivity, 5, s.Sensitivity);
            Captions();
            loading = false;
            picture.Invalidate();
        }

        internal static Label Caption(string text, int px, bool bold, Color color)
        {
            Label l = new Label();
            l.Text = text; l.Font = Ui.Font(px, bold); l.ForeColor = color;
            return l;
        }
        internal static ComboBox List(Choice[] choices)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList; c.FlatStyle = FlatStyle.Flat; c.BackColor = Ui.Paper; c.ForeColor = Ui.Ink;
            c.MaxDropDownItems = 12;
            c.Items.AddRange(choices);
            return c;
        }
        internal static Button Flat(string text)
        {
            Button b = new Button();
            b.Text = text; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Ui.Line; b.BackColor = Color.White; b.ForeColor = Ui.Ink;
            return b;
        }
        internal static void Place(Control c, Control parent, int x, int y, int w, int h)
        {
            c.SetBounds(Ui.Px(x), Ui.Px(y), Ui.Px(w), Ui.Px(h));
            parent.Controls.Add(c);
        }
    }

    class App : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly Gesture gesture = new Gesture();
        readonly Dictionary<IntPtr, Pad> pads = new Dictionary<IntPtr, Pad>();
        readonly Brightness brightness = new Brightness();
        readonly Seeker seeker = new Seeker();
        readonly Popup popup = new Popup();
        SettingsWindow settings;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer();
        bool paused, frozen, seenPad;
        Native.RECT hold;
        readonly System.Windows.Forms.Timer corner = new System.Windows.Forms.Timer();

        public App()
        {
            ShowInTaskbar = false;
            IntPtr force = popup.Handle;   // create it on the UI thread
            brightness.Changed += delegate(int v) { ShowPopup(v < 0 ? "Brightness not available here" : "Brightness  " + v + "%", v / 100.0); };
            seeker.Moved += delegate(TimeSpan at, TimeSpan end) { ShowPopup(Clock(at) + " / " + Clock(end), at.TotalSeconds / end.TotalSeconds); };

            // If reports stop mid-slide, always give the pointer back.
            watchdog.Interval = 1000;
            watchdog.Tick += delegate { watchdog.Stop(); Log.Write("watchdog: reports stopped, pointer released"); gesture.Frame(0, 0, 0); Freeze(false); corner.Stop(); };
            corner.Interval = Settings.HoldMs;
            corner.Tick += delegate { corner.Stop(); Spot held = gesture.TakeHold(); Freeze(false); if (held != null) Do(held.First, held); };

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem pause = new ToolStripMenuItem("Pause");
            pause.Click += delegate { paused = !paused; pause.Checked = paused; gesture.Reset(); Freeze(false); corner.Stop(); };
            ToolStripMenuItem swap = new ToolStripMenuItem("Swap sides");
            swap.Click += delegate { Settings.Swap(); Settings.Save(); gesture.Reset(); Freeze(false); if (settings != null) settings.ShowSpot(); };
            ToolStripMenuItem boot = new ToolStripMenuItem("Start with Windows");
            boot.Checked = StartsWithWindows();
            boot.Click += delegate { SetStartup(!boot.Checked); boot.Checked = StartsWithWindows(); };
            ToolStripMenuItem status = new ToolStripMenuItem();
            status.Enabled = false;
            menu.Opening += delegate { status.Text = seenPad ? "Touchpad detected" : "No Precision Touchpad input yet"; };
            menu.Items.Add(status);
            menu.Items.Add(pause); menu.Items.Add(swap); menu.Items.Add(boot);
            menu.Items.Add("Settings...", null, delegate { OpenSettings(); });
            menu.Items.Add("Exit", null, delegate { Freeze(false); tray.Visible = false; Application.Exit(); });
            status.Text = "TouchEdge";

            tray.Icon = MakeIcon();
            tray.Text = "TouchEdge";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenSettings(); };
            tray.Visible = true;

            if (Log.On) LogPads();

            Native.RAWINPUTDEVICE d = new Native.RAWINPUTDEVICE();
            d.UsagePage = 0x0D; d.Usage = 0x05; d.Flags = 0x100; d.Target = Handle;   // 0x100: receive in background
            if (!Native.RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
                tray.ShowBalloonTip(4000, "TouchEdge", "Could not listen to the touchpad.", ToolTipIcon.Error);
            else if (Log.On)
                tray.ShowBalloonTip(4000, "TouchEdge debug mode", "Logging to " + Log.FilePath, ToolTipIcon.Info);
            else
                tray.ShowBalloonTip(3000, "TouchEdge is running", "Slide along the touchpad edges. Double-click this icon to choose what they do.", ToolTipIcon.Info);
        }

        void ShowPopup(string text, double fill)
        {
            try { popup.BeginInvoke(new Action(delegate { popup.Display(text, fill); })); } catch (InvalidOperationException) { }
        }

        static string Clock(TimeSpan t) { return t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"); }

        void OpenSettings()
        {
            if (settings == null)
            {
                settings = new SettingsWindow();
                settings.Icon = tray.Icon;
                settings.FormClosed += delegate { settings = null; };
                settings.Show();
            }
            settings.Activate();
        }

        void LogPads()
        {
            List<IntPtr> found = Pad.Find();
            Log.Write(found.Count == 0 ? "NO PRECISION TOUCHPAD FOUND" : "Precision Touchpads found: " + found.Count);
            foreach (IntPtr device in found)
            {
                Pad pad = Pad.Open(device);
                pads[device] = pad;
                Log.Write("touchpad {0}: {1} contact slots per report", device, pad.Slots.Count);
                foreach (Slot s in pad.Slots) Log.Write("  slot {0}: x {1}..{2}, y {3}..{4}", s.Link, s.MinX, s.MaxX, s.MinY, s.MaxY);
            }
        }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_INPUT && !paused) OnRaw(m.LParam);
            base.WndProc(ref m);
        }

        void OnRaw(IntPtr handle)
        {
            uint head = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
            uint size = 0;
            Native.GetRawInputData(handle, 0x10000003, IntPtr.Zero, ref size, head);
            if (size <= head + 8) return;
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.GetRawInputData(handle, 0x10000003, buffer, ref size, head) != size) return;
                Native.RAWINPUTHEADER h = (Native.RAWINPUTHEADER)Marshal.PtrToStructure(buffer, typeof(Native.RAWINPUTHEADER));
                if (h.Type != 2) return;
                int length = Marshal.ReadInt32(buffer, (int)head);
                int count = Marshal.ReadInt32(buffer, (int)head + 4);
                if (length <= 0 || count <= 0 || head + 8 + (long)length * count > size) return;
                Pad pad;
                if (!pads.TryGetValue(h.Device, out pad)) { pad = Pad.Open(h.Device); pads[h.Device] = pad; }
                for (int i = 0; i < count; i++)
                    if (pad.Read(new IntPtr(buffer.ToInt64() + head + 8 + (long)i * length), (uint)length)) Apply(pad);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        void Apply(Pad pad)
        {
            seenPad = true;
            int steps = gesture.Frame(pad.Fingers, pad.X, pad.Y, pad.Clicked);
            Freeze(gesture.Active != null);
            if (gesture.Corner == null) corner.Stop(); else if (!corner.Enabled) corner.Start();
            if (settings != null) settings.ShowFinger(pad.Fingers, pad.X, pad.Y);
            if (Log.On)
            {
                Point p = Cursor.Position;
                Log.Write("fingers={0} x={1:0.000} y={2:0.000} edge={3} corner={9} sliding={4} steps={5} pointer={6},{7} click={8}",
                    pad.Fingers, pad.Fingers > 0 ? pad.X : 0, pad.Fingers > 0 ? pad.Y : 0, gesture.Active == null ? "none" : gesture.Active.Name, gesture.Sliding ? 1 : 0, steps, p.X, p.Y, pad.Clicked ? 1 : 0, gesture.Corner == null ? "none" : gesture.Corner.Name);
            }
            if (steps == 0) return;
            Spot edge = gesture.Active;
            if (edge.Slide == "split") Do(steps < 0 ? edge.First : edge.Second, edge);
            else Slide(edge, steps);
        }

        void Slide(Spot edge, int steps)
        {
            int times = Math.Abs(steps);
            bool up = steps > 0;
            switch (edge.Slide)
            {
                case "volume": Press(up ? 0xAF : 0xAE, times); break;
                case "brightness": brightness.Add(steps * 5); break;
                case "seek": seeker.Add(steps); break;
                case "scroll": Native.mouse_event(edge.Flat ? 0x1000u : 0x0800u, 0, 0, steps * 40, UIntPtr.Zero); break;
                case "zoom":
                    Native.keybd_event(0x11, 0x1D, 0, UIntPtr.Zero);
                    Native.mouse_event(0x0800u, 0, 0, steps * 120, UIntPtr.Zero);
                    Native.keybd_event(0x11, 0x1D, 2, UIntPtr.Zero);
                    break;
                case "tabs": Press((int)(Keys.Control | Keys.Tab | (up ? 0 : Keys.Shift)), times); break;
                case "desktops": Press(Shortcut.Win | (int)(Keys.Control | (up ? Keys.Right : Keys.Left)), times); break;
            }
        }

        void Do(Once once, Spot spot)
        {
            Log.Write("action: {0} from {1}", once.Action, spot.Name);
            switch (once.Action)
            {
                case "previous": Press(0xB1, 1); break;
                case "next": Press(0xB0, 1); break;
                case "playpause": Press(0xB3, 1); break;
                case "mute": Press(0xAD, 1); break;
                case "screenshot": Press(Shortcut.Win | (int)(Keys.Shift | Keys.S), 1); break;
                case "desktop": Press(Shortcut.Win | (int)Keys.D, 1); break;
                case "lock": Native.LockWorkStation(); break;
                case "keys":
                    int combo = Shortcut.Parse(once.Target);
                    if (combo == 0) ShowPopup("No shortcut chosen yet", -1); else Press(combo, 1);
                    break;
                case "open":
                    string target = once.Target;
                    if (target.Trim() == "") { ShowPopup("Nothing chosen to open yet", -1); break; }
                    // On its own thread, so a slow app or drive can't hold up the touchpad.
                    Thread t = new Thread(delegate()
                    {
                        try { Opener.Open(target); }
                        catch (Exception e) { Log.Write("open FAILED: {0}", e.Message); ShowPopup("Couldn't open " + Opener.Label(target), -1); }
                    });
                    t.SetApartmentState(ApartmentState.STA);
                    t.IsBackground = true;
                    t.Start();
                    break;
            }
        }

        static void Press(int combo, int times) { for (int i = 0; i < times; i++) Shortcut.Press(combo); }

        void Freeze(bool on)
        {
            if (on)
            {
                watchdog.Stop(); watchdog.Start();
                if (!frozen)
                {
                    Point p = Cursor.Position;
                    hold.Left = p.X; hold.Top = p.Y; hold.Right = p.X + 1; hold.Bottom = p.Y + 1;
                    frozen = true;
                }
                Native.ClipCursor(ref hold);   // every frame: Windows can drop the clip when another window takes focus
            }
            else if (frozen) { watchdog.Stop(); Native.UnclipCursor(IntPtr.Zero); frozen = false; }
        }

        static bool StartsWithWindows()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("TouchEdge") != null;
        }
        static void SetStartup(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue("TouchEdge", "\"" + Application.ExecutablePath + "\""); else k.DeleteValue("TouchEdge", false);
        }

        static Icon MakeIcon()
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(40, 40, 46));
                    g.FillRectangle(Brushes.Orange, 3, 6, 5, 20);
                    g.FillRectangle(Brushes.DeepSkyBlue, 24, 6, 5, 20);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (Mutex one = new Mutex(true, "TouchEdge.SingleInstance", out first))
            {
                bool debug = Array.IndexOf(args, "--debug") >= 0;
                if (!first)
                {
                    if (debug) MessageBox.Show("TouchEdge is already running. Exit it from the tray, then start debug mode again.", "TouchEdge");
                    return;
                }
                Native.SetProcessDPIAware();
                Ui.ReadScale();
                Application.EnableVisualStyles();
                Settings.Load();
                if (debug) Log.Open();
                Application.Run(new App());
            }
        }
    }
}
