using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameApp.Core;

/// <summary>What the controllers ask for, the same whichever kind they are.</summary>
[Flags]
public enum PadButtons
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    /// <summary>A on Xbox, cross on PlayStation.</summary>
    Accept = 1 << 4,
    /// <summary>B, circle.</summary>
    Back = 1 << 5,
    /// <summary>Y, triangle.</summary>
    Favorite = 1 << 6,
    /// <summary>X, square.</summary>
    Extra = 1 << 7,
    /// <summary>LB, L1.</summary>
    PreviousPlace = 1 << 8,
    /// <summary>RB, R1.</summary>
    NextPlace = 1 << 9,
    /// <summary>LT, L2.</summary>
    JumpBack = 1 << 10,
    /// <summary>RT, R2.</summary>
    JumpAhead = 1 << 11,
    /// <summary>Menu or Options.</summary>
    Menu = 1 << 12,
}

/// <summary>
/// Every connected controller, read together as one. Xbox controllers and those that act like them come through
/// XInput; PlayStation controllers are read straight from the device, wired or Bluetooth. Reads nothing until asked.
/// </summary>
public sealed class Pads : IDisposable
{
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);

    private readonly bool[] _xboxConnected = new bool[4];
    private readonly List<PlayStationPad> _playStation = [];
    private DateTime _nextLook;
    private bool _looking;

    /// <summary>A controller answered lately, so it is worth asking often.</summary>
    public bool AnyConnected
    {
        get
        {
            lock (_playStation) return _xboxConnected.Any(c => c) || _playStation.Count > 0;
        }
    }

    /// <summary>What is held down on all controllers right now.</summary>
    public PadButtons Read()
    {
        var now = DateTime.UtcNow;
        var lookForNew = now >= _nextLook;
        if (lookForNew) _nextLook = now + LookAgain;

        var held = PadButtons.None;
        // An empty slot is slow to ask about, so empty ones are only tried now and then.
        for (var slot = 0; slot < 4; slot++)
        {
            if (!_xboxConnected[slot] && !lookForNew) continue;
            _xboxConnected[slot] = XInputGetState(slot, out var state) == 0;
            if (_xboxConnected[slot]) held |= FromXbox(state);
        }

        lock (_playStation)
        {
            _playStation.RemoveAll(p => p.IsGone);
            foreach (var pad in _playStation) held |= pad.Held;
        }
        if (lookForNew && !_looking) FindPlayStationPads();
        return held;
    }

    /// <summary>Stops reading, until the next <see cref="Read"/>. For while the app is in the background.</summary>
    public void Pause()
    {
        Array.Clear(_xboxConnected);
        _nextLook = default;
        lock (_playStation)
        {
            foreach (var pad in _playStation) pad.Dispose();
            _playStation.Clear();
        }
    }

    public void Dispose() => Pause();

    private static PadButtons FromXbox(XInputState state)
    {
        const int Lean = 16000, Squeeze = 100;
        var b = state.Buttons;
        var held = PadButtons.None;
        if ((b & 0x0001) != 0 || state.LeftY > Lean) held |= PadButtons.Up;
        if ((b & 0x0002) != 0 || state.LeftY < -Lean) held |= PadButtons.Down;
        if ((b & 0x0004) != 0 || state.LeftX < -Lean) held |= PadButtons.Left;
        if ((b & 0x0008) != 0 || state.LeftX > Lean) held |= PadButtons.Right;
        if ((b & 0x0010) != 0) held |= PadButtons.Menu;
        if ((b & 0x0100) != 0) held |= PadButtons.PreviousPlace;
        if ((b & 0x0200) != 0) held |= PadButtons.NextPlace;
        if ((b & 0x1000) != 0) held |= PadButtons.Accept;
        if ((b & 0x2000) != 0) held |= PadButtons.Back;
        if ((b & 0x4000) != 0) held |= PadButtons.Extra;
        if ((b & 0x8000) != 0) held |= PadButtons.Favorite;
        if (state.LeftTrigger > Squeeze) held |= PadButtons.JumpBack;
        if (state.RightTrigger > Squeeze) held |= PadButtons.JumpAhead;
        return held;
    }

    /// <summary>
    /// Reads one input report from a DualShock 4 or DualSense. The first byte is the report's number, which says
    /// how it is laid out: USB and Bluetooth differ, and Bluetooth sends a short form until asked for more.
    /// </summary>
    public static PadButtons FromPlayStation(ReadOnlySpan<byte> report, bool dualSense)
    {
        // Where the sticks start, and whether buttons follow them straight away (the short form).
        (int Sticks, bool Short) layout = report.Length == 0 ? default : report[0] switch
        {
            0x01 when dualSense && report.Length >= 64 => (1, false), // DualSense, USB
            0x01 => (1, true), // DualShock 4 USB or Bluetooth, DualSense Bluetooth short form
            0x11 when !dualSense => (3, true), // DualShock 4 Bluetooth, full form
            0x31 when dualSense => (2, false), // DualSense Bluetooth, full form
            _ => default,
        };
        var (o, isShort) = layout;
        if (o == 0 || report.Length < o + 9) return PadButtons.None;

        const int Lean = 64, Squeeze = 100;
        var (x, y) = (report[o] - 128, report[o + 1] - 128);
        var buttons = isShort ? o + 4 : o + 7;
        var (face, shoulders) = (report[buttons], report[buttons + 1]);
        var (l2, r2) = isShort ? (report[o + 7], report[o + 8]) : (report[o + 4], report[o + 5]);

        var held = PadButtons.None;
        // The pad's direction is a number from 0 (up) clockwise to 7; 8 means none.
        var hat = face & 0x0F;
        if (hat is 7 or 0 or 1 || y < -Lean) held |= PadButtons.Up;
        if (hat is 3 or 4 or 5 || y > Lean) held |= PadButtons.Down;
        if (hat is 5 or 6 or 7 || x < -Lean) held |= PadButtons.Left;
        if (hat is 1 or 2 or 3 || x > Lean) held |= PadButtons.Right;
        if ((face & 0x10) != 0) held |= PadButtons.Extra; // square
        if ((face & 0x20) != 0) held |= PadButtons.Accept; // cross
        if ((face & 0x40) != 0) held |= PadButtons.Back; // circle
        if ((face & 0x80) != 0) held |= PadButtons.Favorite; // triangle
        if ((shoulders & 0x01) != 0) held |= PadButtons.PreviousPlace;
        if ((shoulders & 0x02) != 0) held |= PadButtons.NextPlace;
        if ((shoulders & 0x04) != 0 || l2 > Squeeze) held |= PadButtons.JumpBack;
        if ((shoulders & 0x08) != 0 || r2 > Squeeze) held |= PadButtons.JumpAhead;
        if ((shoulders & 0x20) != 0) held |= PadButtons.Menu; // options
        return held;
    }

    private void FindPlayStationPads()
    {
        _looking = true;
        // Listing devices takes a moment, so it is done away from the window.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                foreach (var path in Hid.DevicePaths())
                {
                    lock (_playStation)
                        if (_playStation.Any(p => p.Path == path)) continue;
                    if (PlayStationPad.TryOpen(path) is { } pad)
                        lock (_playStation) _playStation.Add(pad);
                }
            }
            finally { _looking = false; }
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int slot, out XInputState state);
}

/// <summary>One PlayStation controller, read on a thread of its own while the app is in front.</summary>
internal sealed class PlayStationPad : IDisposable
{
    private const ushort Sony = 0x054C;
    private static readonly ushort[] DualShock4 = [0x05C4, 0x09CC, 0x0BA0];
    private static readonly ushort[] DualSense = [0x0CE6, 0x0DF2];

    private readonly SafeFileHandle _device;
    private readonly bool _dualSense;
    private readonly int _reportLength;
    private volatile int _held;
    private volatile bool _gone;

    private PlayStationPad(string path, SafeFileHandle device, bool dualSense, int reportLength)
    {
        Path = path;
        _device = device;
        _dualSense = dualSense;
        _reportLength = reportLength;
        new Thread(ReadReports) { IsBackground = true, Name = "Controller" }.Start();
    }

    public string Path { get; }
    public PadButtons Held => (PadButtons)_held;
    public bool IsGone => _gone;

    public static PlayStationPad? TryOpen(string path)
    {
        if (Hid.Identify(path) is not { Vendor: Sony } id) return null;
        var dualSense = DualSense.Contains(id.Product);
        if (!dualSense && !DualShock4.Contains(id.Product)) return null;
        var device = Hid.OpenForReading(path, out var reportLength);
        return device is null ? null : new PlayStationPad(path, device, dualSense, reportLength);
    }

    private void ReadReports()
    {
        var report = new byte[Math.Max(_reportLength, 64)];
        while (!_gone)
        {
            var read = Hid.Read(_device, report);
            if (read <= 0) break; // Unplugged, switched off, or closed by Dispose.
            _held = (int)Pads.FromPlayStation(report.AsSpan(0, read), _dualSense);
        }
        _held = 0;
        _gone = true;
    }

    public void Dispose()
    {
        _gone = true;
        Hid.Cancel(_device);
        _device.Dispose();
    }
}

/// <summary>The few Windows calls for finding and reading game controllers that aren't Xbox ones.</summary>
internal static unsafe class Hid
{
    private const uint Present = 0x2, Interfaces = 0x10;
    private const uint ReadAccess = 0x80000000, ShareReadWrite = 0x3, OpenExisting = 3;

    public static List<string> DevicePaths()
    {
        var paths = new List<string>();
        HidD_GetHidGuid(out var hid);
        var list = SetupDiGetClassDevsW(ref hid, null, 0, Present | Interfaces);
        if (list == -1) return paths;
        try
        {
            var entry = new DeviceInterfaceData { Size = sizeof(DeviceInterfaceData) };
            var detail = new byte[1024];
            for (uint i = 0; SetupDiEnumDeviceInterfaces(list, 0, ref hid, i, ref entry); i++)
                fixed (byte* buffer = detail)
                {
                    // The size of the fixed part of SP_DEVICE_INTERFACE_DETAIL_DATA_W on 64-bit Windows.
                    *(int*)buffer = 8;
                    if (SetupDiGetDeviceInterfaceDetailW(list, ref entry, buffer, detail.Length, out _, 0))
                        paths.Add(new string((char*)(buffer + 4)));
                }
        }
        finally { SetupDiDestroyDeviceInfoList(list); }
        return paths;
    }

    public static (ushort Vendor, ushort Product)? Identify(string path)
    {
        // Asking who made it needs no access to the device itself.
        using var device = CreateFileW(path, 0, ShareReadWrite, 0, OpenExisting, 0, 0);
        if (device.IsInvalid) return null;
        var attributes = new Attributes { Size = sizeof(Attributes) };
        return HidD_GetAttributes(device, ref attributes) ? (attributes.Vendor, attributes.Product) : null;
    }

    public static SafeFileHandle? OpenForReading(string path, out int reportLength)
    {
        reportLength = 0;
        var device = CreateFileW(path, ReadAccess, ShareReadWrite, 0, OpenExisting, 0, 0);
        if (device.IsInvalid)
        {
            device.Dispose();
            return null;
        }
        if (HidD_GetPreparsedData(device, out var layout))
        {
            var caps = stackalloc ushort[32];
            if (HidP_GetCaps(layout, caps) == 0x110000) reportLength = caps[2]; // InputReportByteLength
            HidD_FreePreparsedData(layout);
        }
        return device;
    }

    public static int Read(SafeFileHandle device, byte[] report)
    {
        fixed (byte* buffer = report)
            return ReadFile(device, buffer, report.Length, out var read, 0) ? read : -1;
    }

    /// <summary>Wakes a read that is waiting for the controller, so its thread can end.</summary>
    public static void Cancel(SafeFileHandle device)
    {
        if (!device.IsClosed) CancelIoEx(device, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public int Size;
        public Guid Class;
        public int Flags;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes
    {
        public int Size;
        public ushort Vendor, Product, Version;
    }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid hid);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint layout);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(nint layout);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint layout, ushort* caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern nint SetupDiGetClassDevsW(ref Guid kind, string? enumerator, nint parent, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(nint list, nint device, ref Guid kind, uint index, ref DeviceInterfaceData entry);
    [DllImport("setupapi.dll")] private static extern bool SetupDiGetDeviceInterfaceDetailW(nint list, ref DeviceInterfaceData entry, byte* detail, int size, out int needed, nint device);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool ReadFile(SafeFileHandle file, byte* buffer, int size, out int read, nint overlapped);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
}

/// <summary>Turns what is held into presses: one when a button goes down, then more while a direction stays held.</summary>
public sealed class PadRepeater
{
    private const PadButtons Repeating = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right
                                         | PadButtons.JumpBack | PadButtons.JumpAhead;
    private static readonly TimeSpan FirstRepeat = TimeSpan.FromMilliseconds(380), Repeat = TimeSpan.FromMilliseconds(90);

    private PadButtons _held;
    private TimeSpan _nextRepeat;

    /// <summary>Starts from what is held now, so a button already down doesn't count as pressed.</summary>
    public void Reset(PadButtons held) => _held = held;

    public PadButtons Step(PadButtons held, TimeSpan now)
    {
        var pressed = held & ~_held;
        if ((pressed & Repeating) != 0) _nextRepeat = now + FirstRepeat;
        else if ((held & Repeating) != 0 && now >= _nextRepeat)
        {
            pressed |= held & Repeating;
            _nextRepeat = now + Repeat;
        }
        _held = held;
        return pressed;
    }
}
