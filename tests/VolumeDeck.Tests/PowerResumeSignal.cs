using System.ComponentModel;
using System.Runtime.InteropServices;

internal sealed class PowerResumeSignal : IDisposable
{
    private const uint DeviceNotifyCallback = 2;
    private const uint Suspend = 4;
    private const uint ResumeAutomatically = 0x12;
    private readonly TaskCompletionSource resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PowerCallback callback;
    private readonly IntPtr registration;
    private int suspended;

    public PowerResumeSignal()
    {
        callback = OnPowerEvent;
        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(callback) };
        var error = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, ref subscription, out registration);
        if (error != 0)
            throw new Win32Exception((int)error);
    }

    public Task Resumed => resumed.Task;

    public void Dispose()
    {
        var error = PowerUnregisterSuspendResumeNotification(registration);
        GC.KeepAlive(callback);
        if (error != 0)
            Console.Error.WriteLine($"Could not unregister Windows power notifications ({error}).");
    }

    private uint OnPowerEvent(IntPtr context, uint type, IntPtr setting)
    {
        if (type == Suspend)
            Interlocked.Exchange(ref suspended, 1);
        if (type == ResumeAutomatically && Volatile.Read(ref suspended) == 1)
            resumed.TrySetResult();
        return 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint PowerCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct Subscription
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref Subscription recipient,
        out IntPtr registration);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registration);
}
