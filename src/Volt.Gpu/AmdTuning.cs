using System.Runtime.InteropServices;

namespace Volt.Gpu;

/// <summary>An integer tuning range as the AMD driver reports it.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TuningRange(int Min, int Max, int Step)
{
    public bool Contains(int v) => v >= Min && v <= Max;
}

/// <summary>Current tuning values; null where the card or driver does not offer that control.</summary>
public sealed record AmdTuningState(
    string GpuName, bool AtFactory,
    TuningRange? PowerRange, int? PowerLimit,
    TuningRange? MaxClockRange, int? MaxClock, TuningRange? MinClockRange, int? MinClock,
    TuningRange? VoltageRange, int? Voltage,
    TuningRange? VramRange, int? VramClock,
    bool AutoUndervolt, bool AutoOverclockGpu, bool AutoOverclockVram);

/// <summary>
/// Graphics card tuning through AMD's own ADLX SDK, which ships with every Adrenalin driver (amdadlx64.dll) — the same
/// interface the Adrenalin "Performance → Tuning" page uses: power limit, GPU clock limits and voltage, video memory
/// clock, and reset to factory. The C interfaces of ADLX are called through their virtual tables.
/// Settings apply immediately and stay until changed or reset (Adrenalin shows them too).
/// </summary>
public sealed unsafe class AmdTuning : IDisposable
{
    private const ulong Version = (2UL << 48);
    private readonly IntPtr _library;
    private readonly IntPtr _system, _services, _gpu;
    private readonly delegate* unmanaged[Cdecl]<int> _terminate;

    private AmdTuning(IntPtr library, IntPtr system, IntPtr services, IntPtr gpu, string name, delegate* unmanaged[Cdecl]<int> terminate)
    {
        _library = library; _system = system; _services = services; _gpu = gpu; GpuName = name; _terminate = terminate;
    }

    public string GpuName { get; }

    private static AmdTuning? _shared;
    private static bool _sharedTried;

    /// <summary>
    /// One ADLX session for the whole run. Initialising and terminating ADLX repeatedly resets the AMD display library
    /// state the sensor library relies on; the shared session is closed only when the process ends.
    /// </summary>
    public static AmdTuning? Shared
    {
        get
        {
            lock (Volt.Core.NativeGate.AmdDisplayLibrary)
            {
                if (!_sharedTried) { _sharedTried = true; _shared = Open(); }
                return _shared;
            }
        }
    }

    /// <summary>
    /// Every newer Ryzen has a small graphics unit of its own, and the driver may list it first. It cannot be tuned, and then the real
    /// card beside it seemed to have nothing to tune either (github.com/GPUOpen-LibrariesAndSDKs/ADLX/issues/10). -1 when there is none.
    /// </summary>
    internal static int Choose(IReadOnlyList<(bool Tunable, bool Discrete)> cards)
    {
        int best = -1, most = -1;
        for (int i = 0; i < cards.Count; i++)
            if ((cards[i].Tunable ? 2 : 0) + (cards[i].Discrete ? 1 : 0) is var worth && worth > most) (best, most) = (i, worth);
        return best;
    }

    /// <summary>Opens ADLX and selects the AMD graphics card that can be tuned, or returns null (no AMD driver, older driver).</summary>
    public static AmdTuning? Open()
    {
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) return OpenLocked();
    }

    private static AmdTuning? OpenLocked()
    {
        if (!NativeLibrary.TryLoad("amdadlx64.dll", out IntPtr lib)) return null;
        try
        {
            var init = (delegate* unmanaged[Cdecl]<ulong, IntPtr*, int>)NativeLibrary.GetExport(lib, "ADLXInitialize");
            var term = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(lib, "ADLXTerminate");
            IntPtr system;
            if (init(Version, &system) != 0 || system == IntPtr.Zero) { NativeLibrary.Free(lib); return null; }
            IntPtr list;
            if (Call(system, 1, &list) != 0 || list == IntPtr.Zero) { term(); NativeLibrary.Free(lib); return null; }
            IntPtr gpu = IntPtr.Zero;
            uint count = Math.Min(((delegate* unmanaged[Stdcall]<IntPtr, uint>)Method(list, 3))(list), 16);
            IntPtr services;
            if (Call(system, 8, &services) != 0) services = IntPtr.Zero;
            var cards = new List<(IntPtr Gpu, bool Tunable, bool Discrete)>();
            for (uint i = 0; services != IntPtr.Zero && i < count; i++)
            {
                IntPtr one = IntPtr.Zero;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Method(list, 11))(list, i, &one) != 0 || one == IntPtr.Zero) continue;
                byte tunable = 0;
                int type = 0;
                bool can = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, byte*, int>)Method(services, 8))(services, one, &tunable) == 0 && tunable != 0;
                bool discrete = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Method(one, 5))(one, &type) == 0 && type == 2;
                cards.Add((one, can, discrete));
            }
            Release(list);
            int chosen = Choose(cards.Select(c => (c.Tunable, c.Discrete)).ToList());
            for (int i = 0; i < cards.Count; i++) if (i == chosen) gpu = cards[i].Gpu; else Release(cards[i].Gpu);
            if (gpu == IntPtr.Zero) { if (services != IntPtr.Zero) Release(services); term(); NativeLibrary.Free(lib); return null; }
            sbyte* name = null;
            ((delegate* unmanaged[Stdcall]<IntPtr, sbyte**, int>)Method(gpu, 7))(gpu, &name);
            return new AmdTuning(lib, system, services, gpu, name == null ? "AMD GPU" : new string(name), term);
        }
        catch (Exception)
        {
            NativeLibrary.Free(lib);
            return null;
        }
    }

    private static IntPtr Method(IntPtr obj, int index) => (*(IntPtr**)obj)[index];
    private static int Call(IntPtr obj, int index, IntPtr* result) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(obj, index))(obj, result);
    private static void Release(IntPtr obj) => ((delegate* unmanaged[Stdcall]<IntPtr, long>)Method(obj, 1))(obj);

    private bool ServiceFlag(int index)
    {
        byte v = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, byte*, int>)Method(_services, index))(_services, _gpu, &v) == 0 && v != 0;
    }

    /// <summary>Gets a tuning object from the services and asks it for the given interface (for example "IADLXManualPowerTuning").</summary>
    private IntPtr Tuning(int getterIndex, string interfaceId)
    {
        IntPtr generic;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Method(_services, getterIndex))(_services, _gpu, &generic) != 0 || generic == IntPtr.Zero) return IntPtr.Zero;
        IntPtr specific = IntPtr.Zero;
        fixed (char* id = interfaceId)
            ((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Method(generic, 2))(generic, id, &specific);
        Release(generic);
        return specific;
    }

    private static TuningRange? Range(IntPtr obj, int index)
    {
        TuningRange r;
        return ((delegate* unmanaged[Stdcall]<IntPtr, TuningRange*, int>)Method(obj, index))(obj, &r) == 0 ? r : null;
    }

    private static int? Get(IntPtr obj, int index)
    {
        int v;
        return ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Method(obj, index))(obj, &v) == 0 ? v : null;
    }

    private static void Set(IntPtr obj, int index, int value)
    {
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Method(obj, index))(obj, value);
        if (r != 0) throw new InvalidOperationException($"The AMD driver rejected the value {value} (ADLX result {r}).");
    }

    private T With<T>(int getter, string id, Func<IntPtr, T> read, T fallback)
    {
        IntPtr t = Tuning(getter, id);
        if (t == IntPtr.Zero) return fallback;
        try { return read(t); } finally { Release(t); }
    }

    public AmdTuningState Read()
    {
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) return ReadLocked();
    }

    private AmdTuningState ReadLocked()
    {
        bool factory = ServiceFlag(4);
        var (pr, pv) = ServiceFlag(11) ? With(17, "IADLXManualPowerTuning", t => (Range(t, 3), Get(t, 4)), ((TuningRange?)null, (int?)null)) : (null, null);
        var gfx = ServiceFlag(8)
            ? With(14, "IADLXManualGraphicsTuning2", t => (Range(t, 6), Get(t, 7), Range(t, 3), Get(t, 4), Range(t, 9), Get(t, 10)),
                ((TuningRange?)null, (int?)null, (TuningRange?)null, (int?)null, (TuningRange?)null, (int?)null))
            : (null, null, null, null, null, null);
        var (vr, vv) = ServiceFlag(9) ? With(15, "IADLXManualVRAMTuning2", t => (Range(t, 7), Get(t, 8)), ((TuningRange?)null, (int?)null)) : (null, null);
        var auto = ServiceFlag(6) ? With(12, "IADLXGPUAutoTuning", t => (Flag(t, 6), Flag(t, 7), Flag(t, 8)), (false, false, false)) : (false, false, false);
        return new AmdTuningState(GpuName, factory, pr, pv, gfx.Item1, gfx.Item2, gfx.Item3, gfx.Item4, gfx.Item5, gfx.Item6, vr, vv, auto.Item1, auto.Item2, auto.Item3);
    }

    private static bool Flag(IntPtr obj, int index)
    {
        byte v = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Method(obj, index))(obj, &v) == 0 && v != 0;
    }

    public void SetPowerLimit(int percent) => WithSet(17, "IADLXManualPowerTuning", t => Set(t, 5, percent));
    public void SetMaxClock(int mhz) => WithSet(14, "IADLXManualGraphicsTuning2", t => Set(t, 8, mhz));
    public void SetMinClock(int mhz) => WithSet(14, "IADLXManualGraphicsTuning2", t => Set(t, 5, mhz));
    public void SetVoltage(int mv) => WithSet(14, "IADLXManualGraphicsTuning2", t => Set(t, 11, mv));
    public void SetVramClock(int mhz) => WithSet(15, "IADLXManualVRAMTuning2", t => Set(t, 9, mhz));

    private void WithSet(int getter, string id, Action<IntPtr> set)
    {
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) WithSetLocked(getter, id, set);
    }

    private void WithSetLocked(int getter, string id, Action<IntPtr> set)
    {
        IntPtr t = Tuning(getter, id);
        if (t == IntPtr.Zero) throw new NotSupportedException($"{id} is not available for this card or driver.");
        try { set(t); } finally { Release(t); }
    }

    /// <summary>Back to the card's factory settings (the same as Adrenalin's "Reset").</summary>
    public void ResetToFactory()
    {
        int r;
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) r = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Method(_services, 5))(_services, _gpu);
        if (r != 0) throw new InvalidOperationException($"Reset failed (ADLX result {r}).");
    }

    public void Dispose()
    {
        if (ReferenceEquals(this, _shared)) return; // lives until the process ends
        if (_gpu != IntPtr.Zero) Release(_gpu);
        if (_services != IntPtr.Zero) Release(_services);
        _terminate();
        NativeLibrary.Free(_library);
    }
}
