using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("IcarKick")]
[assembly: AssemblyProduct("IcarKick")]
[assembly: AssemblyCompany("icarfish")]
[assembly: AssemblyCopyright("Copyright (c) 2026 icarfish")]
[assembly: AssemblyDescription("Kicks silent Bluetooth headphones back to life")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

class Bt
{
    [StructLayout(LayoutKind.Sequential)]
    struct Search
    {
        public int size, authenticated, remembered, unknown, connected, inquiry;
        public byte timeout;
        public IntPtr radio;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Device
    {
        public int size;
        public ulong address;
        public uint deviceClass;
        public int connected, remembered, authenticated;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] times;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string name;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RadioParams { public int size; }

    [DllImport("bthprops.cpl")] static extern IntPtr BluetoothFindFirstRadio(ref RadioParams p, out IntPtr radio);
    [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)] static extern IntPtr BluetoothFindFirstDevice(ref Search p, ref Device d);
    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)] static extern bool BluetoothFindNextDevice(IntPtr find, ref Device d);
    [DllImport("bthprops.cpl")] static extern bool BluetoothFindDeviceClose(IntPtr find);
    [DllImport("bthprops.cpl")] static extern uint BluetoothSetServiceState(IntPtr radio, ref Device d, ref Guid service, uint flags);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    public static List<Device> Paired()
    {
        var list = new List<Device>();
        var p = new Search { size = Marshal.SizeOf(typeof(Search)), authenticated = 1, remembered = 1, connected = 1 };
        var d = new Device { size = Marshal.SizeOf(typeof(Device)) };
        IntPtr find = BluetoothFindFirstDevice(ref p, ref d);
        if (find == IntPtr.Zero) return list;
        do list.Add(d); while (BluetoothFindNextDevice(find, ref d));
        BluetoothFindDeviceClose(find);
        return list;
    }

    public static uint Restart(Device d)
    {
        var rp = new RadioParams { size = 4 };
        IntPtr radio;
        IntPtr find = BluetoothFindFirstRadio(ref rp, out radio);
        if (find == IntPtr.Zero) return 1168;
        BluetoothFindRadioClose(find);
        Guid sink = new Guid("0000110b-0000-1000-8000-00805f9b34fb");
        BluetoothSetServiceState(radio, ref d, ref sink, 0);
        Thread.Sleep(1500);
        uint result = 1;
        for (int i = 0; i < 4 && result != 0; i++)
        {
            result = BluetoothSetServiceState(radio, ref d, ref sink, 1);
            if (result != 0) Thread.Sleep(1500);
        }
        CloseHandle(radio);
        return result;
    }
}

class Audio
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort mid, pid;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public uint formats;
        public ushort channels, reserved;
        public uint support;
    }

    [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCaps(IntPtr id, ref Caps caps, int size);
    [DllImport("winmm.dll")] static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    static GCHandle pin;

    public static bool Present(string device)
    {
        int count = waveOutGetNumDevs();
        for (int i = 0; i < count; i++)
        {
            var c = new Caps();
            if (waveOutGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(Caps))) == 0 &&
                c.name.IndexOf(device, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    public static void KeepAwake(bool on)
    {
        PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        if (!on) return;
        if (!pin.IsAllocated) pin = GCHandle.Alloc(Wave(), GCHandleType.Pinned);
        PlaySound(pin.AddrOfPinnedObject(), IntPtr.Zero, 0x000F);
    }

    static byte[] Wave()
    {
        int rate = 48000, bytes = rate * 4 * 10;
        var stream = new MemoryStream(bytes + 44);
        var w = new BinaryWriter(stream);
        w.Write("RIFF".ToCharArray()); w.Write(36 + bytes); w.Write("WAVEfmt ".ToCharArray());
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4);
        w.Write((short)4); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(bytes);
        var random = new Random();
        for (int i = 0; i < bytes / 2; i++) w.Write((short)(random.Next(3) - 1));
        return stream.ToArray();
    }
}

class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class Enumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpoint
    {
        [PreserveSig] int Register(IntPtr client);
        [PreserveSig] int Unregister(IntPtr client);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetLevel(float db, ref Guid context);
        [PreserveSig] int SetScalar(float level, ref Guid context);
        [PreserveSig] int GetLevel(out float db);
        [PreserveSig] int GetScalar(out float level);
    }

    public static void Nudge()
    {
        var enumerator = (IEnumerator)new Enumerator();
        IDevice device;
        Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out device));
        Guid id = typeof(IEndpoint).GUID, context = Guid.Empty;
        object result;
        Marshal.ThrowExceptionForHR(device.Activate(ref id, 23, IntPtr.Zero, out result));
        var endpoint = (IEndpoint)result;
        float level;
        Marshal.ThrowExceptionForHR(endpoint.GetScalar(out level));
        endpoint.SetScalar(level > 0.97f ? level - 0.02f : level + 0.02f, ref context);
        Thread.Sleep(80);
        endpoint.SetScalar(level, ref context);
        Marshal.ReleaseComObject(endpoint);
        Marshal.ReleaseComObject(device);
        Marshal.ReleaseComObject(enumerator);
    }
}

class Player : Form
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    static readonly Color Body = Color.FromArgb(58, 60, 82);
    static readonly Color Face = Color.FromArgb(148, 152, 170);
    static readonly Color Green = Color.FromArgb(0, 232, 0);
    static readonly Color Amber = Color.FromArgb(230, 190, 90);

    Label clock, marquee, stats, awakeLamp, autoLamp;
    ComboBox devices;
    List<Bt.Device> paired = new List<Bt.Device>();
    bool awake = true, auto = true, busy, wasPresent;
    int drops, kicks, missing, failures, offset, ticks;
    DateTime lastNudge = DateTime.MinValue;
    DateTime since = DateTime.Now, nextAuto = DateTime.Now;
    string message = "READY";
    System.Windows.Forms.Timer scroll = new System.Windows.Forms.Timer { Interval = 180 };
    System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 2000 };
    string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "IcarKick.log");
    string pickPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "IcarKick.txt");

    public Player()
    {
        Text = "IcarKick";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(412, 174);
        BackColor = Body;
        AutoScaleMode = AutoScaleMode.None;

        var bar = Put(new Label { Text = "═════════════  I C A R K I C K  ═════════════", ForeColor = Amber, BackColor = Color.FromArgb(30, 30, 48), Font = Mono(12, true), TextAlign = ContentAlignment.MiddleCenter }, 4, 4, 362, 18);
        bar.MouseDown += Drag;
        MouseDown += Drag;
        Small("-", 368).Click += delegate { WindowState = FormWindowState.Minimized; };
        Small("x", 389).Click += delegate { Close(); };

        var screen = new Panel { BorderStyle = BorderStyle.Fixed3D, BackColor = Color.Black };
        Put(screen, 8, 28, 396, 66);
        clock = Lcd(screen, 6, 3, 114, 34, 24, true);
        marquee = Lcd(screen, 124, 10, 264, 20, 15, true);
        stats = Lcd(screen, 8, 40, 380, 16, 11, false);

        devices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Popup, BackColor = Color.Black, ForeColor = Green, Font = Mono(13, false) };
        Put(devices, 8, 102, 396, 22);
        devices.SelectedIndexChanged += delegate { since = DateTime.Now; wasPresent = false; missing = 0; failures = 0; };

        Button("KICK", 8, 134, 130, 32, delegate { Press("MANUAL KICK"); });
        awakeLamp = Lamp(152, 143);
        Button("AWAKE", 168, 134, 100, 32, delegate { awake = !awake; Safe(delegate { Audio.KeepAwake(awake); }); Lamps(); });
        autoLamp = Lamp(284, 143);
        Button("AUTO-FIX", 300, 134, 104, 32, delegate { auto = !auto; failures = 0; Lamps(); });
        Lamps();

        scroll.Tick += delegate { Paint_(); };
        watch.Tick += delegate { Watch(); };
        Load += delegate { Start(); };
        FormClosing += delegate { Safe(delegate { Audio.KeepAwake(false); }); };
    }

    void Start()
    {
        Safe(delegate
        {
            paired = Bt.Paired();
            foreach (var d in paired) devices.Items.Add(d.name);
            string last = File.Exists(pickPath) ? File.ReadAllText(pickPath).Trim() : "";
            int pick = paired.FindIndex(d => d.name == last);
            if (pick < 0) pick = paired.FindIndex(d => IsAudio(d) && d.connected != 0);
            if (pick < 0) pick = paired.FindIndex(IsAudio);
            if (pick < 0 && paired.Count > 0) pick = 0;
            devices.SelectedIndex = pick;
        });
        devices.SelectionChangeCommitted += delegate { Safe(delegate { File.WriteAllText(pickPath, devices.Text); }); };
        if (paired.Count == 0) message = "NO PAIRED BLUETOOTH DEVICES FOUND";
        Safe(delegate { Audio.KeepAwake(true); });
        Safe(delegate { if (!RegisterHotKey(Handle, 1, 3, (uint)Keys.K)) message = "CTRL+ALT+K IS TAKEN"; });
        scroll.Start();
        watch.Start();
        Paint_();
    }

    static bool IsAudio(Bt.Device d)
    {
        return (d.deviceClass >> 8 & 0x1F) == 4;
    }

    void Watch()
    {
        if (busy || devices.SelectedIndex < 0) return;
        bool present = false;
        Safe(delegate { present = Audio.Present(devices.Text); });
        if (present)
        {
            if (!wasPresent) { since = DateTime.Now; message = devices.Text.ToUpper() + " CONNECTED - CTRL+ALT+K KICKS"; Safe(delegate { Audio.KeepAwake(awake); }); }
            wasPresent = true; missing = 0; failures = 0;
            if (awake && ++ticks % 5 == 0) Safe(delegate { Volume.Nudge(); });
            return;
        }
        if (wasPresent) { drops++; Log("DROP after " + clock.Text); }
        wasPresent = false;
        message = devices.Text.ToUpper() + " HAS NO AUDIO DEVICE";
        if (auto && ++missing >= 2 && DateTime.Now >= nextAuto) Kick("AUTO-FIX");
    }

    void Press(string why)
    {
        if (busy) return;
        bool again = (DateTime.Now - lastNudge).TotalSeconds < 20;
        lastNudge = DateTime.Now;
        if (again || !wasPresent) { Kick(why); return; }
        message = "VOLUME NUDGED - PRESS AGAIN TO RESTART LINK";
        Log(why + " (nudge)");
        Safe(delegate { Volume.Nudge(); });
    }

    void Kick(string why)
    {
        if (busy || devices.SelectedIndex < 0) return;
        busy = true; kicks++;
        var device = paired[devices.SelectedIndex];
        message = why + " - RESTARTING AUDIO LINK";
        Safe(delegate { Audio.KeepAwake(false); });
        Log(why);
        new Thread(delegate()
        {
            uint result = 1;
            try { result = Bt.Restart(device); } catch (Exception e) { Log(e.Message); }
            Thread.Sleep(2500);
            BeginInvoke((MethodInvoker)delegate
            {
                busy = false; missing = 0; wasPresent = false;
                failures++;
                nextAuto = DateTime.Now.AddSeconds(failures < 3 ? 15 : failures < 6 ? 60 : 300);
                message = result == 0 ? "LINK RESTARTED" : "FAILED (CODE " + result + ") - CASE OPEN? TRY RUN AS ADMIN";
                Log("result " + result);
                Safe(delegate { Audio.KeepAwake(awake); });
            });
        }) { IsBackground = true }.Start();
    }

    void Paint_()
    {
        var t = wasPresent ? DateTime.Now - since : TimeSpan.Zero;
        clock.Text = ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00");
        string tape = message + "  ***  ";
        offset = (offset + 1) % tape.Length;
        marquee.Text = (tape + tape + tape + tape).Substring(offset, 29);
        stats.Text = "DROPS " + drops.ToString("000") + "   KICKS " + kicks.ToString("000") + "   " + (busy ? "BUSY" : wasPresent ? "PLAY" : "STOP");
    }

    void Lamps()
    {
        awakeLamp.BackColor = awake ? Green : Color.FromArgb(0, 50, 0);
        autoLamp.BackColor = auto ? Green : Color.FromArgb(0, 50, 0);
    }

    void Log(string line)
    {
        Safe(delegate { File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine); });
    }

    void Safe(Action action)
    {
        try { action(); } catch (Exception e) { message = e.Message.ToUpper(); }
    }

    void Drag(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Safe(delegate { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312) Press("HOTKEY");
        base.WndProc(ref m);
    }

    static Font Mono(int pixels, bool bold)
    {
        return new Font("Lucida Console", pixels, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    T Put<T>(T c, int x, int y, int w, int h) where T : Control
    {
        c.SetBounds(x, y, w, h);
        Controls.Add(c);
        return c;
    }

    Label Lcd(Control parent, int x, int y, int w, int h, int size, bool bold)
    {
        var label = new Label { ForeColor = Green, Font = Mono(size, bold), UseMnemonic = false };
        label.SetBounds(x, y, w, h);
        parent.Controls.Add(label);
        return label;
    }

    Label Small(string text, int x)
    {
        return Put(new Label { Text = text, BackColor = Face, ForeColor = Color.Black, BorderStyle = BorderStyle.Fixed3D, Font = Mono(12, true), TextAlign = ContentAlignment.MiddleCenter }, x, 4, 19, 18);
    }

    Label Lamp(int x, int y)
    {
        return Put(new Label { BorderStyle = BorderStyle.Fixed3D }, x, y, 12, 14);
    }

    void Button(string text, int x, int y, int w, int h, EventHandler click)
    {
        var b = new Button { Text = text, BackColor = Face, ForeColor = Color.Black, FlatStyle = FlatStyle.Standard, Font = Mono(14, true), TabStop = false, Padding = Padding.Empty, TextAlign = ContentAlignment.MiddleCenter };
        b.Click += click;
        Put(b, x, y, w, h);
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using (var only = new Mutex(true, "IcarKick", out first))
            if (first) Application.Run(new Player());
    }
}
