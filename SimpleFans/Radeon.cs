using System.Runtime.InteropServices;

namespace SimpleFans;

// AMD ADLX 1.x C interfaces, as published in ISystem.h, IGPUTuning.h and
// IGPUManualFanTuning.h. Use the installed display driver's fan API only.
// No whole-card resets, clock, power, voltage, or performance-profile writes.
internal readonly record struct PointOnCurve(int Degrees, int Percent);
internal sealed record FanCurve(PointOnCurve[] Points, bool? StopAtIdle)
{
    public bool Matches(FanCurve other) => StopAtIdle == other.StopAtIdle &&
        Points.AsSpan().SequenceEqual(other.Points);
    public override string ToString() => string.Join(" ", Points.Select(x => $"{x.Degrees}C={x.Percent}%")) +
        $" zero={StopAtIdle}";
}

internal sealed unsafe class Radeon : IFanDrive,IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits { public int Min, Max, Step; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amdadlx64.dll", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int ADLXQueryFullVersion(out ulong version);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amdadlx64.dll", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int ADLXInitialize(ulong version, out nint system);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("amdadlx64.dll", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int ADLXTerminate();

    private static void Check(int result)
    {
        if (result is < 0 or > 2) throw new InvalidOperationException($"AMD returned {result}");
    }
    private static nint Slot(nint obj, int index)
    {
        if (obj == 0) throw new InvalidOperationException("No AMD object.");
        nint method = (*(nint**)obj)[index];
        return method != 0 ? method : throw new InvalidOperationException("No AMD interface.");
    }
    private sealed class Ref(nint value) : IDisposable
    {
        private nint _value = value != 0 ? value : throw new InvalidOperationException("AMD interface unavailable.");
        public static implicit operator nint(Ref r) => r._value;
        public void Dispose()
        {
            nint p = Interlocked.Exchange(ref _value, 0);
            if (p != 0) ((delegate* unmanaged[Stdcall]<nint,int>)Slot(p, 1))(p);
        }
    }
    private static T Read<T>(nint obj, int index) where T: unmanaged
    {
        T value = default;
        Check(((delegate* unmanaged[Stdcall]<nint,T*,int>)Slot(obj,index))(obj, &value));
        return value;
    }
    private static T ReadFor<T>(nint obj, int index, nint param) where T: unmanaged
    {
        T value = default;
        Check(((delegate* unmanaged[Stdcall]<nint,nint,T*,int>)Slot(obj,index))(obj,param,&value));
        return value;
    }
    private static uint Count(nint list) => ((delegate* unmanaged[Stdcall]<nint,uint>)Slot(list,3))(list);
    private static Ref At(nint list, uint i)
    {
        nint item=0;
        Check(((delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(list,11))(list,i,&item));
        return new Ref(item);
    }
    private static Ref Child(nint obj, int index) => new(Read<nint>(obj,index));
    private static void PutInList(nint obj,int index,int value) =>
        Check(((delegate* unmanaged[Stdcall]<nint,int,int>)Slot(obj,index))(obj,value));

    private bool _initialized;
    private Ref? _fan;
    private nint Fan => _fan ?? throw new ObjectDisposedException(nameof(Radeon));
    private Limits _speeds, _temps;
    private bool _hasStop;
    public int Minimum => Math.Max(30,_speeds.Min);
    public int Maximum => Math.Min(100,_speeds.Max);
    public string Name { get; private set; } = "";
    public string Ranges => $"speed {_speeds.Min}..{_speeds.Max} by {_speeds.Step}, temp {_temps.Min}..{_temps.Max} by {_temps.Step}";

    public Radeon(string expectedName)
    {
        try
        {
            Check(ADLXQueryFullVersion(out var version));
            if ((version>>48) is not (1 or 2)) throw new NotSupportedException();
            Check(ADLXInitialize(version,out nint system));
            _initialized=true;
            using var list=Child(system,1);
            using var tuning=Child(system,8);
            uint n = Count(list);
            if (n is 0 or > 32) throw new NotSupportedException();
            for (uint i=0;i<n;i++)
            {
                using var gpu=At(list,i);
                string? name=Marshal.PtrToStringUTF8(Read<nint>(gpu,7))?.Trim();
                if (!string.Equals(name,expectedName.Trim(),StringComparison.OrdinalIgnoreCase)) continue;
                if (_fan != null) throw new NotSupportedException("Ambiguous graphics card.");
                if (ReadFor<byte>(tuning,10,gpu)==0) continue;
                Name=name!;
                using var description = new Ref(ReadFor<nint>(tuning,16,gpu));
                fixed (char* iid="IADLXManualFanTuning")
                    _fan=new Ref(ReadFor<nint>(description,2,(nint)iid));
            }
            if (_fan == null) throw new NotSupportedException("This card cannot set its fan speed.");
            Limits speeds=default, temps=default;
            Check(((delegate* unmanaged[Stdcall]<nint,Limits*,Limits*,int>)Slot(Fan,3))(Fan,&speeds,&temps));
            _speeds=speeds; _temps=temps;
            if (speeds.Min<0 || speeds.Min>=speeds.Max || speeds.Max!=100 || speeds.Step is <0 or >1 ||
                temps.Min<0 || temps.Max>160 || temps.Min>=temps.Max || temps.Step is <0 or >1)
                throw new NotSupportedException("Unknown AMD fan limits.");
            _hasStop=Read<byte>(Fan,8)!=0;
        }
        catch { Dispose(); throw; }
    }

    public FanCurve Capture()
    {
        using var list=Child(Fan,4);
        uint n=Count(list);
        if (n is < 2 or > 16) throw new NotSupportedException("Unexpected AMD table size.");
        var points=new PointOnCurve[n];
        for(uint i=0;i<n;i++)
        {
            using var point=At(list,i);
            points[i]=new(Read<int>(point,5),Read<int>(point,3));
        }
        return new FanCurve(points, _hasStop ? Read<byte>(Fan,9)!=0 : null);
    }
    // Only the in-memory ADLX list changes here. Validate it before any application.
    private Ref Prepare(FanCurve curve)
    {
        var list=Child(Fan,5);
        try
        {
            if (Count(list)!=curve.Points.Length) throw new InvalidOperationException("Fan table changed.");
            for (uint i=0;i<curve.Points.Length;i++)
            {
                using var point=At(list,i);
                PutInList(point,4,curve.Points[i].Percent);
                PutInList(point,6,curve.Points[i].Degrees);
            }
            int error=ReadFor<int>(Fan,6,list);
            if(error!=-1) throw new InvalidOperationException($"AMD rejected fan point {error}");
            return list;
        }
        catch { list.Dispose(); throw; }
    }
    public void Validate(FanCurve curve) { using var list=Prepare(curve); }
    public FanCurve Build(FanCurve original, int speed)
    {
        if(speed < Minimum || speed > Maximum) throw new ArgumentOutOfRangeException(nameof(speed));
        // Even if the app dies the card itself increases cooling as it heats up.
        int n=original.Points.Length;
        if (n!=5 || _temps.Min>50 || _temps.Max<85) throw new NotSupportedException("Unknown fan table.");
        return new FanCurve([new(Math.Max(30,_temps.Min),speed), new(58,speed),
            new(67,Math.Max(57,speed)), new(75,Math.Max(85,speed)), new(85,100)], _hasStop ? false : null);
    }
    private void SetTable(nint list) =>
        Check(((delegate* unmanaged[Stdcall]<nint,nint,int>)Slot(Fan,7))(Fan,list));
    private void SetStop(bool stop) =>
        Check(((delegate* unmanaged[Stdcall]<nint,byte,int>)Slot(Fan,10))(Fan,stop ? (byte)1 : (byte)0));

    private FanCurve? _before, _active;
    public bool Owned => _before != null;
    public void Apply(int speed)
    {
        var current=Capture();
        if (_active!=null && !_active.Matches(current)) throw new InvalidOperationException("Fan changed elsewhere.");
        var goal=Build(_before ?? current,speed);
        using var proposed=Prepare(goal);
        if (_before==null)
        {
            Validate(current);
            _before=current;
        }
        if(!current.Points.AsSpan().SequenceEqual(goal.Points)) SetTable(proposed);
        if(_hasStop && Read<byte>(Fan,9)!=0) SetStop(false);
        CheckAfterChange(goal);
        _active=goal;
    }
    private void CheckAfterChange(FanCurve expected)
    {
        for(int i=0;i<4;i++)
        {
            if(Capture().Matches(expected)) return;
            Thread.Sleep(80);
        }
        throw new InvalidOperationException("The graphics fan didn't accept that speed.");
    }
    public void Restore()
    {
        if(_before==null) return;
        var current=Capture();
        if (!current.Points.AsSpan().SequenceEqual(_before.Points))
        {
            using var saved=Prepare(_before);
            SetTable(saved);
        }
        if (_before.StopAtIdle is bool wasStopped && (Read<byte>(Fan,9)!=0)!=wasStopped)
            SetStop(wasStopped);
        CheckAfterChange(_before);
        _active=null;
        _before=null;
    }
    public void Dispose()
    {
        try { Restore(); }
        finally {
            _fan?.Dispose();
            _fan=null;
            if (_initialized) { _initialized=false; ADLXTerminate(); }
        }
    }
}
