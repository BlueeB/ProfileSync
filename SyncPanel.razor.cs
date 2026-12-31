using Microsoft.AspNetCore.Authorization;
namespace ProfileSync;
public partial class SyncPanel{
    bool allowed,confirm,majorOnly,pairingOpen=true,loaded;
    int retention;
    Task SavePolicy()=>Edit(()=>{
        if(retention is <0 or >3650){message="Choose 0 to 3650 days.";return Task.CompletedTask;}
        var policy=new BackupPolicy(majorOnly,retention);
        Hub.Store.Write("backup-policy.json",policy);
        Hub.Store.Policy=policy;
        message="Host backup settings saved.";
        return Task.CompletedTask;
    });
    BrowserDevice[] devices=[];
    string message="",selected="",choice="",local="";
    string[] addresses=[];
    Pair[] clients=[];
    Profile[] profiles=[];
    Dictionary<string,(string Path,string Label)> versions=new();
    readonly CancellationTokenSource stop=new();
    async Task<bool> Authenticated(){
        var auth=await Auth.GetAuthenticationStateAsync();
        return Hub.WebAllowed&&auth.User.Identity?.IsAuthenticated==true&&(await Access.AuthorizeAsync(auth.User,"Administrator")).Succeeded;
    }
    protected override async Task OnInitializedAsync(){
        allowed=await Authenticated();
        if(allowed){
            var policy=Hub.Store.Policy;
            majorOnly=policy.MajorOnly;retention=policy.Days;
            Refresh();_=Poll();
        }
    }
    async Task Poll(){
        try{
            int elapsed=0;string previousEvent=Hub.LastEvent;
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
            while(await timer.WaitForNextTickAsync(stop.Token)){
                if(!await Authenticated()){allowed=false;StateHasChanged();return;}
                if((++elapsed%15==0||previousEvent!=Hub.LastEvent||!Hub.Web.Devices.SequenceEqual(devices))&&Hub.Operation.CurrentCount==1){
                    previousEvent=Hub.LastEvent;Refresh();
                }
                StateHasChanged();
            }
        }catch(OperationCanceledException){}
    }
    public void Dispose()=>stop.Cancel();
    void Refresh(){
        try{
            var previousCount=clients.Length;
            clients=Peers.All(Hub.Store).Where(x=>x.Host).ToArray();
            if(!loaded)pairingOpen=clients.Length==0||Hub.Web.Current!=null;
            else if(clients.Length>previousCount&&Hub.Web.Current==null)pairingOpen=false;
            else if(clients.Length==0&&previousCount!=0)pairingOpen=true;
            loaded=true;
            devices=Hub.Web.Devices;
            if(addresses.Length==0)addresses=Hub.Interfaces().Append("127.0.0.1").ToArray();
            local=Hub.Web.Address??(local==""?addresses.FirstOrDefault()??"":local);
            profiles=Hub.Store.Candidates().ToArray();
        }catch(Exception e){message=e.Message;}
    }
    async Task Edit(Func<Task> action){
        if(!await Authenticated())return;
        if(!Hub.Operation.Wait(0)){message="A request is in progress. Try again when it finishes.";return;}
        try{await action();Refresh();}catch(Exception e){message=e.Message;}
        finally{Hub.Operation.Release();}
    }
    Task Show()=>Edit(()=>{if(Hub.Web.Current!=null){message="A code is already active.";return Task.CompletedTask;} Hub.Web.Generate(local);message="";return Task.CompletedTask;});
    Task CancelCode()=>Edit(()=>{Hub.Web.Cancel();message="Code cancelled.";return Task.CompletedTask;});
    Task Revoke(BrowserDevice d)=>Edit(()=>{Hub.Web.Revoke(d.Key);message="Pairing removed. To reconnect, issue a new code. The client can select the existing host character without importing it again.";return Task.CompletedTask;});
    Task Remove(Pair pc)=>Edit(()=>{
        Peers.Remove(Hub.Store,pc);message="Client removed. Existing saves were kept.";return Task.CompletedTask;
    });
    async Task Answer(Hub.Request req,bool ok){
        if(await Authenticated()&&Hub.Pending.TryGetValue(req.Client.Id,out var current)&&ReferenceEquals(current,req))req.Reply.TrySetResult(ok);
    }
    void FindBackups(){
        confirm=false;choice="";versions.Clear();
        if(!Store.ValidId(selected))return;
        foreach(var folder in new[]{"Backups","Conflicts"}){
            var dir=Path.Combine(Hub.Store.Data,folder,selected);
            if(!Directory.Exists(dir))continue;
            foreach(var file in Directory.GetFiles(dir,"*.json").OrderByDescending(File.GetLastWriteTimeUtc)){
                var key=Path.GetFileNameWithoutExtension(file);
                if(key.Length!=64||!key.All(Uri.IsHexDigit))continue;
                var meta=Store.Parse(File.ReadAllBytes(file),selected);
                versions[key]=(file,$"{File.GetLastWriteTime(file):g} · {meta.XP} XP · {key[..10]}");
            }
        }
        if(versions.Count==0)message="No backups for this profile yet.";
    }
    Task Restore()=>Edit(async()=>{
        if(!confirm||!versions.TryGetValue(choice,out var v))return;
        confirm=false;
        var id=selected;
        using var turn=new Store.Turn(Hub.Store);
        if(!turn.Join(id).IsCompletedSuccessfully)throw new InvalidOperationException("This profile is syncing. Retry after completion.");
        Hub.Idle(id);
        var data=File.ReadAllBytes(v.Path);
        if(Store.Hash(data)!=choice)throw new IOException("Backup changed.");
        await Hub.Live.Replace(id,Hub.Store.Load(id),data,()=>Hub.Idle(id));
        message="Backup restored. Compare saves before playing.";
    });
}
