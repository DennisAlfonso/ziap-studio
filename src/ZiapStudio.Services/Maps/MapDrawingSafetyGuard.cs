using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record MapDrawingSafetyState(bool Blocked,bool MakerRunning,bool CheckFailed,bool RequiresValidation,bool CanSave,string Message,int Generation);

/// <summary>Strict workspace policy: every RPGMZ process must be closed. Detection failure locks the workspace.</summary>
public sealed class MapDrawingSafetyGuard
{
    private readonly IRpgMakerProcessProvider _provider;
    private readonly object _gate=new();
    private bool? _running;private bool _needsValidation;private int _generation;private string? _checkError;
    private readonly string _workspaceName;
    public MapDrawingSafetyGuard(IRpgMakerProcessProvider? provider=null,ProjectWriteCoordinator? coordinator=null,string workspaceName="Disegno")
    {
        _workspaceName=workspaceName;
        _provider=provider??new SystemRpgMakerProcessProvider(failClosed:true);
        if(coordinator is not null)
        {
            var weak=new WeakReference<MapDrawingSafetyGuard>(this);
            EventHandler<ProjectSafetyState>? observer=null;
            observer=(_,s)=>{if(weak.TryGetTarget(out var guard)){if(s is ProjectSafetyState.ProtectedCoexistence or ProjectSafetyState.RevalidationRequired)guard.RequireValidation();}else coordinator.SafetyStateChanged-=observer;};
            coordinator.SafetyStateChanged+=observer;
        }
    }
    public MapDrawingSafetyState Refresh()
    {
        lock(_gate)
        {
            try
            {
                var running=_provider.IsRpgMakerRunning();
                if(_running!=running||_checkError is not null)_generation++;
                _running=running;_checkError=null;if(running)_needsValidation=true;
            }
            catch(Exception e)
            {
                if(_running is not null||_checkError!=e.Message)_generation++;
                _running=null;_needsValidation=true;_checkError=e.Message;
            }
            return Current();
        }
    }
    public bool CanEditCached {get{lock(_gate)return _running==false&&!_needsValidation;}}
    private MapDrawingSafetyState Current()=>new(_running!=false||_needsValidation,_running==true,_running is null,_needsValidation,_running==false,
        _running==true?$"{_workspaceName} sospeso: chiudi tutte le istanze di RPG Maker MZ. Il lavoro già eseguito resta in memoria.":
        _running is null?$"{_workspaceName} sospeso: non è possibile verificare che RPG Maker MZ sia chiuso.":
        _needsValidation?"RPG Maker MZ è chiuso. Rivalida le sorgenti prima di riprendere; puoi salvare la bozza locale.":"RPG Maker MZ chiuso",_generation);
    public void RequireValidation(){lock(_gate){_needsValidation=true;_generation++;}}
    public void AssertMakerClosed()
    {
        var s=Refresh();if(!s.CanSave)throw new ProjectWriteException(s.CheckFailed?ProjectWriteFailure.SafetyCheckUnavailable:ProjectWriteFailure.RpgMakerActive,s.Message);
    }
    public void AssertEditable()
    {
        var s=Refresh();if(s.Blocked)throw new ProjectWriteException(s.CheckFailed?ProjectWriteFailure.SafetyCheckUnavailable:s.MakerRunning?ProjectWriteFailure.RpgMakerActive:ProjectWriteFailure.RevalidationRequired,s.Message);
    }
    public void CompleteValidation(int generation)
    {
        AssertMakerClosed();lock(_gate){if(_generation!=generation)throw new ProjectWriteException(ProjectWriteFailure.RevalidationRequired,"Lo stato di RPG Maker è cambiato durante la verifica. Ripeti la rivalidazione.");_needsValidation=false;_generation++;}
    }
}
