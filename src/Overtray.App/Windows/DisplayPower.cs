using System.Runtime.InteropServices;

namespace Overtray.App.Windows;

// Whether the displays are on, from Windows' own display-state notification: the phone fades the
// "screen off" circle while they are off. Create it on the UI thread, which runs the message loop.
internal sealed class DisplayPower : NativeWindow, IDisposable
{
    private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private const int WmPowerBroadcast = 0x0218;
    private const int PbtPowerSettingChange = 0x8013;
    private static readonly IntPtr MessageOnly = -3; // HWND_MESSAGE
    private static volatile bool s_on = true;

    private readonly IntPtr _registration;

    public DisplayPower()
    {
        CreateHandle(new CreateParams { Parent = MessageOnly });
        var setting = ConsoleDisplayState;
        // Windows answers at once with the current state, then on every change.
        _registration = RegisterPowerSettingNotification(Handle, ref setting, 0);
    }

    public static bool IsOn => s_on;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmPowerBroadcast && (int)m.WParam == PbtPowerSettingChange)
        {
            var change = Marshal.PtrToStructure<PowerBroadcastSetting>(m.LParam);
            // 0 off, 1 on, 2 dimmed (still on).
            if (change.PowerSetting == ConsoleDisplayState)
                s_on = change.Data != 0;
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_registration != IntPtr.Zero)
            UnregisterPowerSettingNotification(_registration);
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid powerSetting, int flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr registration);
}
