using System.ComponentModel;
using System.Runtime.InteropServices;

namespace InstantReplay;

/// <summary>Waits precisely for each frame time. Late frames are caught up, but only a few, so a stall never causes a burst.</summary>
sealed class FrameClock : IDisposable
{
    const int MaxCatchUp = 5;

    readonly IntPtr timer;
    readonly long start;
    readonly int fps;
    long index;

    public FrameClock(int fps)
    {
        this.fps = fps;
        start = Clock.Now;
        timer = CreateWaitableTimerEx(0, 0, 2 /* high resolution */, 0x1F0003 /* all access */);
        if (timer == IntPtr.Zero) throw new Win32Exception();
    }

    /// <summary>Waits for the next frame and returns its time.</summary>
    public long Next()
    {
        long now = Clock.Now;
        if (now - Due(index) > Due(MaxCatchUp) - Due(0)) index = (now - start) * fps / Clock.Second;
        long due = Due(index++);
        long wait = now - due; // negative means relative to now, as the timer expects
        if (wait < 0 && SetWaitableTimer(timer, wait, 0, 0, 0, false)) WaitForSingleObject(timer, 1000);
        return due;
    }

    long Due(long frame) => start + frame * Clock.Second / fps;

    public void Dispose() => CloseHandle(timer);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "CreateWaitableTimerExW")]
    static extern IntPtr CreateWaitableTimerEx(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr timer, in long due, int period, nint routine, nint argument, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}
