namespace SimpleFans;

internal sealed record Request(string Kind, int Id=0, int Speed=0, int Serial=0);
internal sealed record FanView(int Id,string Name,int? Actual,int? Rpm,int? Target,int Min,int Max,
                              bool Ready,bool Extra,string? Note);
internal sealed record PlugView(int Id,bool Full,bool Ready,string? Note=null);
internal sealed record Snapshot(FanView[] Fans,string? Message,int Serial,Temperature[]? Temperatures=null,
                                PlugView[]? Plugs=null,bool Controlling=false);

// All hardware operations run on the same thread, including on shutdown.
internal sealed class ControlLoop(IHardwareSet hardware) : IDisposable
{
    private sealed class Mode
    {
        public int? Target, Applied;
        public int HeatFloor;
        public long LastBoost, SinceWrite, SinceStart;
        public long? WrongSpeedSince, HotSince, CoolSince;
        public long AutoRetry;
        public bool RestorePending, ExtraCooling;
        public string? Note;
        public long NoteUntil;
        public void Hint(string? text,long now)
        {
            Note=text;
            NoteUntil=now+6500;
        }
    }
    private readonly Dictionary<int,Mode> _modes=[];
    private int _serial;
    public bool NeedsRestore => hardware.Outputs.Any(f=>f.Owned);
    private Mode ModeFor(IOutput f)
    {
        if (!_modes.TryGetValue(f.Id,out Mode? mode)) _modes.Add(f.Id,mode=new Mode());
        return mode;
    }
    internal static bool HasReadings(IOutput f) => f.Now.Degrees is >=5 and <=125
        && f.Now.Rpm is >=0 and <=16000 && f.Now.Percent is >=0 and <=100 &&
           (!f.Graphics || f.Now.HotSpot is >=5 and <=125);

    // Start increasing cooling well before the processor's temperature limit.
    // The graphics card also has its own temperature curve in the driver.
    internal static int CoolingFloor(IOutput f)
    {
        if(!HasReadings(f)) return f.Max;
        int guard = f.Graphics
            ? Math.Max(f.Now.Degrees switch { >=80=>100, >=75=>85, >=70=>70, _=>0 },
                       f.Now.HotSpot switch { >=98=>100, >=93=>90, >=88=>75, _=>0 })
            : f.Now.Degrees switch { >=79=>100, >=76=>90, >=73=>80, >=70=>70, >=67=>55, _=>0 };
        return Math.Clamp(guard,f.Min,f.Max);
    }
    private void Release(IOutput f, Mode m, long now, string? reason=null)
    {
        m.Target=m.Applied=null;
        m.HeatFloor=0;
        m.WrongSpeedSince=m.HotSince=m.CoolSince=null;
        m.ExtraCooling=false;
        if(reason!=null) m.AutoRetry=now+30000;
        m.Hint(reason,now);
        try { if(f.Owned) f.Auto(); } catch { }
        m.RestorePending=f.Owned;
    }
    public void Reset(long now)
    {
        foreach(var f in hardware.Outputs) Release(f,ModeFor(f),now);
    }
    // Leave the computer's own fan control alone at normal temperatures.
    // Auto can only increase cooling, and only on fans that report a speed.
    private void CheckHeat(IOutput f,Mode m,long now,bool allow)
    {
        if(!allow || m.Target.HasValue || m.RestorePending || now<m.AutoRetry || f.Max!=100)
        {
            m.HotSince=m.CoolSince=null;
            return;
        }
        if(m.ExtraCooling)
        {
            bool cooler=f.Now.Degrees<=73 && (!f.Graphics || f.Now.HotSpot<=89);
            if(!cooler) m.CoolSince=null;
            else if(now-(m.CoolSince??=now)>=12000) Release(f,m,now);
            return;
        }
        bool hot=f.Now.Degrees>=80 || f.Now.HotSpot>=98;
        if(!hot || f.Now.Percent>=98) { m.HotSince=null; return; }
        if(now-(m.HotSince??=now)>=2000 || f.Now.Degrees>=85 || f.Now.HotSpot>=100)
        {
            m.ExtraCooling=true;
            m.CoolSince=null;
        }
    }
    private void Reconcile(IOutput f,Mode m,long now)
    {
        if(m.RestorePending) { Release(f,m,now,"Back on Auto."); return; }
        if(m.Target==null && !m.ExtraCooling) return;
        int target=m.Target ?? f.Max;
        if(hardware.OtherApp || !f.Supported || !HasReadings(f))
        {
            Release(f,m,now,"Back on Auto.");
            return;
        }
        if(f.Now.Rpm is null or <100 && (!f.Graphics || (f.Owned && now-m.SinceStart>7500)))
        {
            Release(f,m,now,"Fan stopped. Back on Auto.");
            return;
        }
        int floor=CoolingFloor(f);
        if(floor>=m.HeatFloor || now-m.LastBoost>=10000)
        {
            m.HeatFloor=floor;
            m.LastBoost=now;
        }
        int goal=Math.Clamp(Math.Max(target,m.HeatFloor),f.Min,f.Max);
        if (!f.Owned || m.Applied!=goal)
        {
            try
            {
                if(!f.Owned) m.SinceStart=now;
                f.Set(goal);
                if(!f.Owned) throw new InvalidOperationException();
                m.Applied=goal;
                m.SinceWrite=now;
                m.WrongSpeedSince=null;
            }
            catch { Release(f,m,now,"Couldn’t set speed. Back on Auto."); }
        }
        else if (now-m.SinceWrite>=(f.Graphics ? 8000 : 3000))
        {
            // AMD may run faster than requested when its own curve takes over.
            bool mismatch=f.Graphics ? f.Now.Percent<goal-12 : Math.Abs(f.Now.Percent!.Value-goal)>4;
            if(!mismatch) m.WrongSpeedSince=null;
            else
            {
                m.WrongSpeedSince??=now;
                if(now-m.WrongSpeedSince>=2500) Release(f,m,now,"Speed didn’t change. Back on Auto.");
            }
        }
    }
    // The four other connections on this board accepted 100% but reported
    // zero RPM. Do not treat them as detected fans or allow slower settings.
    private PlugView OtherConnection(IOutput f,Mode m,Request? input,long now)
    {
        bool ready=f.Id is 1 or 3 or 4 or 5 && !f.Graphics && !hardware.OtherApp &&
            f.Supported && f.Max==100 && HasReadings(f) && f.Now.Rpm==0;
        if(m.RestorePending) Release(f,m,now);
        else if(m.Target!=null)
        {
            if(!ready || !f.Owned || (now-m.SinceWrite>=3000 && f.Now.Percent<96))
                Release(f,m,now,"Back on Auto.");
        }
        else if(ready && input is {Kind:"full",Speed:100} && input.Id==f.Id)
        {
            try
            {
                f.Set(100);
                if(!f.Owned) throw new InvalidOperationException();
                m.SinceStart=m.SinceWrite=now;
                m.Target=m.Applied=100;
                m.Hint(null,now);
            }
            catch { Release(f,m,now,"Couldn’t set speed."); }
        }
        return new(f.Id,f.Owned,ready && !m.RestorePending,
            m.RestorePending ? "Retrying Auto…" : m.NoteUntil>now ? m.Note : null);
    }
    public Snapshot Tick(Request? input,long now,bool awake=true)
    {
        if(input!=null) _serial=Math.Max(_serial,input.Serial);
        if(!awake || input?.Kind=="reset") Reset(now);
        if(input?.Kind=="auto")
        {
            var fan=hardware.Outputs.FirstOrDefault(f=>f.Id==input.Id);
            if(fan!=null) Release(fan,ModeFor(fan),now);
        }
        try { hardware.Refresh(); } catch { Reset(now); throw; }
        var views=new List<FanView>();
        var plugs=new List<PlugView>();
        foreach(var f in hardware.Outputs)
        {
            var m=ModeFor(f);
            if(!f.Confirmed)
            {
                if(f.Id is 1 or 3 or 4 or 5 && !f.Graphics)
                    plugs.Add(OtherConnection(f,m,awake ? input : null,now));
                continue;
            }
            bool monitored=HasReadings(f);
            bool canSet=f.Supported && monitored && !hardware.OtherApp &&
                        (f.Graphics || f.Now.Rpm>=100) && !m.RestorePending;
            if (awake && input?.Kind=="set" && input.Id==f.Id && canSet &&
                input.Speed>=f.Min && input.Speed<=f.Max)
            {
                m.Hint(null,now);
                m.ExtraCooling=false;
                m.Target=input.Speed;
            }
            CheckHeat(f,m,now,canSet && awake && input?.Kind!="reset" &&
                !(input?.Kind=="auto" && input.Id==f.Id));
            Reconcile(f,m,now);
            bool extra=m.ExtraCooling || m.Target.HasValue && (m.Applied>m.Target || (f.Graphics &&
                now-m.SinceWrite>4500 && f.Now.Percent>m.Target+4));
            string? note=m.RestorePending ? "Couldn’t restore Auto. Retrying…" :
                hardware.OtherApp ? null :
                !f.Supported ? "View only" :
                !monitored ? "Waiting for a reading…" :
                m.NoteUntil>now && m.Note!=null ? m.Note :
                m.ExtraCooling ? "Full speed to cool down." :
                extra && m.Applied>m.Target ? $"Raised to {m.Applied}% to cool down." :
                extra ? $"Fan is running at {f.Now.Percent}%." :
                !f.Graphics && f.Now.Rpm<100 ? "Fan stopped" : null;
            views.Add(new(f.Id,f.Name,f.Now.Percent,f.Now.Rpm,m.Target,f.Min,f.Max,
                canSet && !m.RestorePending,extra,note));
        }
        string? message=hardware.OtherApp ? "Close the other fan app to change speeds." :
            !hardware.BoardFound || !views.Any(f=>f.Id!=100) ? "No PC fan speed found." :
            !views.Any(f=>f.Id==100) ? "Waiting for the graphics fans…" : null;
        return new(views.ToArray(),message,_serial,hardware.Temperatures,plugs.ToArray(),NeedsRestore);
    }
    public void Dispose()
    {
        for(int i=0;i<4 && NeedsRestore;i++)
        {
            Reset(Environment.TickCount64);
            if(NeedsRestore) Thread.Sleep(200);
        }
        hardware.Dispose();
    }
}
